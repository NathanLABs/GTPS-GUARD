using GtpsGuard.Configuration;
using GtpsGuard.Net;

namespace GtpsGuard.Filtering;

// Decide cuma boleh dipanggil dari satu thread
public sealed class UdpFilter
{
    private const int LongestPayload = 4096;
    private const int HalfOpenPerIp = 10;

    private static readonly int Verdicts = Enum.GetValues<Verdict>().Length;

    private readonly FlowTable _flows;
    private readonly SourceBuckets _sources;
    private readonly ConnectMemory _connects;
    private readonly TopSources _dropped = new();
    private readonly long[] _counts;
    private readonly double _secondsPerTick;
    private readonly long _ticksPerSecond;

    private FilterRules _rules;
    private IReadOnlyList<TopSource> _loudest = [];
    private Exception? _lastError;
    private TokenBucket _calm;
    private TokenBucket _repeated;
    private TokenBucket _regulars;
    private long _listedAt;
    private int _secondsSinceFade;

    // previous diisi kalau thread filter yang lama macet, biar hitungannya nyambung
    public UdpFilter(FlowTable flows, TimeProvider time, UdpFilter? previous = null)
    {
        _counts = previous?._counts ?? new long[Verdicts + 1];
        _rules = previous?.Rules ?? FilterRules.From(new GuardConfig(), AddressSet.Empty, AddressSet.Empty);
        _flows = flows;
        _sources = new SourceBuckets(time);
        _connects = new ConnectMemory(time);
        _ticksPerSecond = time.TimestampFrequency;
        _secondsPerTick = 1.0 / _ticksPerSecond;
    }

    public FilterRules Rules
    {
        get => Volatile.Read(ref _rules);
        set => Volatile.Write(ref _rules, value);
    }

    public IReadOnlyList<TopSource> LoudestDropped => Volatile.Read(ref _loudest);

    public Exception? LastError => Volatile.Read(ref _lastError);

    // yang beneran dibuang, bukan cuma "akan dibuang" pas mode monitor
    public long Removed => Volatile.Read(ref _counts[Verdicts]);

    public FilterCounts ReadCounts()
    {
        var counts = new long[Verdicts];
        for (var i = 0; i < counts.Length; i++)
            counts[i] = Volatile.Read(ref _counts[i]);
        return new FilterCounts(counts);
    }

    public Verdict Decide(ReadOnlySpan<byte> bytes, long now, bool isEnforcing)
    {
        var verdict = Verdict.Unsure;
        try
        {
            if (now - _listedAt >= _ticksPerSecond)
                ListLoudest(now);

            if (UdpPacket.TryRead(bytes, out var packet))
                verdict = Judge(packet, bytes.Length, now, isEnforcing);
        }
        catch (Exception error)
        {
            // lebih baik kelolosan daripada semua pemain putus
            verdict = Verdict.Unsure;
            Volatile.Write(ref _lastError, error);
        }

        Increase(ref _counts[(int)verdict]);
        if (isEnforcing && verdict.IsDropped())
            Increase(ref _counts[Verdicts]);
        return verdict;
    }

    private static void Increase(ref long count) => Volatile.Write(ref count, count + 1);

    private Verdict Judge(in UdpPacket packet, int length, long now, bool isEnforcing)
    {
        var key = new FlowKey(packet.Source, packet.SourcePort, packet.DestinationPort);
        var flow = _flows.Find(key);
        var isConnect = EnetHeader.LooksLikeConnect(packet.Payload);

        var verdict = Judge(packet, key, flow, isConnect, length, now);
        if (verdict.IsDropped())
            _dropped.Note(packet.Source);

        if (flow is not null && !isConnect && !(isEnforcing && verdict.IsDropped()))
            flow.NoteHeard(now);
        return verdict;
    }

    private Verdict Judge(in UdpPacket packet, in FlowKey key, Flow? flow, bool isConnect, int length, long now)
    {
        var rules = Rules;
        var isAllowed = rules.Allowed.Contains(packet.Source);
        if (!isAllowed && rules.Blocked.Contains(packet.Source))
            return Verdict.Blocked;

        if (packet.Payload.Length is <= 1 or > LongestPayload)
            return Verdict.BadSize;

        if (flow is null && isConnect)
            return JudgeNewcomer(key, rules, isAllowed, length, now);

        // jatah satu ip dipakai kalau jatah sendirinya habis
        if (flow is null)
        {
            if (_flows.IsReliable(now))
                return Verdict.NotAPlayer;
            return isAllowed || TryTakeShared(packet.Source, length, false, rules, now) ? Verdict.Unsure : Verdict.TooFast;
        }

        // server ngulang jawabannya sendiri, jadi connect kedua gak perlu diterusin
        if (isConnect)
        {
            return flow.TryReconnect(now) && (isAllowed || TryTakeShared(packet.Source, length, true, rules, now))
                ? Verdict.Newcomer
                : Verdict.MustRetry;
        }

        return flow.TryTakeOwnPacket(now)
            || (flow.IsProven && (isAllowed || TryTakeShared(packet.Source, length, false, rules, now)))
                ? Verdict.Player
                : Verdict.TooFast;
    }

    private Verdict JudgeNewcomer(in FlowKey key, FilterRules rules, bool isAllowed, int length, long now)
    {
        var attempt = _connects.Note(key, now);
        if (attempt == ConnectAttempt.TooSoon)
            return Verdict.MustRetry;

        if (!isAllowed && !TryTakeShared(key.Address, length, true, rules, now))
            return Verdict.TooFast;

        if (_flows.UsageOf(key.Address) is { } usage
            && (usage.HalfOpen >= HalfOpenPerIp || (!isAllowed && usage.Connections >= rules.ConnectionsPerIp)))
            return Verdict.TooManyConnections;

        if (isAllowed || _flows.IsRegular(key.Address))
            return TryTake(ref _regulars, perSecond: 300, now) ? Verdict.Newcomer : Verdict.ServerBusy;

        // yang setengah jadi megang slot server 30 detik, jadi itu yang dibatasi, bukan lajunya
        var isReliable = _flows.IsReliable(now);
        var halfOpen = _flows.HalfOpenOn(key.GamePort);
        if (isReliable && halfOpen >= rules.Slots / 4)
            return Verdict.ServerBusy;

        var isCalm = isReliable
            ? halfOpen < rules.Slots / 10 && TryTake(ref _calm, perSecond: 300, now)
            : TryTake(ref _calm, perSecond: 30, now);
        if (isCalm)
            return Verdict.Newcomer;

        return attempt == ConnectAttempt.Repeated && TryTake(ref _repeated, perSecond: isReliable ? 1_000 : 90, now)
            ? Verdict.Newcomer
            : Verdict.MustRetry;
    }

    private bool TryTakeShared(ClientAddress address, int length, bool isNewConnection, FilterRules rules, long now) =>
        _sources.TryTake(address.Network, length, isNewConnection, now, rules.Limits);

    private bool TryTake(ref TokenBucket bucket, double perSecond, long now) =>
        bucket.TryTake(perSecond, most: perSecond * 2, now, _secondsPerTick);

    private void ListLoudest(long now)
    {
        _listedAt = now;
        Volatile.Write(ref _loudest, _dropped.List(5));
        if (++_secondsSinceFade < 60)
            return;

        _secondsSinceFade = 0;
        _dropped.Fade();
    }
}
