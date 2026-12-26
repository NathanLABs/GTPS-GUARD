using GtpsGuard.Bans;
using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.Commands;

public sealed class BuiltInCommandTests : IDisposable
{
    private const string FileName = "server2.json";

    private readonly TempFolder _folder = new();
    private readonly ListLogger<ReloadCommand> _reloadLogger = new();
    private readonly ConfigStore _config;
    private readonly ModeController _modes;
    private readonly AccessRules _access;
    private readonly List<CheckResult> _checks = [];

    public BuiltInCommandTests()
    {
        WriteConfig("""{ "monitor": { "summaryMinutes": 7 } }""");
        _config = ConfigStore.Open(_folder.PathOf(FileName), () => new HashSet<int> { 3389 }).Store!;
        var state = StateStore.Open(_folder.PathOf("state.json"), out _);
        _modes = new ModeController(
            () => _config.Current, default, state, TimeProvider.System, new ListLogger<ModeController>());
        _access = new AccessRules(() => _config.Current, state, new BanList(() => _config.Current.Ban, TimeProvider.System));
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Reload_confirms_a_valid_file()
    {
        WriteConfig("""{ "monitor": { "summaryMinutes": 8 } }""");

        var answer = Reload();

        Assert.Equal(8, _config.Current.Monitor.SummaryMinutes);
        Assert.DoesNotContain("ditolak", answer);
        Assert.Contains(FileName, Assert.Single(_reloadLogger.MessagesAt(LogLevel.Information)));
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
        Assert.Contains(FileName, Assert.Single(_reloadLogger.MessagesAt(LogLevel.Warning)));
    }

    [Fact]
    public void Reload_follows_a_changed_mode_and_asks_for_a_confirmation()
    {
        WriteConfig("""{ "mode": "protect" }""");
        Assert.Contains("confirm", Reload());
        Assert.Equal(GuardMode.Protect, _modes.Current);

        WriteConfig("""{ "mode": "monitor" }""");
        Reload();
        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Reload_refuses_protect_for_the_same_reasons_as_the_command()
    {
        _checks.Add(new("Driver", CheckOutcome.Failed, "file tidak ada", "salin filenya", IsRequired: true));
        WriteConfig("""{ "mode": "protect", "monitor": { "summaryMinutes": 9 } }""");

        var answer = Reload();

        Assert.Contains("file tidak ada", answer);
        Assert.Equal(GuardMode.Monitor, _modes.Current);
        Assert.Equal(9, _config.Current.Monitor.SummaryMinutes);
        Assert.Contains("tetap monitor", Reload());
    }

    [Fact]
    public void Reload_does_not_undo_a_panic()
    {
        WriteConfig("""{ "mode": "protect" }""");
        Reload();
        _modes.Switch(GuardMode.Monitor);

        WriteConfig("""{ "mode": "protect", "monitor": { "summaryMinutes": 9 } }""");
        Reload();

        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Reload_says_when_the_mode_in_the_file_is_not_the_one_in_use()
    {
        _modes.Switch(GuardMode.Protect);

        Assert.Contains("tetap protect", Reload());
    }

    [Fact]
    public void Reload_with_other_limits_asks_for_a_new_confirmation()
    {
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();
        Assert.DoesNotContain("confirm", Reload());

        WriteConfig("""{ "udpFilter": { "packetsPerSecondPerIp": 100 } }""");

        Assert.Contains("confirm", Reload());
        Assert.NotNull(_modes.ConfirmTimeLeft);
    }

    [Fact]
    public void Reloaded_blacklist_applies_at_once()
    {
        WriteConfig("""{ "access": { "blacklist": ["203.0.113.0/24"] } }""");

        Reload();

        Assert.Equal("203.0.113.0/24", Assert.Single(_access.Current.Blocked.Ranges).ToString());
    }

    [Fact]
    public void Exit_asks_the_application_to_stop()
    {
        var stopped = 0;

        new ExitCommand(() => stopped++).Execute([]);

        Assert.Equal(1, stopped);
    }

    private string Reload() =>
        new ReloadCommand(_config, _modes, new ProtectGate(_modes, () => _checks), _access, _reloadLogger).Execute([]);

    private void WriteConfig(string json) => File.WriteAllText(_folder.PathOf(FileName), json);
}
