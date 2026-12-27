using GtpsGuard.Net;

namespace GtpsGuard.Web;

// yang tetap ada walau proxy-nya dinyalakan ulang
internal sealed class WebProxyHost(TimeProvider time)
{
    private WebStatus _status = new(WebState.TurnedOff);
    private WebSnapshot _snapshot = WebSnapshot.None;
    private CertificateBook? _certificates;

    public VisitorTable Visitors { get; } = new(time);

    public UpstreamGate Gate { get; } = new(time);

    public WebCounters Counters { get; } = new();

    public WebStatus Status
    {
        get => Volatile.Read(ref _status);
        set => Volatile.Write(ref _status, value);
    }

    public WebSnapshot Snapshot
    {
        get => Volatile.Read(ref _snapshot) with { Status = Status };
        set => Volatile.Write(ref _snapshot, value);
    }

    public CertificateBook? Certificates
    {
        get => Volatile.Read(ref _certificates);
        set => Volatile.Write(ref _certificates, value);
    }
}

// ditempel ke koneksi, dibaca lagi di tiap request-nya. Visitor null = proxy tepercaya
internal sealed record WebConnection(ClientAddress Peer, Visitor? Visitor);
