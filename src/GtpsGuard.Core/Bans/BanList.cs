using GtpsGuard.Configuration;
using GtpsGuard.Net;

namespace GtpsGuard.Bans;

public sealed record Ban(AddressRange Target, TimeSpan Left, string Reason, bool IsWebOnly = false);

public sealed class BanList(Func<BanConfig> readConfig, TimeProvider time, int capacity = 10_000)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<AddressRange, Entry> _entries = [];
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

            _entries[target] = new Entry(step, time.GetTimestamp(), length, reason, isWebOnly);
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

    public IReadOnlyList<Ban> Covering(AddressRange target) =>
        [.. Active.Where(b => b.Target.Contains(target.First) && b.Target.Contains(target.Last))];

    private TimeSpan LeftOf(Entry entry) => entry.Length - time.GetElapsedTime(entry.StartedAt);

    private Ban Describe(AddressRange target, Entry entry) => new(target, LeftOf(entry), entry.Reason, entry.IsWebOnly);

    private sealed class Entry(int step, long startedAt, TimeSpan length, string reason, bool isWebOnly)
    {
        public int Step => step;

        public long StartedAt => startedAt;

        public TimeSpan Length => length;

        public string Reason => reason;

        public bool IsWebOnly => isWebOnly;

        public bool HasEnded { get; set; }
    }
}
