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

public sealed class FilterCounts(IReadOnlyList<long> counts)
{
    public static FilterCounts None { get; } = new(new long[Enum.GetValues<Verdict>().Length]);

    public long Seen => counts.Sum();

    public long Dropped => counts.Skip((int)Verdict.Blocked).Sum();

    public long Of(Verdict verdict) => counts[(int)verdict];
}
