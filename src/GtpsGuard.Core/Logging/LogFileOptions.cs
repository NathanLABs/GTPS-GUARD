using GtpsGuard.Configuration;

namespace GtpsGuard.Logging;

public sealed record LogFileOptions(string Folder, long MaxFileBytes, long MaxTotalBytes, int RetentionDays)
{
    private const long Megabyte = 1024 * 1024;

    /// <param name="config">Bagian "logging" dari config.json.</param>
    /// <param name="baseFolder">Patokan untuk folder log yang ditulis tanpa nama drive.</param>
    public static LogFileOptions From(LoggingConfig config, string baseFolder) => new(
        Path.GetFullPath(config.Directory, baseFolder),
        config.MaxFileSizeMb * Megabyte,
        config.MaxTotalSizeMb * Megabyte,
        config.RetentionDays);
}
