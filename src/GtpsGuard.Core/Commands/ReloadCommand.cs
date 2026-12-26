using GtpsGuard.Configuration;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Commands;

public sealed class ReloadCommand(ConfigStore config, ILogger<ReloadCommand> logger) : IGuardCommand
{
    public string Name => "reload";

    public string Arguments => "";

    public string Description => "membaca ulang file pengaturan";

    public string Execute(IReadOnlyList<string> arguments)
    {
        var file = Path.GetFileName(config.FilePath);
        var result = config.Reload();
        var details = string.Concat(result.Problems.Select(p => $"{Environment.NewLine}  - {p}"));

        if (result.Config is null)
        {
            logger.LogWarning(
                "{File} ditolak karena {Count} masalah, pengaturan lama tetap dipakai", file, result.Problems.Count);
            return $"Pengaturan baru ditolak dan pengaturan lama tetap dipakai. Yang perlu diperbaiki:{details}";
        }

        logger.LogInformation("Pengaturan baru dari {File} sudah dipakai", file);
        return $"Pengaturan baru sudah dipakai.{details}";
    }
}
