using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Firewall;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.App;

public sealed class ProtectionServiceTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new();
    private readonly ListLogger<ProtectionService> _logger = new();
    private readonly UdpFilterHost _host;
    private readonly BanList _bans;
    private readonly ModeController _modes;
    private readonly ProtectionService _service;

    private GuardConfig _config = new() { Monitor = new MonitorConfig { SummaryMinutes = 1 } };

    public ProtectionServiceTests()
    {
        var state = StateStore.Open(_folder.PathOf("state.json"), out _);
        _host = new UdpFilterHost(_time);
        _bans = new BanList(() => _config.Ban, _time);
        _modes = new ModeController(() => _config, default, state, _time, new ListLogger<ModeController>());
        _service = new ProtectionService(
            _host, new AccessRules(() => _config, state, _bans), _modes, _bans,
            () => new FirewallStatus(0, IsEffective: true), () => WebSnapshot.None, () => _config, _time, _logger);
    }

    public void Dispose()
    {
        _service.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void New_ban_reaches_the_filter_within_a_second_and_leaves_it_again()
    {
        Assert.True(AddressRange.TryParse("203.0.113.7", out var target, out _));
        _bans.Add(target, "coba");
        Pass(1);
        Assert.Equal(Verdict.Blocked, Send("203.0.113.7", EnetPackets.Connect()));

        Pass(601);

        Assert.Equal(Verdict.Newcomer, Send("203.0.113.7", EnetPackets.Connect()));
    }

    [Fact]
    public void Reloaded_limits_reach_the_filter()
    {
        _config = _config with { UdpFilter = new UdpFilterConfig { PacketsPerSecondPerIp = 123 } };

        Pass(1);

        Assert.Equal(123, _host.Filter.Rules.Limits.PacketsPerSecond);
    }

    [Fact]
    public void Unconfirmed_protect_ends_by_itself()
    {
        _modes.Switch(GuardMode.Protect);

        Pass(301);

        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Loss_of_players_ends_an_unconfirmed_protect()
    {
        _host.Flows.StartWatching(_time.GetTimestamp());
        for (var i = 1; i <= 20; i++)
        {
            var player = Key($"203.0.113.{i}");
            _host.Flows.NoteReply(player, _time.GetTimestamp());
            _host.Flows.NoteReply(player, _time.GetTimestamp());
            _host.Flows.Find(player)!.NoteHeard(_time.GetTimestamp());
        }

        Pass(1);
        Assert.Equal(20, _service.ReadSnapshot().Players);

        _modes.Switch(GuardMode.Protect);
        Pass(40);

        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Senders_that_never_finish_connecting_are_forgotten()
    {
        _host.Flows.NoteReply(Key("203.0.113.7"), _time.GetTimestamp());

        Pass(40);

        Assert.Null(_host.Flows.Find(Key("203.0.113.7")));
    }

    [Fact]
    public void Trouble_inside_the_filter_is_logged_once_per_kind()
    {
        for (var i = 0; i < 3; i++)
        {
            _host.Filter.Rules = null!;
            Send("203.0.113.7", EnetPackets.Data());
            Pass(1);
        }

        Assert.Single(_logger.MessagesAt(LogLevel.Error));
    }

    [Fact]
    public void Failed_sends_are_reported_once_in_the_next_summary()
    {
        _host.NoteSendFailure();

        Pass(61);
        Assert.Single(_logger.MessagesAt(LogLevel.Warning));

        Pass(61);
        Assert.Single(_logger.MessagesAt(LogLevel.Warning));
    }

    [Fact]
    public void Drop_rate_counts_only_what_was_really_dropped()
    {
        Pass(1);
        for (var i = 0; i < 40; i++)
            Send("203.0.113.7", [], isEnforcing: i % 2 == 0);

        Pass(1);
        Assert.Equal(20, _service.ReadSnapshot().DroppedPerSecond, tolerance: 0.01);

        Pass(1);
        Assert.Equal(0, _service.ReadSnapshot().DroppedPerSecond);
    }

    [Fact]
    public void Counts_start_over_when_the_mode_changes()
    {
        for (var i = 0; i < 50; i++)
            Send("203.0.113.7", [], isEnforcing: false);
        Pass(1);
        Assert.Equal(50, _service.ReadSnapshot().Counts.Dropped);

        _modes.Switch(GuardMode.Protect);
        Assert.Equal(0, _service.ReadSnapshot().Counts.Seen);
        Send("203.0.113.7", []);
        Pass(1);

        Assert.Equal(1, _service.ReadSnapshot().Counts.Dropped);
    }

    [Fact]
    public void Summary_never_mixes_two_modes()
    {
        for (var i = 0; i < 40; i++)
            Send("203.0.113.7", [], isEnforcing: false);
        Pass(55);
        _modes.Switch(GuardMode.Protect);
        Pass(1);
        for (var i = 0; i < 3; i++)
            Send("203.0.113.7", []);
        Pass(61);

        var messages = _logger.MessagesAt(LogLevel.Information).ToList();
        Assert.Equal(2, messages.Count);
        Assert.Contains("40 dari 40 paket game akan dibuang", messages[0]);
        Assert.Contains("3 dari 3 paket game dibuang", messages[1]);
    }

    [Fact]
    public void Filter_that_cannot_keep_up_is_reported_but_not_every_second()
    {
        for (var i = 0; i < 5; i++)
        {
            _host.NoteDelay(TimeSpan.FromMilliseconds(700));
            Pass(1);
        }

        Assert.Equal(TimeSpan.FromMilliseconds(700), _service.ReadSnapshot().QueueDelay);
        Assert.Contains("700 ms", Assert.Single(_logger.MessagesAt(LogLevel.Warning)));

        Pass(1);
        Assert.Equal(TimeSpan.Zero, _service.ReadSnapshot().QueueDelay);
    }

    [Theory]
    [InlineData(GuardMode.Monitor, "akan dibuang kalau protect menyala")]
    [InlineData(GuardMode.Protect, "paket game dibuang")]
    public void Summary_explains_what_was_dropped_and_why(GuardMode mode, string expected)
    {
        _modes.Switch(mode);
        Pass(1);
        for (var i = 0; i < 30; i++)
            Send("203.0.113.7", []);
        Send("203.0.113.7", EnetPackets.Data());
        Pass(61);

        var messages = _logger.MessagesAt(LogLevel.Information).ToList();

        Assert.Equal(2, messages.Count);
        Assert.Contains("30 dari 31", messages[0]);
        Assert.Contains("ukuran aneh 30", messages[0]);
        Assert.Contains(expected, messages[0]);
        Assert.Contains("1 paket belum pasti", messages[1]);

        Pass(61);
        Assert.Equal(2, _logger.Entries.Count);
    }

    private static FlowKey Key(string address)
    {
        Assert.True(ClientAddress.TryParse(address, out var parsed));
        return new FlowKey(parsed, 5000, Packets.GamePort);
    }

    private void Pass(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _service.Tick();
        }
    }

    private Verdict Send(string address, byte[] payload, bool isEnforcing = true) =>
        _host.Filter.Decide(Packets.Udp(address, 5000, payload), _time.GetTimestamp(), isEnforcing);
}
