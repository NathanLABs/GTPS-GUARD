using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Firewall;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.App;

public sealed class FirewallServiceTests : IAsyncLifetime
{
    private readonly TempFolder _folder = new();
    private readonly FakeFirewall _firewall = new();
    private readonly ListLogger<FirewallService> _logger = new();
    private readonly BanList _bans;
    private readonly AccessRules _access;
    private readonly FirewallService _service;

    private volatile GuardConfig _config = new();
    private volatile bool _isProtecting;
    private volatile bool _isWebOpen;
    private HashSet<int> _rdpPorts = [3389];

    public FirewallServiceTests()
    {
        _bans = new BanList(() => _config.Ban, TimeProvider.System);
        _access = new AccessRules(() => _config, StateStore.Open(_folder.PathOf("state.json"), out _), _bans);
        _service = new FirewallService(
            _firewall, _access, () => _config, () => _isProtecting, () => _isWebOpen, () => _rdpPorts, TimeProvider.System, _logger,
            writeEvery: TimeSpan.FromMilliseconds(400), lookEvery: TimeSpan.FromMilliseconds(600));
    }

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await _service.StopAsync(CancellationToken.None);
        _service.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task Rules_left_by_a_crash_are_removed_at_the_next_start()
    {
        AddLeftover();

        await _service.StartAsync(Cancelled);
        await Until(() => _logger.Entries.Count == 1);

        Assert.Empty(_firewall.Rules);
        Assert.Contains("1 aturan", Assert.Single(_logger.MessagesAt(LogLevel.Information)));
    }

    [Fact]
    public async Task Bans_reach_the_firewall_only_while_protecting()
    {
        Ban("203.0.113.7");
        await _service.StartAsync(Cancelled);
        await Task.Delay(300, Cancelled);
        Assert.Empty(_firewall.Rules);

        _isProtecting = true;
        await Until(() => _service.Status.Rules == 2);
        Assert.All(_firewall.Rules.Values, rule => Assert.Equal("203.0.113.7", rule.RemoteAddresses));
        Assert.Equal(["17091", "80,443"], _firewall.Rules.Values.Select(r => r.LocalPorts).Order());

        _isProtecting = false;
        await Until(() => _service.Status.Rules == 0);
        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public async Task Quick_series_of_bans_is_written_in_one_go()
    {
        Ban("203.0.113.1");
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Rules == 2);

        for (var i = 10; i < 40; i += 2)
            Ban($"203.0.113.{i}");
        await Until(() => _firewall.Rules["GTPSGuard_Ban_UDP_01"].RemoteAddresses.Split(',').Length == 16);

        Assert.InRange(_firewall.Calls.Count, 4, 6);
    }

    [Fact]
    public async Task Lifted_ban_disappears_from_the_firewall()
    {
        Ban("203.0.113.7");
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Rules == 2);

        _bans.Remove(Range("203.0.113.7"));
        _access.Refresh();

