using GtpsGuard.Configuration;

namespace GtpsGuard.Logging;

public sealed record LogFileOptions(string Folder, long MaxFileBytes, long MaxTotalBytes, int RetentionDays)
{
    private const long Megabyte = 1024 * 1024;

    public static LogFileOptions From(LoggingConfig config, string baseFolder) => new(
        Path.GetFullPath(config.Directory, baseFolder),
        config.MaxFileSizeMb * Megabyte,
        config.MaxTotalSizeMb * Megabyte,
        config.RetentionDays);
}
