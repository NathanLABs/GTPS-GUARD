using System.Net;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.App.Filtering;

public sealed class UdpFilterServiceTests : IAsyncLifetime
{
    private readonly FakeDriver _driver = new();
    private readonly ListLogger<UdpFilterService> _logger = new();
    private readonly UdpFilterHost _host = new(TimeProvider.System);
    private readonly UdpFilterService _service;

    private volatile GuardConfig _config = new();
    private volatile bool _isProtecting;
    private int _kills;

    public UdpFilterServiceTests() => _service = new UdpFilterService(
        _driver, _host, () => _config, () => _isProtecting, () => Interlocked.Increment(ref _kills),
        TimeProvider.System, _logger, firstPause: TimeSpan.FromMilliseconds(300), healthyAfter: TimeSpan.FromMilliseconds(500));

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await _service.StopAsync(CancellationToken.None);
        _service.Dispose();
    }

    [Fact]
    public async Task Only_a_copy_of_the_traffic_is_read_while_watching()
    {
        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.Watching);

        var opened = Assert.Single(_driver.History);
        Assert.Equal(PortFlags.Sniff | PortFlags.ReceiveOnly, opened.Flags);
        Assert.Equal("inbound and udp and (udp.DstPort == 17091)", opened.Filter);
    }

    [Fact]
    public async Task Switching_the_mode_closes_the_old_port_before_the_new_one_opens()
    {
        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.Watching);

        _isProtecting = true;
        await Until(() => _host.Status.State == FilterState.Blocking);
        _isProtecting = false;
        await Until(() => _host.Status.State == FilterState.Watching);

        Assert.Equal(3, _driver.History.Count);
        Assert.Equal(PortFlags.Divert, _driver.History[1].Flags);
        Assert.All(_driver.History, opened => Assert.Equal(0, opened.StillOpenThen));
        Assert.True(_driver.History[1].Port.IsReleased);
    }

    [Fact]
    public async Task Packets_still_waiting_are_handled_before_the_port_closes()
    {
        _isProtecting = true;
        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.Blocking);
        var port = _driver.Latest;
        var address = IPAddress.Parse("203.0.113.1");
        for (var i = 1; i <= 50; i++)
            port.Deliver(Packets.IPv4(address, address, new byte[i], protocol: 1));

        await _service.StopAsync(Cancelled);

        Assert.Equal(50, port.Sent.Count);
        Assert.True(port.IsReleased);
    }

    [Fact]
    public async Task Changed_ports_are_picked_up()
    {
        await _service.StartAsync(Cancelled);
        await Until(() => _driver.History.Count == 1);

        _config = new GuardConfig { Game = new GameConfig { UdpPorts = [17091, 17095] } };
        await Until(() => _driver.History.Count == 2);

        Assert.Equal("inbound and udp and (udp.DstPort == 17091 or udp.DstPort == 17095)", _driver.History[1].Filter);
    }

    [Fact]
    public async Task Filter_that_is_turned_off_in_the_settings_opens_nothing()
    {
        _config = new GuardConfig { UdpFilter = new UdpFilterConfig { Enabled = false } };
        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.TurnedOff);
        Assert.Empty(_driver.History);

        _config = new GuardConfig();
        await Until(() => _host.Status.State == FilterState.Watching);

        _config = new GuardConfig { UdpFilter = new UdpFilterConfig { Enabled = false } };
        await Until(() => _host.Status.State == FilterState.TurnedOff);
        Assert.True(_driver.Latest.IsReleased);
    }

    [Fact]
    public async Task Missing_driver_is_explained_once_and_tried_again()
    {
        _isProtecting = true;
        _driver.Error = new DriverException("drivernya tidak ada", "salin drivernya");
        await _service.StartAsync(Cancelled);
        await Until(() => _driver.Attempts >= 2);

        Assert.Equal(new FilterStatus(FilterState.Failed, "drivernya tidak ada", "salin drivernya"), _host.Status);
        Assert.Contains("drivernya tidak ada", Assert.Single(_logger.MessagesAt(LogLevel.Error)));

        _driver.Error = null;
        await Until(() => _host.Status.State == FilterState.Blocking);
    }

    [Fact]
    public async Task Every_new_trouble_is_logged_even_when_it_looks_like_the_last_one()
    {
        _driver.Error = new DriverException("rusak", "betulkan");
        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.Failed);
        _driver.Error = null;
        await Until(() => _host.Status.State == FilterState.Watching);

        _driver.Latest.Fail(new InvalidOperationException("rusak"));
        await Until(() => _driver.History.Count == 2);

        Assert.Equal(2, _logger.MessagesAt(LogLevel.Warning).Count());
    }

    [Fact]
    public async Task Lost_connection_to_the_driver_is_noticed()
    {
        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.Watching);

        _driver.Latest.StopReceiving();
        await Until(() => _driver.History.Count == 2);

        Assert.Contains("terputus", Assert.Single(_logger.MessagesAt(LogLevel.Warning)));
    }

    [Fact]
    public async Task Pause_after_a_failure_ends_early_when_the_mode_changes()
    {
        _driver.Error = new DriverException("rusak", "betulkan");
        await _service.StartAsync(Cancelled);
        await Until(() => _driver.Attempts >= 4);
        _driver.Error = null;
        var attempts = _driver.Attempts;

        _isProtecting = true;
        await Until(() => _host.Status.State == FilterState.Blocking, TimeSpan.FromSeconds(1.2));

        Assert.Equal(attempts + 1, _driver.Attempts);
    }

    [Fact]
    public async Task Pause_is_short_again_after_the_filter_ran_well_for_a_while()
    {
        _driver.Prepare = port => _ = Task.Delay(700).ContinueWith(_ => port.StopReceiving(), TaskScheduler.Default);
        await _service.StartAsync(Cancelled);

        // tiap putus cuma nunggu 300 ms lagi, gak makin lama
        await Until(() => _driver.History.Count == 5, TimeSpan.FromSeconds(7));
    }

    [Fact]
    public async Task Server_replies_are_watched_as_soon_as_the_driver_works_again()
    {
        var replies = new ReplyWatchService(
            _driver, _host, () => _config, TimeProvider.System, new ListLogger<ReplyWatchService>(),
            firstPause: TimeSpan.FromMinutes(1));
        _driver.Error = new DriverException("drivernya tidak ada", "salin drivernya");
        await replies.StartAsync(Cancelled);
        await _service.StartAsync(Cancelled);
        await Until(() => _driver.Attempts >= 2);
        Assert.Null(_host.Flows.Players);

        _driver.Error = null;
        await Until(() => _host.Flows.Players is not null, TimeSpan.FromSeconds(5));
        await replies.StopAsync(Cancelled);
    }

    [Fact]
    public async Task Panic_while_the_driver_is_opening_leaves_no_blocking_port_behind()
    {
        _isProtecting = true;
        _driver.WhileOpening = () =>
        {
            _isProtecting = false;
            _driver.WhileOpening = null;
        };

        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.Watching);

        Assert.Equal(PortFlags.Divert, _driver.History[0].Flags);
        Assert.True(_driver.History[0].Port.IsReleased);
        Assert.Equal(PortFlags.Sniff | PortFlags.ReceiveOnly, _driver.History[1].Flags);
    }

    [Fact]
    public async Task Broken_loop_lets_go_of_the_port_before_it_waits()
    {
        _isProtecting = true;
        _driver.Prepare = port =>
        {
            port.Fail(new InvalidOperationException("rusak"));
            _driver.Prepare = null;
        };

        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.Failed);

        Assert.True(_driver.History[0].Port.IsReleased);
        await Until(() => _host.Status.State == FilterState.Blocking);
    }

    [Fact]
    public async Task Port_is_closed_even_when_the_driver_refuses_to_stop_reading()
    {
        _isProtecting = true;
        _driver.Prepare = port => port.StopError = new EntryPointNotFoundException("WinDivertShutdown");
        await _service.StartAsync(Cancelled);
        await Until(() => _host.Status.State == FilterState.Blocking);

        _isProtecting = false;
        await Until(() => _driver.History.Count >= 2);

        Assert.True(_driver.History[0].Port.IsReleased);
    }

    [Fact]
    public async Task Stuck_loop_is_replaced_by_a_fresh_one_with_the_same_counts()
    {
        using var mayGoOn = new ManualResetEventSlim();
        _isProtecting = true;
        _driver.Prepare = port =>
        {
            port.OnSend = () =>
            {
                mayGoOn.Wait(TimeSpan.FromSeconds(20));
                return true;
            };
            port.Deliver(Packets.Udp("203.0.113.1", 5000, EnetPackets.Connect()));
            _driver.Prepare = null;
        };

        var stuck = _host.Filter;
        await _service.StartAsync(Cancelled);
        await Until(() => _driver.History.Count == 2);
        await Until(() => _host.Status.State == FilterState.Blocking);
        mayGoOn.Set();

        Assert.NotSame(stuck, _host.Filter);

        Assert.True(_driver.History[0].Port.IsReleased);
        Assert.Equal(0, _kills);
        Assert.Equal(1, _host.Filter.ReadCounts().Seen);
        Assert.Contains(_logger.MessagesAt(LogLevel.Error), message => message.Contains("macet"));
    }

    private static async Task Until(Func<bool> condition, TimeSpan? patience = null)
    {
        var deadline = DateTime.UtcNow + (patience ?? TimeSpan.FromSeconds(20));
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Kondisi tidak tercapai tepat waktu.");
            await Task.Delay(5, Cancelled);
        }
    }
}
