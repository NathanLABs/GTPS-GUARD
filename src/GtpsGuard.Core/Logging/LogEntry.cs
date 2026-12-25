using Microsoft.Extensions.Logging;

namespace GtpsGuard.Logging;

public readonly record struct LogEntry(
    DateTimeOffset Time, LogLevel Level, string Source, string Message, Exception? Error = null);
