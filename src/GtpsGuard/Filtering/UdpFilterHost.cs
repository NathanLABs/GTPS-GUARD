namespace GtpsGuard.Filtering;

internal sealed class UdpFilterHost
{
    private readonly TimeProvider _time;
    private UdpFilter _filter;
    private FilterStatus _status = new(FilterState.Starting);
    private long _sendFailures;
    private long _longestDelay;
    private volatile bool _isDriverUsable;

    public UdpFilterHost(TimeProvider time)
    {
        _time = time;
        Flows = new FlowTable(time);
        _filter = new UdpFilter(Flows, time);
    }

    public FlowTable Flows { get; }

    // pembaca balasan baru buka driver setelah filternya berhasil duluan
    public bool IsDriverUsable
    {
        get => _isDriverUsable;
        set => _isDriverUsable = value;
    }

    public long SendFailures => Volatile.Read(ref _sendFailures);

    public UdpFilter Filter => Volatile.Read(ref _filter);

    public FilterStatus Status
    {
        get => Volatile.Read(ref _status);
        set => Volatile.Write(ref _status, value);
    }

    public void NoteSendFailure() => Interlocked.Increment(ref _sendFailures);

    public void NoteDelay(TimeSpan delay)
    {
        if (delay.Ticks > Volatile.Read(ref _longestDelay))
            Volatile.Write(ref _longestDelay, delay.Ticks);
    }

    public TimeSpan TakeLongestDelay() => new(Interlocked.Exchange(ref _longestDelay, 0));

    // thread yang macet masih megang filter lama, jadi jangan dipakai bareng
    public void StartFresh() => Volatile.Write(ref _filter, new UdpFilter(Flows, _time, Filter));
}
