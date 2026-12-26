namespace GtpsGuard.Protection;

public enum CheckOutcome
{
    Passed,
    Warning,
    Failed
}

public sealed record CheckResult(
    string Name, CheckOutcome Outcome, string Detail, string Solution = "", bool IsRequired = false);
