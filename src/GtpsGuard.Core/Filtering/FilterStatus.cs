namespace GtpsGuard.Filtering;

public enum FilterState
{
    TurnedOff,
    Starting,
    Watching,
    Blocking,
    Failed
}

public sealed record FilterStatus(FilterState State, string Problem = "", string Solution = "");
