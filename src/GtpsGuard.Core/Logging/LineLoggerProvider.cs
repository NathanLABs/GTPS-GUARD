using Microsoft.Extensions.Logging;

namespace GtpsGuard.Logging;

/// <summary>Menghubungkan log standar .NET ke penulis baris, baik untuk file maupun console.</summary>
/// <param name="writer">Penulis baris. Pemanggil yang menutupnya, setelah semua log selesai dipakai.</param>
/// <param name="format">Mengubah catatan menjadi teks.</param>
/// <param name="readMinimumLevel">Dibaca setiap kali, supaya reload config langsung berlaku.</param>
/// <param name="time">Sumber waktu.</param>
public sealed class LineLoggerProvider(
    BackgroundLineWriter writer, Func<LogEntry, string> format, Func<LogLevel> readMinimumLevel, TimeProvider time)
    : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) =>
        new LineLogger(this, categoryName[(categoryName.LastIndexOf('.') + 1)..]);

    public void Dispose()
    {
    }

    private sealed class LineLogger(LineLoggerProvider owner, string source) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= owner.ReadMinimumLevel();

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                owner.Write(new LogEntry(owner.Now, logLevel, source, formatter(state, exception), exception));
        }
    }

    private DateTimeOffset Now => time.GetLocalNow();

    private LogLevel ReadMinimumLevel() => readMinimumLevel();

    private void Write(LogEntry entry) => writer.Post(format(entry), important: entry.Level >= LogLevel.Warning);
}
