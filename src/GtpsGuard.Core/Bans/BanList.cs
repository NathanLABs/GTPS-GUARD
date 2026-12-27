using GtpsGuard.Configuration;
using GtpsGuard.Net;

namespace GtpsGuard.Bans;

public sealed record Ban(AddressRange Target, TimeSpan Left, string Reason, bool IsWebOnly = false);

public sealed class BanList(Func<BanConfig> readConfig, TimeProvider time, int capacity = 10_000)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<AddressRange, Entry> _entries = [];

    // yang dicabut tetap diingat, biar server lain gak balikin lagi
    private readonly Dictionary<AddressRange, BanRecord> _lifted = [];
    private int _version;

    // naik tiap daftar yang aktif berubah
    public int Version => Volatile.Read(ref _version);

    public IReadOnlyList<Ban> Active
    {
        get
        {
            lock (_lock)
                return [.. _entries.Where(e => LeftOf(e.Value) > TimeSpan.Zero).Select(e => Describe(e.Key, e.Value))];
        }
    }

    // ban web gak ikut mutusin orang yang lagi main dari alamat yang sama
    public Ban Add(AddressRange target, string reason, TimeSpan? duration = null, bool isWebOnly = false)
    {
        lock (_lock)
        {
            RemoveExpired();

            var steps = readConfig().Minutes;
            var step = _entries.TryGetValue(target, out var before) ? before.Step + 1 : 0;
            var length = duration ?? TimeSpan.FromMinutes(steps[Math.Min(step, steps.Count - 1)]);

            if (isWebOnly && before is { IsWebOnly: false } && LeftOf(before) > TimeSpan.Zero)
                return Describe(target, before);

            if (before is null && _entries.Count >= capacity)
                _entries.Remove(_entries.MinBy(e => LeftOf(e.Value)).Key);

            var changedAt = time.GetUtcNow();
            _entries[target] = new Entry(step, time.GetTimestamp(), length, reason, isWebOnly, changedAt, changedAt + length);
            _lifted.Remove(target);
            _version++;
            return new Ban(target, length, reason, isWebOnly);
        }
    }

    public bool Remove(AddressRange target)
    {
        lock (_lock)
        {
            if (!_entries.Remove(target, out var entry))
                return false;

            if (_lifted.Count >= capacity)
                _lifted.Remove(_lifted.MinBy(lifted => lifted.Value.EndsAt).Key);
            _lifted[target] = Record(target, entry) with { ChangedAt = time.GetUtcNow(), IsLifted = true };

            // bisa jadi baru habis barusan dan belum sempat ditandai
            if (!entry.HasEnded)
                _version++;
            return LeftOf(entry) > TimeSpan.Zero;
        }
    }

    public void RemoveExpired()
    {
        lock (_lock)
        {
            var memory = TimeSpan.FromHours(readConfig().ForgetAfterHours);
            foreach (var (target, lifted) in _lifted)
            {
                if (time.GetUtcNow() - lifted.EndsAt >= memory)
                    _lifted.Remove(target);
            }

            foreach (var (target, entry) in _entries)
            {
                var left = LeftOf(entry);
                if (left > TimeSpan.Zero)
                    continue;

                if (!entry.HasEnded)
                {
                    entry.HasEnded = true;
                    _version++;
                }

                // yang udah selesai tetap diingat dulu buat nentuin ban berikutnya
                if (-left >= memory)
                    _entries.Remove(target);
            }
        }
    }

    public IReadOnlyList<BanRecord> Export()
    {
        lock (_lock)
        {
            RemoveExpired();
            return [.. _entries.Select(entry => Record(entry.Key, entry.Value)), .. _lifted.Values];
        }
    }

    // perubahan paling baru yang menang
    public void Merge(IEnumerable<BanRecord> records)
    {
        lock (_lock)
        {
            foreach (var record in records)
            {
                var knownAt = _entries.TryGetValue(record.Target, out var entry) ? entry.ChangedAt
                    : _lifted.TryGetValue(record.Target, out var lifted) ? lifted.ChangedAt
                    : DateTimeOffset.MinValue;
                if (record.ChangedAt > knownAt && !record.Target.IsTooWideToBlock && !record.Target.IsThisComputer)
                    Apply(record, entry);
            }

            RemoveExpired();
        }
    }

    public IReadOnlyList<Ban> Covering(AddressRange target) =>
        [.. Active.Where(b => b.Target.Contains(target.First) && b.Target.Contains(target.Last))];

    private void Apply(BanRecord record, Entry? before)
    {
        var left = record.EndsAt - time.GetUtcNow();
        if (record.IsLifted)
        {
            _entries.Remove(record.Target);
            if (_lifted.Count < capacity)
                _lifted[record.Target] = record;
        }
        else if (before is not null || _entries.Count < capacity)
        {
            _lifted.Remove(record.Target);
            _entries[record.Target] = new Entry(
                record.Step, time.GetTimestamp(), left, record.Reason, record.IsWebOnly, record.ChangedAt, record.EndsAt)
            {
                HasEnded = left <= TimeSpan.Zero
            };
        }

        // yang sudah lewat waktunya gak ngubah siapa yang lagi diblokir
        if (left > TimeSpan.Zero || before is { HasEnded: false })
            _version++;
    }

    private static BanRecord Record(AddressRange target, Entry entry) => new(
        target, entry.ChangedAt, entry.EndsAt, entry.Step, entry.Reason, entry.IsWebOnly, IsLifted: false);

    private TimeSpan LeftOf(Entry entry) => entry.Length - time.GetElapsedTime(entry.StartedAt);

    private Ban Describe(AddressRange target, Entry entry) => new(target, LeftOf(entry), entry.Reason, entry.IsWebOnly);

    private sealed class Entry(
        int step, long startedAt, TimeSpan length, string reason, bool isWebOnly, DateTimeOffset changedAt, DateTimeOffset endsAt)
    {
        public DateTimeOffset ChangedAt => changedAt;

        public DateTimeOffset EndsAt => endsAt;

        public int Step => step;

        public long StartedAt => startedAt;

        public TimeSpan Length => length;

        public string Reason => reason;

        public bool IsWebOnly => isWebOnly;

        public bool HasEnded { get; set; }
    }
}
