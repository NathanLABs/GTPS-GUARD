using GtpsGuard.Logging;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Logging;

public sealed class LineLoggerProviderTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
    private LogLevel _minimumLevel = LogLevel.Information;

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Messages_reach_the_file_with_the_short_class_name_as_source()
    {
        var lines = Log(provider =>
            provider.CreateLogger("GtpsGuard.Monitoring.MonitorService").LogInformation("Port {Port} aktif", 17091));

        Assert.Equal(["2026-12-25 10:00:00.000 +00:00 [INFO] MonitorService: Port 17091 aktif"], lines);
    }

    [Fact]
    public void Level_can_change_while_the_application_runs()
    {
        var lines = Log(provider =>
        {
            var logger = provider.CreateLogger("Uji");
            logger.LogDebug("tidak ditulis");
            _minimumLevel = LogLevel.Debug;
            logger.LogDebug("ditulis");
            _minimumLevel = LogLevel.Error;
            logger.LogWarning("tidak ditulis juga");
        });

        Assert.EndsWith("[DEBUG] Uji: ditulis", Assert.Single(lines));
    }

    [Fact]
    public void Exception_details_are_written()
    {
        var lines = Log(provider =>
            provider.CreateLogger("Uji").LogError(new InvalidOperationException("sebab asli"), "Gagal"));

        Assert.Contains(lines, line => line.Contains("sebab asli"));
    }

    [Fact]
    public void Warning_gets_through_when_ordinary_lines_filled_the_queue()
    {
        var output = new BlockedOutput();
        using (var writer = new BackgroundLineWriter(output, _time, _ => "hilang", capacity: 8))
        {
            var logger = new LineLoggerProvider(writer, LogLine.ForConsole, () => LogLevel.Debug, _time).CreateLogger("Uji");
            for (var i = 0; i < 100; i++)
                logger.LogInformation("biasa");
            logger.LogWarning("penting");
            output.Gate.Set();
        }

        Assert.Contains(output.Lines, line => line.EndsWith("penting"));
    }

    private sealed class BlockedOutput : ILineOutput
    {
        public ManualResetEventSlim Gate { get; } = new();

        public List<string> Lines { get; } = [];

        public void WriteLine(string line)
        {
            Gate.Wait();
            Lines.Add(line);
        }

        public void Flush() { }

        public void Close() { }
    }

    private string[] Log(Action<LineLoggerProvider> action)
    {
        var options = new LogFileOptions(_folder.FullPath, 1_000_000, 10_000_000, 14);
        using (var writer = new BackgroundLineWriter(new RollingLogFile(() => options, _time), _time, _ => "hilang"))
        using (var provider = new LineLoggerProvider(writer, LogLine.ForFile, () => _minimumLevel, _time))
            action(provider);

        return File.ReadAllLines(Assert.Single(Directory.GetFiles(_folder.FullPath)));
    }
}
