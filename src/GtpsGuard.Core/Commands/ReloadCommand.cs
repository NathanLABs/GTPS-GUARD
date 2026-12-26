using GtpsGuard.Configuration;
using GtpsGuard.Protection;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Commands;

public sealed class ReloadCommand(
    ConfigStore config, ModeController modes, ProtectGate gate, AccessRules access, ILogger<ReloadCommand> logger)
    : IGuardCommand
{
    public string Name => "reload";

    public string Arguments => "";

    public string Description => "membaca ulang file pengaturan";

    public string Execute(IReadOnlyList<string> arguments)
    {
        var file = Path.GetFileName(config.FilePath);
        var modeBefore = config.Current.Mode;
        var result = config.Reload();
        var details = string.Concat(result.Problems.Select(p => $"{Environment.NewLine}  - {p}"));

        if (result.Config is null)
        {
            logger.LogWarning(
                "{File} ditolak karena {Count} masalah, pengaturan lama tetap dipakai", file, result.Problems.Count);
            return $"Pengaturan baru ditolak dan pengaturan lama tetap dipakai. Yang perlu diperbaiki:{details}";
        }

        logger.LogInformation("Pengaturan baru dari {File} sudah dipakai", file);
        access.Refresh();
        return $"Pengaturan baru sudah dipakai.{details}{FollowMode(modeBefore)}{ModeNote()}{ConfirmNote()}";
    }

    private string ModeNote() => (config.Current.Mode, modes.Current) switch
    {
        (GuardMode.Protect, GuardMode.Monitor) =>
            $"{Environment.NewLine}Mode tetap monitor walau di file tertulis protect. Ketik mode protect untuk menyalakannya.",
        (GuardMode.Monitor, GuardMode.Protect) =>
            $"{Environment.NewLine}Mode tetap protect, karena itu yang terakhir Anda pilih lewat perintah.",
        _ => ""
    };

    private string FollowMode(GuardMode modeBefore)
    {
        // pemeriksaannya sama dengan perintah mode protect
        if (modeBefore == GuardMode.Monitor && config.Current.Mode == GuardMode.Protect
            && gate.TryProtect() is { Count: > 0 } failed)
            return $"{Environment.NewLine}{ModeCommand.DescribeRefusal(failed)}";

        modes.FollowConfig(modeBefore);
        return "";
    }

    private string ConfirmNote() => modes.ConfirmTimeLeft is { } left
        ? $"{Environment.NewLine}Pastikan pemain masih bisa masuk, lalu ketik confirm dalam {Wording.Duration(left)}. Tanpa confirm, mode kembali ke monitor."
        : "";
}
