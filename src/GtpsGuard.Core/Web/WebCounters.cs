namespace GtpsGuard.Web;

// dinaikkan dari banyak thread sekaligus
public sealed class WebCounters
{
    private readonly long[] _verdicts = new long[Enum.GetValues<WebVerdict>().Length];
    private long _requests;
    private long _assets;
    private long _solved;
    private long _upstreamFailures;
    private long _loginRefusals;
    private Exception? _lastUpstreamError;
    private Exception? _lastError;

    public void NoteRequest(RequestKind kind)
    {
        Interlocked.Increment(ref _requests);
        if (kind == RequestKind.Asset)
            Interlocked.Increment(ref _assets);
    }

    public void NoteSolved() => Interlocked.Increment(ref _solved);

    public void NoteRefusal(WebVerdict verdict) => Interlocked.Increment(ref _verdicts[(int)verdict]);

    // yang ini berarti ada bug di GTPS-GUARD
    public Exception? LastError
    {
        get => Volatile.Read(ref _lastError);
        set => Volatile.Write(ref _lastError, value);
    }

    public Exception? LastUpstreamError => Volatile.Read(ref _lastUpstreamError);

    // web server gtps gak bisa dihubungi
    public void NoteUpstreamFailure(Exception? error)
    {
        Volatile.Write(ref _lastUpstreamError, error);
        Interlocked.Increment(ref _upstreamFailures);
    }

    // web server gtps sendiri yang nolak loginnya
    public void NoteLoginRefusal() => Interlocked.Increment(ref _loginRefusals);

    public WebCounts Read() => new(
        Volatile.Read(ref _requests), Volatile.Read(ref _upstreamFailures), Volatile.Read(ref _loginRefusals),
        [.. _verdicts.Select((_, i) => Volatile.Read(ref _verdicts[i]))])
    {
        Assets = Volatile.Read(ref _assets),
        Solved = Volatile.Read(ref _solved)
    };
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
        (WebVerdict.BadUserAgent, "User-Agent diblokir"),
        (WebVerdict.BadRange, "header Range ditolak"),
        (WebVerdict.NeedsPuzzle, "belum mengerjakan puzzle"),
        (WebVerdict.ServerBusy, "web server game penuh")
    ];

    public static WebCounts None { get; } = new WebCounters().Read();

    // file game. pas ada update jumlahnya bisa meledak, dan itu wajar
    public long Assets { get; init; }

    public long Solved { get; init; }

    // yang ditolak sebelum sempat jadi request
    public long RefusedConnections =>
        Of(WebVerdict.ServerFull) + Of(WebVerdict.TooManyConnections) + Of(WebVerdict.ConnectionsTooFast);

    public long Refused => Verdicts.Skip((int)WebVerdict.Banned).Sum();

    public string RefusalDetails => string.Join(", ", Reasons
        .Where(reason => Of(reason.Verdict) > 0)
        .OrderByDescending(reason => Of(reason.Verdict))
        .Select(reason => $"{reason.Name} {Wording.Whole(Of(reason.Verdict))}"));

    public long Of(WebVerdict verdict) => Verdicts[(int)verdict];

    public WebCounts Since(WebCounts before) => new(
        Requests - before.Requests, UpstreamFailures - before.UpstreamFailures, LoginRefusals - before.LoginRefusals,
        [.. Verdicts.Select((count, i) => count - before.Verdicts[i])])
    {
        Assets = Assets - before.Assets,
        Solved = Solved - before.Solved
    };
}
