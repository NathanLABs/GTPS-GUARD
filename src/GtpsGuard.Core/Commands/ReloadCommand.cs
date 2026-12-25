using GtpsGuard.Configuration;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Commands;

public sealed class ReloadCommand(ConfigStore config, ILogger<ReloadCommand> logger) : IGuardCommand
{
    public string Name => "reload";

    public string Arguments => "";

    public string Description => "membaca ulang config.json";

    public string Execute(IReadOnlyList<string> arguments)
    {
        var result = config.Reload();
        var details = string.Concat(result.Problems.Select(p => $"{Environment.NewLine}  - {p}"));

        if (result.Config is null)
        {
            logger.LogWarning(
                "config.json ditolak karena {Count} masalah, pengaturan lama tetap dipakai", result.Problems.Count);
            return $"Pengaturan baru ditolak dan pengaturan lama tetap dipakai. Yang perlu diperbaiki:{details}";
        }

        logger.LogInformation("Pengaturan baru dari config.json sudah dipakai");
        return $"Pengaturan baru sudah dipakai.{details}";
    }
}
