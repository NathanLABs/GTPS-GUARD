using System.Collections.Concurrent;
using GtpsGuard.Net;

namespace GtpsGuard.Filtering;

// siapa saja yang lagi dibalas server. ditulis thread keluar, dibaca thread filter
public sealed class FlowTable
{
    private const double TimeToLearn = 10;
    private const double TimeToCount = 3;
    private const double LongestLag = 0.25;
    private const double LongestWithoutSweep = 5;
    private const double LongestWithoutReply = 5;
    private const double HalfOpenLifetime = 32;
    private const double IdleAfter = 5;
    private const double ForgetAfter = 60;
    private const double TimeToBecomeRegular = 60;
    private const double RegularLifetime = 7 * 24 * 3600;

    private readonly ConcurrentDictionary<FlowKey, Flow> _flows;
    private readonly ConcurrentDictionary<ClientAddress, AddressUsage> _usage;
    private readonly ConcurrentDictionary<ClientAddress, long> _regulars = new();
    private readonly int[] _halfOpen = new int[ushort.MaxValue + 1];
    private readonly int[] _slots = new int[ushort.MaxValue + 1];
    private readonly Lock _lock = new();
    private readonly TimeProvider _time;
    private readonly double _secondsPerTick;
    private readonly int _capacity;
    private readonly int _mostRegulars;

    private int _count;
    private int _players;
    private volatile bool _isFull;
    private long _watchingSince;
    private long _lagTicks;
    private long _sweptAt;
    private long _repliedAt;
    private long _regularsCheckedAt;

    public FlowTable(TimeProvider time, int capacity = 20_000, int mostRegulars = 20_000)
    {
        _time = time;
        _secondsPerTick = 1.0 / time.TimestampFrequency;
        _capacity = capacity;
        _mostRegulars = mostRegulars;
        _flows = new ConcurrentDictionary<FlowKey, Flow>(concurrencyLevel: 2, capacity);
        _usage = new ConcurrentDictionary<ClientAddress, AddressUsage>(concurrencyLevel: 2, capacity);
    }

    public int? Players => Volatile.Read(ref _watchingSince) == 0 ? null : Volatile.Read(ref _players);

    public void StartWatching(long now)
    {
        NoteLag(TimeSpan.Zero);
        Volatile.Write(ref _watchingSince, now);
    }

    public void StopWatching() => Volatile.Write(ref _watchingSince, 0);

    public void NoteLag(TimeSpan lag) => Volatile.Write(ref _lagTicks, lag.Ticks);

    // yang gak dikenal di sini pasti bukan pemain
    public bool IsReliable(long now) =>
        IsWatchingWell(now, TimeToLearn) && SecondsBetween(Volatile.Read(ref _repliedAt), now) < LongestWithoutReply;

    // jumlah slot yang kepakai bisa dipercaya, walau servernya lagi diam
    public bool CanCount(long now) => IsWatchingWell(now, TimeToCount);

    private bool IsWatchingWell(long now, double shortestTime)
    {
        var since = Volatile.Read(ref _watchingSince);
        return since != 0
            && !_isFull
            && SecondsBetween(since, now) >= shortestTime
            && SecondsBetween(Volatile.Read(ref _sweptAt), now) < LongestWithoutSweep
            && Volatile.Read(ref _lagTicks) < LongestLag * TimeSpan.TicksPerSecond;
    }

    public Flow? Find(in FlowKey key) => _flows.GetValueOrDefault(key);

    public int Addresses => _usage.Count;

    public AddressUsage? UsageOf(ClientAddress address) => _usage.GetValueOrDefault(address.Network);

    public int HalfOpenOn(int gamePort) => Volatile.Read(ref _halfOpen[gamePort]);

    public int SlotsUsedOn(int gamePort) => Volatile.Read(ref _slots[gamePort]);

    public bool IsRegular(ClientAddress address) => _regulars.ContainsKey(address.Network);

    // jamnya dibulatkan, biar datanya gak dianggap berubah tiap kali pemain dibalas
    public IReadOnlyList<RegularRecord> ExportRegulars()
    {
        var now = _time.GetTimestamp();
        var clock = _time.GetUtcNow().ToUnixTimeSeconds();
        return [.. _regulars.Select(r => new RegularRecord(r.Key, (clock - (long)SecondsBetween(r.Value, now)) / 3600 * 3600))];
    }

    public void MergeRegulars(IEnumerable<RegularRecord> records)
    {
        var now = _time.GetTimestamp();
        var clock = _time.GetUtcNow().ToUnixTimeSeconds();
        foreach (var record in records)
        {
            var age = Math.Max(0, clock - record.SeenAt);
            var seenAt = now - (long)(age / _secondsPerTick);
            var isNewer = !_regulars.TryGetValue(record.Address.Network, out var known) || SecondsBetween(known, seenAt) >= 3600;
            if (isNewer && age < RegularLifetime && (known != 0 || _regulars.Count < _mostRegulars))
                _regulars[record.Address.Network] = seenAt;
        }
    }

