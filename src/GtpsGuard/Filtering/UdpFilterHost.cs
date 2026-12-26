namespace GtpsGuard.Filtering;

internal sealed class UdpFilterHost
{
    private readonly TimeProvider _time;
    private UdpFilter _filter;
    private FilterStatus _status = new(FilterState.Starting);

    public UdpFilterHost(TimeProvider time)
    {
        _time = time;
        Flows = new FlowTable(time);
        _filter = new UdpFilter(Flows, time);
    }

    public FlowTable Flows { get; }

    public UdpFilter Filter => Volatile.Read(ref _filter);

    public FilterStatus Status
    {
        get => Volatile.Read(ref _status);
        set => Volatile.Write(ref _status, value);
    }

    // thread yang macet masih megang filter lama, jadi jangan dipakai bareng
    public void StartFresh() => Volatile.Write(ref _filter, new UdpFilter(Flows, _time, Filter));
}
