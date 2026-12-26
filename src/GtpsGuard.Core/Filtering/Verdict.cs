namespace GtpsGuard.Filtering;

public enum Verdict
{
    Player,
    Newcomer,
    Unsure,

    // mulai dari sini dibuang
    Blocked,
    BadSize,
    NotAPlayer,
    TooFast,
    TooManyConnections,
    MustRetry,
    ServerBusy
}

public static class VerdictExtensions
{
    public static bool IsDropped(this Verdict verdict) => verdict >= Verdict.Blocked;
}
