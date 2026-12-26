using GtpsGuard.Configuration;
using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed class ModeCommand(ModeController modes, ProtectGate gate) : IGuardCommand
{
    public string Name => "mode";

    public string Arguments => "[monitor|protect]";

    public string Description => "melihat atau mengganti mode";

    public string Execute(IReadOnlyList<string> arguments) => arguments.Select(a => a.ToLowerInvariant()).ToArray() switch
    {
        [] => $"Mode sekarang: {StatusText.Mode(modes.Current.Mode)}.{ConfirmNote()}",
        ["monitor"] => UseMonitor(),
        ["protect"] => UseProtect(),
        _ => "Tulis mode monitor atau mode protect."
    };

    private string UseMonitor()
    {
        modes.Switch(GuardMode.Monitor);
        return "Mode monitor dipakai. Tidak ada yang diblokir.";
    }

    private string UseProtect()
    {
        var failed = gate.TryProtect();
        return failed.Count == 0 ? $"Mode protect menyala.{ConfirmNote()}" : DescribeRefusal(failed);
    }

    public static string DescribeRefusal(IEnumerable<CheckResult> failed) =>
        "Mode protect ditolak. Yang harus dibereskan dulu:"
        + string.Concat(failed.Select(f => $"{Environment.NewLine}  - {f.Name}: {f.Detail}. {f.Solution}"));

    private string ConfirmNote() => modes.ConfirmTimeLeft is { } left
        ? $" Minta beberapa pemain mencoba masuk, lalu ketik confirm dalam {Wording.Duration(left)}. Tanpa confirm, mode kembali ke monitor."
        : "";
}
