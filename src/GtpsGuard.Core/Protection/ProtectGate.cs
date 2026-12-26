using GtpsGuard.Configuration;

namespace GtpsGuard.Protection;

public sealed class ProtectGate(ModeController modes, Func<IReadOnlyList<CheckResult>> runChecks)
{
    // kosong = protect sudah menyala
    public IReadOnlyList<CheckResult> TryProtect()
    {
        if (modes.Current.Mode == GuardMode.Protect)
            return [];

        var failed = runChecks().Where(check => check is { IsRequired: true, Outcome: CheckOutcome.Failed }).ToList();
        if (failed.Count == 0)
            modes.Switch(GuardMode.Protect);
        return failed;
    }
}
