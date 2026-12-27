using GtpsGuard.Configuration;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Protection;

public sealed class ModeControllerTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new();
    private readonly ListLogger<ModeController> _logger = new();

    private GuardConfig _config = new();
    private DateTimeOffset _configWrittenAt;
    private StateStore _state;
    private ModeController _modes;

    public ModeControllerTests() => Restart();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void First_start_only_watches()
    {
        Assert.Equal(GuardMode.Monitor, _modes.Current);
        Assert.Equal(ConfirmResult.NotProtecting, _modes.Confirm());
    }

    [Fact]
    public void Protect_without_confirmation_falls_back_after_five_minutes()
    {
        _modes.Switch(GuardMode.Protect);
        Assert.Equal(TimeSpan.FromMinutes(5), _modes.ConfirmTimeLeft);

        Pass(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        Assert.Equal(GuardMode.Protect, _modes.Current);

        Pass(TimeSpan.FromSeconds(1));
        Assert.Equal(GuardMode.Monitor, _modes.Current);
        Assert.Contains("tidak dikonfirmasi", Assert.Single(_logger.MessagesAt(LogLevel.Warning)));
        Assert.Equal(ConfirmResult.NotProtecting, _modes.Confirm());
    }

    [Fact]
    public void Confirmed_protect_stays_and_is_never_asked_again()
    {
        _modes.Switch(GuardMode.Protect);
        Assert.Equal(ConfirmResult.Confirmed, _modes.Confirm());
        Assert.Equal(ConfirmResult.AlreadyConfirmed, _modes.Confirm());

        Pass(TimeSpan.FromHours(1));
        _modes.Switch(GuardMode.Monitor);
        _modes.Switch(GuardMode.Protect);

        Assert.Null(_modes.ConfirmTimeLeft);
        Pass(TimeSpan.FromHours(1));
        Assert.Equal(GuardMode.Protect, _modes.Current);
    }

    [Fact]
    public void Deadline_of_an_earlier_attempt_does_not_end_a_later_one()
    {
        _modes.Switch(GuardMode.Protect);
        Pass(TimeSpan.FromMinutes(1));
        _modes.Switch(GuardMode.Monitor);
        Pass(TimeSpan.FromMinutes(2));
        _modes.Switch(GuardMode.Protect);

        Pass(TimeSpan.FromMinutes(4));

        Assert.Equal(GuardMode.Protect, _modes.Current);
    }

    [Fact]
    public void Choosing_protect_twice_does_not_extend_the_deadline()
    {
        _modes.Switch(GuardMode.Protect);
        Pass(TimeSpan.FromMinutes(4));

        _modes.Switch(GuardMode.Protect);

        Assert.Equal(TimeSpan.FromMinutes(1), _modes.ConfirmTimeLeft);
    }

    [Fact]
    public void Protect_chosen_by_command_survives_a_restart()
    {
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();

        Restart();

        Assert.Equal(GuardMode.Protect, _modes.Current);
        Assert.Null(_modes.ConfirmTimeLeft);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Leaving_protect_survives_a_restart_even_when_the_config_says_protect(bool byDeadline)
    {
        _config = new GuardConfig { Mode = GuardMode.Protect };
        Restart();
        Assert.Equal(GuardMode.Protect, _modes.Current);

        if (byDeadline)
            Pass(TimeSpan.FromMinutes(5));
        else
            _modes.Switch(GuardMode.Monitor);
        Restart();

        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Mode_changed_in_the_config_later_wins_over_the_older_command()
    {
        _config = new GuardConfig { Mode = GuardMode.Protect };
        Restart();
        _modes.Switch(GuardMode.Monitor);

        EditConfig(GuardMode.Monitor);
        Restart();
        EditConfig(GuardMode.Protect);
        Restart();

        Assert.Equal(GuardMode.Protect, _modes.Current);
    }

    [Fact]
    public void Panic_wins_over_a_mode_that_was_written_earlier_but_never_loaded()
    {
        EditConfig(GuardMode.Protect);
        var edited = _config;
        _config = new GuardConfig { Mode = GuardMode.Monitor };
        Pass(TimeSpan.FromSeconds(5));
        _modes.Switch(GuardMode.Monitor);

        _config = edited;
        Restart();
        Assert.Equal(GuardMode.Monitor, _modes.Current);
        Restart();
        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Monitor_written_in_the_config_is_followed_whatever_the_date_of_the_file()
    {
        EditConfig(GuardMode.Protect);
        Restart();
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();

        // misalnya config.json dikembalikan dari cadangan, tanggalnya ikut yang lama
        _config = new GuardConfig { Mode = GuardMode.Monitor };
        _configWrittenAt = _time.GetUtcNow().AddDays(-1);
        Restart();

        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Protect_in_an_old_config_counts_once_the_file_is_saved_again()
    {
        _modes.Switch(GuardMode.Monitor);
        _config = new GuardConfig { Mode = GuardMode.Protect };
        _configWrittenAt = _time.GetUtcNow().AddDays(-1);
        Restart();
        Assert.Equal(GuardMode.Monitor, _modes.Current);

        EditConfig(GuardMode.Protect);
        Restart();

        Assert.Equal(GuardMode.Protect, _modes.Current);
    }

    [Fact]
    public void Damaged_state_file_means_only_watching()
    {
        _config = new GuardConfig { Mode = GuardMode.Protect };
        File.WriteAllText(_folder.PathOf("config.state.json"), "{ rusak");

        Restart();

        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Reload_follows_the_mode_in_the_file_only_when_that_line_changed()
    {
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();

        Reload(_config with { Monitor = new MonitorConfig { SummaryMinutes = 9 } });
        Assert.Equal(GuardMode.Protect, _modes.Current);

        Reload(_config with { Mode = GuardMode.Protect });
        Assert.Equal(GuardMode.Protect, _modes.Current);

        Reload(_config with { Mode = GuardMode.Monitor });
        Assert.Equal(GuardMode.Monitor, _modes.Current);

        Restart();
        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    public static TheoryData<GameConfig, UdpFilterConfig> OtherLimits => new()
    {
        { new GameConfig { Slots = 20 }, new UdpFilterConfig() },
        { new GameConfig { UdpPorts = [17095] }, new UdpFilterConfig() },
        { new GameConfig(), new UdpFilterConfig { PacketsPerSecondPerIp = 100 } },
        { new GameConfig(), new UdpFilterConfig { KilobytesPerSecondPerIp = 50 } },
        { new GameConfig(), new UdpFilterConfig { ConnectionsPerIp = 3 } },
        { new GameConfig(), new UdpFilterConfig { Enabled = false } }
    };

    [Theory]
    [MemberData(nameof(OtherLimits))]
    public void Changed_limits_have_to_be_confirmed_again(GameConfig game, UdpFilterConfig filter)
    {
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();

        Reload(_config with { Game = game, UdpFilter = filter });

        Assert.Equal(TimeSpan.FromMinutes(5), _modes.ConfirmTimeLeft);
        Pass(TimeSpan.FromMinutes(5));
        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Limits_corrected_shortly_before_the_deadline_get_their_own_five_minutes()
    {
        _modes.Switch(GuardMode.Protect);
        Pass(TimeSpan.FromSeconds(290));

        Reload(_config with { UdpFilter = new UdpFilterConfig { PacketsPerSecondPerIp = 5_000 } });
        Assert.Equal(TimeSpan.FromMinutes(5), _modes.ConfirmTimeLeft);

        Pass(TimeSpan.FromSeconds(10));
        Reload(_config with { Monitor = new MonitorConfig { SummaryMinutes = 9 } });
        Assert.Equal(TimeSpan.FromSeconds(290), _modes.ConfirmTimeLeft);
    }

    [Theory]
    [InlineData(100, 45, GuardMode.Monitor)]
    [InlineData(12, 10, GuardMode.Protect)]
    public void New_limits_are_judged_by_the_players_of_that_moment(int before, int after, GuardMode expected)
    {
        Pass(TimeSpan.FromSeconds(5), players: 40);
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();
        Pass(TimeSpan.FromSeconds(60), before);

        Reload(_config with { UdpFilter = new UdpFilterConfig { PacketsPerSecondPerIp = 100 } });
        Pass(TimeSpan.FromSeconds(40), after);

        Assert.Equal(expected, _modes.Current);
    }

    [Fact]
    public void Turning_on_the_web_proxy_or_changing_its_limits_has_to_be_confirmed_too()
    {
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();

        _config = _config with { Web = new WebConfig { Enabled = true } };
        _modes.CheckLimits();
        Assert.NotNull(_modes.ConfirmTimeLeft);
        _modes.Confirm();

        _config = _config with { Web = _config.Web with { Limits = new WebLimitsConfig { LoginsPerSecondPerIp = 1 } } };
        _modes.CheckLimits();
        Assert.NotNull(_modes.ConfirmTimeLeft);
        _modes.Confirm();

        _config = _config with { Web = _config.Web with { LoginPaths = new PathList(["/masuk"]) } };
        _modes.CheckLimits();
        Assert.NotNull(_modes.ConfirmTimeLeft);
    }

    [Fact]
    public void Going_back_to_the_confirmed_limits_needs_no_confirmation()
    {
        var confirmed = _config;
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();
        Reload(_config with { UdpFilter = new UdpFilterConfig { PacketsPerSecondPerIp = 100 } });

        Reload(confirmed);

        Assert.Null(_modes.ConfirmTimeLeft);
    }

    [Fact]
    public void Limits_changed_while_only_watching_are_asked_about_at_the_next_protect()
    {
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();
        _modes.Switch(GuardMode.Monitor);
        Reload(_config with { UdpFilter = new UdpFilterConfig { Enabled = false } });
        Assert.Null(_modes.ConfirmTimeLeft);

        _modes.Switch(GuardMode.Protect);

        Assert.NotNull(_modes.ConfirmTimeLeft);
    }

    [Fact]
    public void Sudden_loss_of_players_ends_protect_right_away()
    {
        Pass(TimeSpan.FromSeconds(5), players: 40);
        _modes.Switch(GuardMode.Protect);

        Pass(TimeSpan.FromSeconds(29), players: 15);
        Assert.Equal(GuardMode.Protect, _modes.Current);

        Pass(TimeSpan.FromSeconds(2), players: 15);
        Assert.Equal(GuardMode.Monitor, _modes.Current);
        var reason = Assert.Single(_logger.MessagesAt(LogLevel.Warning));
        Assert.Contains("40", reason);
        Assert.Contains("15", reason);
    }

    [Theory]
    [InlineData(40, 25)]
    [InlineData(8, 0)]
    [InlineData(null, 0)]
    [InlineData(40, null)]
    public void Ordinary_changes_in_the_number_of_players_are_ignored(int? before, int? after)
    {
        Pass(TimeSpan.FromSeconds(5), before);
        _modes.Switch(GuardMode.Protect);

        Pass(TimeSpan.FromMinutes(4), after);

        Assert.Equal(GuardMode.Protect, _modes.Current);
    }

    [Fact]
    public void Losing_players_after_the_confirmation_changes_nothing()
    {
        Pass(TimeSpan.FromSeconds(5), players: 40);
        _modes.Switch(GuardMode.Protect);
        _modes.Confirm();

        Pass(TimeSpan.FromMinutes(10), players: 0);

        Assert.Equal(GuardMode.Protect, _modes.Current);
    }

    [Fact]
    public void State_that_cannot_be_saved_is_reported_but_the_switch_happens()
    {
        Directory.CreateDirectory(_folder.PathOf("config.state.json"));

        _modes.Switch(GuardMode.Protect);

        Assert.Equal(GuardMode.Protect, _modes.Current);
        Assert.Contains("config.state.json", Assert.Single(_logger.MessagesAt(LogLevel.Warning)));
        Assert.NotNull(_modes.SaveProblem);
    }

    private void Pass(TimeSpan duration, int? players = null)
    {
        for (var passed = TimeSpan.Zero; passed < duration; passed += TimeSpan.FromSeconds(1))
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _modes.Tick(players);
        }
    }

    private void EditConfig(GuardMode mode)
    {
        _time.Advance(TimeSpan.FromSeconds(1));
        _config = new GuardConfig { Mode = mode };
        _configWrittenAt = _time.GetUtcNow();
    }

    private void Reload(GuardConfig changed)
    {
        var before = _config;
        _config = changed;
        _modes.FollowConfig(before.Mode);
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_state), nameof(_modes))]
    private void Restart()
    {
        _state = StateStore.Open(_folder.PathOf("config.state.json"), out _);
        _modes = new ModeController(() => _config, _configWrittenAt, _state, _time, _logger);
    }
}
