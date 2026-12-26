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
    private TokenBucket _trickle;
    private TokenBucket _unanswered;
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
            var mayReconnect = flow.TryReconnect(now)
                && (isAllowed || (TryTakeShared(packet.Source, length, true, rules, now)
                    && (!flow.IsAlive(now) || flow.Usage.TryReconnect(rules.ConnectionsPerIp, now, _secondsPerTick))));
            return mayReconnect ? Verdict.Newcomer : Verdict.MustRetry;
        }

        return flow.TryTakeOwnPacket(now)
            || ((flow.IsProven || !_flows.IsReliable(now))
                && (isAllowed || TryTakeShared(packet.Source, length, false, rules, now)))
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

        // yang setengah jadi megang slot server 30 detik, jadi itu yang dibatasi
        var canCount = _flows.CanCount(now);
        var halfOpen = canCount ? _flows.HalfOpenOn(key.GamePort) : 0;
        var players = canCount ? _flows.SlotsUsedOn(key.GamePort) - halfOpen : 0;

        // pemain lebih banyak dari game.slots berarti angkanya kekecilan
        var slots = Math.Max(rules.Slots, players + players / 4);
        var isTrusted = isAllowed || _flows.IsRegular(key.Address);
        if (canCount && _flows.UsageOf(key.Address) is { } usage
            && (usage.HalfOpen >= (isTrusted ? Math.Max(slots / 4, HalfOpenPerIp) : HalfOpenPerIp)
                || (!isAllowed && usage.Connections >= rules.ConnectionsPerIp)))
            return Verdict.TooManyConnections;

        // isi dan laju embernya ikut jumlah slot, soalnya hitungan baru naik setelah server sempat jawab
        var calmRate = canCount ? Math.Min(300, slots * 2) : 30;
        if (isTrusted)
            return TryTake(ref _regulars, calmRate, slots / 4, now) ? Verdict.Newcomer : Verdict.ServerBusy;

        var isCalm = halfOpen < slots / 10;
        if (isCalm && attempt != ConnectAttempt.Unanswered && TryTake(ref _calm, calmRate, slots / 10, now))
            return LetIn(key);

        if (attempt == ConnectAttempt.New)
            return Verdict.MustRetry;

        // seperdelapan terakhir disimpan buat pemain lama
        var free = slots - players - halfOpen;
        if (!isCalm && free <= slots / 8)
            return Verdict.ServerBusy;

        // yang gak pernah dijawab server biasanya sampah, jangan sampai ngabisin jatah yang lain
        var mayEnter = (isCalm || free > slots / 2, attempt) switch
        {
            (false, _) => TryTake(ref _trickle, slots / 32.0, most: 2, now),
            (true, ConnectAttempt.Unanswered) => TryTake(ref _unanswered, slots / 4.0, slots / 10, now),
            _ => TryTake(ref _repeated, canCount ? Math.Min(1_000, slots * 4) : 90, slots / 4, now)
        };
        return mayEnter ? LetIn(key) : Verdict.MustRetry;
    }

    private Verdict LetIn(in FlowKey key)
    {
        _connects.NotePassed(key);
        return Verdict.Newcomer;
    }

    private bool TryTakeShared(ClientAddress address, int length, bool isNewConnection, FilterRules rules, long now) =>
        _sources.TryTake(address.Network, length, isNewConnection, now, rules.Limits);

    private bool TryTake(ref TokenBucket bucket, double perSecond, int most, long now) =>
        bucket.TryTake(perSecond, most, now, _secondsPerTick);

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