        await Until(() => _firewall.Rules.IsEmpty);
    }

    [Fact]
    public async Task Stopping_takes_every_rule_along()
    {
        Ban("203.0.113.7");
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Rules == 2);

        await _service.StopAsync(Cancelled);

        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public async Task Port_that_became_a_remote_desktop_port_is_left_out()
    {
        Ban("203.0.113.7");
        _rdpPorts = [3389, 17091];
        _isProtecting = true;

        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Rules == 1);

        Assert.Equal("80,443", Assert.Single(_firewall.Rules).Value.LocalPorts);
    }

    [Fact]
    public async Task Refused_change_is_reported_and_tried_again()
    {
        Ban("203.0.113.7");
        _firewall.Refuse = "*";
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Problem.Length > 0);
        Assert.Empty(_firewall.Rules);

        _firewall.Refuse = null;
        await Until(() => _firewall.Rules.Count == 2 && _service.Status.Problem.Length == 0);
    }

    [Fact]
    public async Task Rules_go_at_once_when_protection_ends_and_refused_ones_are_tried_again()
    {
        Ban("203.0.113.7");
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Rules == 2);
        _firewall.Refuse = "*";
        _firewall.Calls.Clear();

        _isProtecting = false;
        await Until(() => _service.Status.Problem.Length > 0);
        await Task.Delay(250, Cancelled);
        Assert.Equal(2, _firewall.Calls.Count);
        Assert.False(_service.IsClear);

        _firewall.Refuse = null;
        await Until(() => _service.IsClear);
        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public async Task Web_ports_come_from_the_settings()
    {
        _config = new GuardConfig { Web = new WebConfig { HttpPorts = [8080], HttpsPorts = [] } };
        Ban("203.0.113.7");
        _isProtecting = true;

        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Rules == 2);

        Assert.Contains(_firewall.Rules.Values, rule => rule.LocalPorts == "8080");
    }

    [Fact]
    public async Task Web_ports_are_opened_as_long_as_the_proxy_runs_and_even_a_panic_leaves_them_open()
    {
        _isWebOpen = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _firewall.Rules.Count == 1);

        var rule = Assert.Single(_firewall.Rules).Value;
        Assert.Equal((Environment.ProcessPath, "80,443"), (rule.AllowedProgram, rule.LocalPorts));
        Assert.Equal(0, _service.Status.Rules);
        await Until(() => _service.IsClear);

        _isProtecting = true;
        await Until(() => _firewall.Rules.Count == 2);
        _isProtecting = false;
        await Until(() => _service.IsClear);
        Assert.Equal("GTPSGuard_Allow_Web", Assert.Single(_firewall.Rules).Key);

        _isWebOpen = false;
        await Until(() => _firewall.Rules.IsEmpty);
    }

    [Fact]
    public async Task Real_web_server_is_closed_to_outsiders_while_protecting()
    {
        _isWebOpen = _isProtecting = true;

        await _service.StartAsync(Cancelled);
        await Until(() => _firewall.Rules.ContainsKey("GTPSGuard_Block_Upstream"));

        var rule = _firewall.Rules["GTPSGuard_Block_Upstream"];
        Assert.Equal(("8444", "*", ""), (rule.LocalPorts, rule.RemoteAddresses, rule.AllowedProgram));
        Assert.Equal(1, _service.Status.Rules);
    }

    [Fact]
    public async Task Ban_for_the_web_leaves_the_game_alone()
    {
        _bans.Add(Range("203.0.113.7"), "coba", isWebOnly: true);
        _access.Refresh();
        _isProtecting = true;

        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Rules == 1);

        Assert.Equal("GTPSGuard_Ban_TCP_01", Assert.Single(_firewall.Rules).Key);
    }

    [Fact]
    public async Task Leftovers_that_cannot_be_removed_come_with_advice()
    {
        AddLeftover();
        _firewall.Refuse = "*";

        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Problem.Length > 0);

        Assert.Contains("Administrator", _service.Status.Problem);
        Assert.Contains("jalankan lagi sebagai Administrator", _logger.MessagesAt(LogLevel.Warning).First());
    }

    [Fact]
    public async Task Firewall_that_cannot_be_reached_is_reported_once_and_tried_again()
    {
        Ban("203.0.113.7");
        _firewall.Error = new IOException("layanan mati");
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Problem == "layanan mati");
        await Task.Delay(1_000, Cancelled);
        Assert.Single(_logger.MessagesAt(LogLevel.Error));

        _firewall.Error = null;
        await Until(() => _firewall.Rules.Count == 2 && _service.Status.Problem.Length == 0);
    }

    [Fact]
    public async Task Service_never_calls_itself_done_while_rules_are_still_being_written()
    {
        Ban("203.0.113.7");
        using var isWriting = new ManualResetEventSlim();
        using var mayGoOn = new ManualResetEventSlim();
        _firewall.WhileWriting = () =>
        {
            isWriting.Set();
            mayGoOn.Wait(TimeSpan.FromSeconds(20));
        };
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => isWriting.IsSet);

        _isProtecting = false;
        await Task.Delay(300, Cancelled);
        Assert.False(_service.IsClear);

        mayGoOn.Set();
        await Until(() => _service.IsClear);
        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public async Task Unreachable_firewall_without_any_rule_of_ours_does_not_hold_up_a_panic()
    {
        _firewall.Error = new IOException("layanan mati");

        await _service.StartAsync(Cancelled);

        await Until(() => _service.IsClear);
    }

    [Fact]
    public async Task Rules_deleted_by_someone_else_come_back()
    {
        Ban("203.0.113.7");
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _service.Status.Rules == 2);

        _firewall.Rules.Clear();

        await Until(() => _firewall.Rules.Count == 2);
    }

    [Fact]
    public async Task Firewall_that_is_switched_off_is_noticed()
    {
        _firewall.State = _firewall.State with { ProfilesInUse = new Dictionary<string, bool> { ["Public"] = false } };

        await _service.StartAsync(Cancelled);
        await Until(() => !_service.Status.IsEffective);
    }

    private void AddLeftover() => _firewall.Rules["GTPSGuard_Ban_UDP_01"] =
        new FirewallRule("GTPSGuard_Ban_UDP_01", FirewallProtocol.Udp, "17091", "192.0.2.1");

    private void Ban(string address)
    {
        _bans.Add(Range(address), "coba");
        _access.Refresh();
    }

    private static AddressRange Range(string text)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return range;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Kondisi tidak tercapai dalam 20 detik.");
            await Task.Delay(5, Cancelled);
        }
    }
}