    public void NoteReply(in FlowKey key, long sentAt)
    {
        // server yang ada pemainnya balas terus. kalau sepi, bisa jadi balasannya yang gak kelihatan
        Volatile.Write(ref _repliedAt, sentAt);

        if (!_flows.TryGetValue(key, out var flow))
        {
            Add(key, sentAt);
            return;
        }

        var isTalking = flow.NoteReply(sentAt);
        if (flow.State == FlowState.Live || (flow.State == FlowState.HalfOpen && !isTalking))
            return;

        lock (_lock)
        {
            if (flow.State == FlowState.HalfOpen)
                flow.ProvenAt = sentAt;
            Move(key, flow, FlowState.Live);
        }
    }

    public void Sweep(long now)
    {
        var players = 0;
        foreach (var (key, flow) in _flows)
        {
            var next = NextState(flow, now);
            if (next != flow.State)
            {
                lock (_lock)
                    Move(key, flow, NextState(flow, now));
            }

            if (flow.State != FlowState.Live)
                continue;

            if (SecondsBetween(flow.HeardAt, now) <= IdleAfter && flow.HeardAt != 0)
                players++;
            if (SecondsBetween(flow.ProvenAt, now) >= TimeToBecomeRegular)
                Remember(key.Address.Network, now);
        }

        Volatile.Write(ref _players, players);
        _isFull = Volatile.Read(ref _count) >= _capacity;
        ForgetOldRegulars(now);

        // tanpa sapuan, hitungan setengah jadi gak pernah turun dan pemain baru bisa ketolak terus
        Volatile.Write(ref _sweptAt, now);
    }

    private void Add(in FlowKey key, long sentAt)
    {
        lock (_lock)
        {
            if (_count >= _capacity)
            {
                _isFull = true;
                return;
            }

            var usage = _usage.GetOrAdd(key.Address.Network, static _ => new AddressUsage());
            usage.Flows++;
            usage.Change(connections: 1, halfOpen: 1);
            Volatile.Write(ref _halfOpen[key.GamePort], _halfOpen[key.GamePort] + 1);
            Volatile.Write(ref _slots[key.GamePort], _slots[key.GamePort] + 1);

            _flows[key] = new Flow(usage, sentAt, _secondsPerTick);
            Volatile.Write(ref _count, _count + 1);
        }
    }

    private FlowState NextState(Flow flow, long now)
    {
        var silence = SecondsBetween(flow.RepliedAt, now);
        return flow.State switch
        {
            FlowState.HalfOpen when SecondsBetween(flow.FirstReplyAt, now) > HalfOpenLifetime => FlowState.Removed,
            FlowState.Live or FlowState.Idle when silence > ForgetAfter => FlowState.Removed,
            FlowState.Live when silence > IdleAfter => FlowState.Idle,
            var same => same
        };
    }

    private void Move(in FlowKey key, Flow flow, FlowState to)
    {
        var from = flow.State;
        if (from == to || from == FlowState.Removed)
            return;

        var halfOpen = (to == FlowState.HalfOpen ? 1 : 0) - (from == FlowState.HalfOpen ? 1 : 0);
        var slots = SlotsOf(to) - SlotsOf(from);
        flow.Usage.Change(slots, halfOpen);
        Volatile.Write(ref _halfOpen[key.GamePort], _halfOpen[key.GamePort] + halfOpen);
        Volatile.Write(ref _slots[key.GamePort], _slots[key.GamePort] + slots);
        flow.State = to;

        if (to != FlowState.Removed)
            return;

        _flows.TryRemove(key, out _);
        Volatile.Write(ref _count, _count - 1);
        if (--flow.Usage.Flows == 0)
            _usage.TryRemove(key.Address.Network, out _);
    }

    private static int SlotsOf(FlowState state) => state is FlowState.HalfOpen or FlowState.Live ? 1 : 0;

    private void Remember(ClientAddress network, long now)
    {
        if (!_regulars.ContainsKey(network) && _regulars.Count >= _mostRegulars)
        {
            foreach (var (oldest, _) in _regulars.OrderBy(r => r.Value).Take(Math.Max(1, _mostRegulars / 10)).ToList())
                _regulars.TryRemove(oldest, out _);
        }

        _regulars[network] = now;
    }

    private void ForgetOldRegulars(long now)
    {
        if (SecondsBetween(_regularsCheckedAt, now) < 60)
            return;

        _regularsCheckedAt = now;
        foreach (var (network, seenAt) in _regulars)
        {
            if (SecondsBetween(seenAt, now) > RegularLifetime)
                _regulars.TryRemove(network, out _);
        }
    }

    private double SecondsBetween(long from, long to) => (to - from) * _secondsPerTick;
}

// SeenAt dalam detik unix
public sealed record RegularRecord(ClientAddress Address, long SeenAt);
