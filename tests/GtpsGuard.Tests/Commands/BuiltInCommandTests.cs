using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.Commands;

public sealed class BuiltInCommandTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly ListLogger<ReloadCommand> _reloadLogger = new();
    private readonly ConfigStore _config;

    public BuiltInCommandTests()
    {
        WriteConfig("""{ "monitor": { "summaryMinutes": 7 } }""");
        _config = ConfigStore.Open(_folder.PathOf("config.json"), () => new HashSet<int> { 3389 }).Store!;
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Reload_confirms_a_valid_file()
    {
        WriteConfig("""{ "monitor": { "summaryMinutes": 8 } }""");

        var answer = Reload();

        Assert.Equal(8, _config.Current.Monitor.SummaryMinutes);
        Assert.DoesNotContain("ditolak", answer);
        Assert.Single(_reloadLogger.MessagesAt(LogLevel.Information));
    }

    [Fact]
    public void Reload_lists_every_mistake_and_says_the_old_settings_stay()
    {
        WriteConfig("""{ "monitor": { "summaryMinutes": 0 }, "warna": 1 }""");

        var answer = Reload();

        Assert.Equal(7, _config.Current.Monitor.SummaryMinutes);
        Assert.Contains("ditolak", answer);
        Assert.Contains("monitor.summaryMinutes", answer);
        Assert.Contains("warna", answer);
        Assert.Single(_reloadLogger.MessagesAt(LogLevel.Warning));
    }

    [Fact]
    public void Mode_shows_the_current_mode()
    {
        Assert.Contains("monitor", new ModeCommand(_config).Execute([]));
    }

    [Fact]
    public void Mode_protect_is_refused_with_the_reason()
    {
        var answer = new ModeCommand(_config).Execute(["protect"]);

        Assert.Contains("belum tersedia", answer);
        Assert.Equal(GuardMode.Monitor, _config.Current.Mode);
    }

    [Fact]
    public void Mode_with_an_unknown_value_lists_the_choices()
    {
        var answer = new ModeCommand(_config).Execute(["galak"]);

        Assert.Contains("mode [monitor|protect]", answer);
    }

    [Fact]
    public void Exit_asks_the_application_to_stop()
    {
        var stopped = 0;

        new ExitCommand(() => stopped++).Execute([]);

        Assert.Equal(1, stopped);
    }

    private string Reload() => new ReloadCommand(_config, _reloadLogger).Execute([]);

    private void WriteConfig(string json) => File.WriteAllText(_folder.PathOf("config.json"), json);
}
