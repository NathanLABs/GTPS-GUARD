namespace GtpsGuard.Filtering;

public sealed class FilterCounts(IReadOnlyList<long> counts)
{
    private static readonly (Verdict Verdict, string Name)[] DropReasons =
    [
        (Verdict.Blocked, "diban"),
        (Verdict.BadSize, "ukuran aneh"),
        (Verdict.NotAPlayer, "bukan pemain"),
        (Verdict.TooFast, "terlalu cepat"),
        (Verdict.TooManyConnections, "koneksi dari satu IP kebanyakan"),
        (Verdict.MustRetry, "disuruh mengulang"),
        (Verdict.ServerBusy, "koneksi baru penuh")
    ];

    public static FilterCounts None { get; } = new(new long[Enum.GetValues<Verdict>().Length]);

    public long Seen => counts.Sum();

    public long Dropped => counts.Skip((int)Verdict.Blocked).Sum();

    public string DropDetails => string.Join(", ", DropReasons
        .Where(reason => Of(reason.Verdict) > 0)
        .OrderByDescending(reason => Of(reason.Verdict))
        .Select(reason => $"{reason.Name} {Wording.Whole(Of(reason.Verdict))}"));

    public long Of(Verdict verdict) => counts[(int)verdict];

    public FilterCounts Since(FilterCounts before) =>
        new([.. counts.Select((count, i) => count - before.Of((Verdict)i))]);
}
