namespace GtpsGuard.Web;

// dinaikkan dari banyak thread sekaligus
public sealed class WebCounters
{
    private readonly long[] _verdicts = new long[Enum.GetValues<WebVerdict>().Length];
    private long _requests;
    private long _upstreamFailures;
    private long _loginRefusals;

    public void NoteRequest() => Interlocked.Increment(ref _requests);

    public void NoteRefusal(WebVerdict verdict) => Interlocked.Increment(ref _verdicts[(int)verdict]);

    // web server gtps gak bisa dihubungi
    public void NoteUpstreamFailure() => Interlocked.Increment(ref _upstreamFailures);

    // web server gtps sendiri yang nolak loginnya
    public void NoteLoginRefusal() => Interlocked.Increment(ref _loginRefusals);

    public WebCounts Read() => new(
        Volatile.Read(ref _requests), Volatile.Read(ref _upstreamFailures), Volatile.Read(ref _loginRefusals),
        [.. _verdicts.Select((_, i) => Volatile.Read(ref _verdicts[i]))]);
}

public sealed record WebCounts(long Requests, long UpstreamFailures, long LoginRefusals, IReadOnlyList<long> Verdicts)
{
    private static readonly (WebVerdict Verdict, string Name)[] Reasons =
    [
        (WebVerdict.Banned, "diban"),
        (WebVerdict.ServerFull, "koneksi web penuh"),
        (WebVerdict.TooManyConnections, "koneksi dari satu IP kebanyakan"),
        (WebVerdict.ConnectionsTooFast, "koneksi baru terlalu cepat"),
        (WebVerdict.RequestsTooFast, "request terlalu cepat"),
        (WebVerdict.ServerBusy, "web server game penuh")
    ];

    public static WebCounts None { get; } = new WebCounters().Read();

    public long Refused => Verdicts.Skip((int)WebVerdict.Banned).Sum();

    public string RefusalDetails => string.Join(", ", Reasons
        .Where(reason => Of(reason.Verdict) > 0)
        .OrderByDescending(reason => Of(reason.Verdict))
        .Select(reason => $"{reason.Name} {Wording.Whole(Of(reason.Verdict))}"));

    public long Of(WebVerdict verdict) => Verdicts[(int)verdict];

    public WebCounts Since(WebCounts before) => new(
        Requests - before.Requests, UpstreamFailures - before.UpstreamFailures, LoginRefusals - before.LoginRefusals,
        [.. Verdicts.Select((count, i) => count - before.Verdicts[i])]);
}
