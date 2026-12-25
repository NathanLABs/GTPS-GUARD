namespace GtpsGuard.Configuration;

public sealed record ConfigProblem(string Location, string Message, bool IsUnknownKey = false)
{
    public override string ToString() => $"{Location}: {Message}";
}

public sealed record ConfigResult(GuardConfig? Config, IReadOnlyList<ConfigProblem> Problems);
