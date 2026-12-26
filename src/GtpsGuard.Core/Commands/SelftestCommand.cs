using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed class SelftestCommand(Func<IReadOnlyList<CheckResult>> runChecks) : IGuardCommand
{
    public string Name => "selftest";

    public string Arguments => "";

    public string Description => "memeriksa apakah server ini siap dilindungi";

    public string Execute(IReadOnlyList<string> arguments)
    {
        var checks = runChecks();
        var lines = checks.Select(check =>
            $"{Label(check.Outcome),-9}  {check.Name}: {check.Detail}"
            + (check.Solution.Length > 0 && check.Outcome != CheckOutcome.Passed
                ? $"{Environment.NewLine}{"",-9}  Solusi: {check.Solution}"
                : ""));

        var isReady = !checks.Any(check => check is { IsRequired: true, Outcome: CheckOutcome.Failed });
        return string.Join(Environment.NewLine, lines.Append(isReady
            ? "Server siap. Mode protect boleh dinyalakan."
            : "Ada yang harus dibereskan sebelum mode protect bisa menyala."));
    }

    private static string Label(CheckOutcome outcome) => outcome switch
    {
        CheckOutcome.Passed => "LULUS",
        CheckOutcome.Warning => "PERHATIAN",
        _ => "GAGAL"
    };
}
