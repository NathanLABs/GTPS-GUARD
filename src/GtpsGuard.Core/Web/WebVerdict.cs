namespace GtpsGuard.Web;

public enum RequestKind
{
    Page,
    Login,
    Asset
}

public enum WebVerdict
{
    Passed,

    // mulai dari sini ditolak
    Banned,
    ServerFull,
    TooManyConnections,
    ConnectionsTooFast,
    RequestsTooFast,
    BadUserAgent,
    BadRange,
    NeedsPuzzle,
    ServerBusy
}
