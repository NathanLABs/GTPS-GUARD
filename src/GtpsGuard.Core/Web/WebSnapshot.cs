namespace GtpsGuard.Web;

public enum WebState
{
    TurnedOff,
    Starting,
    Running,
    Failed
}

public sealed record WebStatus(WebState State, string Problem = "", string Solution = "");

public sealed record WebSnapshot(
    WebStatus Status, double RequestsPerSecond, double RefusedPerSecond, int Connections, int ActiveAddresses, WebCounts Counts,
    string CertificateWarning)
{
    public AttackSetting Attack { get; init; }

    public bool IsUnderAttack { get; init; }

    public bool IsPuzzleOn { get; init; }

    public static WebSnapshot None { get; } = new(new WebStatus(WebState.TurnedOff), 0, 0, 0, 0, WebCounts.None, "");
}
