using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.App.Filtering;

[Collection(nameof(RealDriverTests))]
[CollectionDefinition(nameof(RealDriverTests), DisableParallelization = true)]
public sealed class RealDriverTests : IAsyncLifetime
{
    private const string Player = "198.18.0.1";
    private const string Stranger = "198.18.0.2";
    private const string SomeoneElse = "198.18.0.99";

    private readonly UdpFilterHost _host = new(TimeProvider.System);
    private readonly ListLogger<UdpFilterService> _logger = new();
    private readonly GuardConfig _config = new() { Game = new GameConfig { UdpPorts = [GameTraffic.Port] } };
    private readonly PeriodicSweep _sweep;

    private UdpFilterService? _filter;
    private ReplyWatchService? _replies;
    private volatile bool _isProtecting;

    public RealDriverTests()
    {
        _host.Filter.Rules = FilterRules.From(_config, AddressSet.Empty, AddressSet.Empty);
        _sweep = new PeriodicSweep(_host.Flows);
    }

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        _sweep.Dispose();
        if (_filter is not null)
            await _filter.StopAsync(CancellationToken.None);
        if (_replies is not null)
            await _replies.StopAsync(CancellationToken.None);
    }

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public void Driver_can_be_opened_and_closed_again_and_again()
    {
        for (var i = 0; i < 20; i++)
        {
            using var port = new WinDivertDriver().Open("false", PortFlags.Sniff | PortFlags.ReceiveOnly);
            Assert.False(port.IsReleased);
            port.Dispose();
            Assert.True(port.IsReleased);
        }
    }

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public async Task Player_plays_and_stranger_is_dropped_while_protecting()
    {
        using var game = new GameTraffic();
        await StartFilter(game, isProtecting: true);

        await game.Join(Player);
        await game.Until(() => _host.Flows.UsageOf(Address(Player)) is { HalfOpen: 0 }, "balasan server tidak terbaca");
        game.Send(Player, EnetPackets.Data(), count: 50);
        game.Send(Stranger, EnetPackets.Data(), count: 50);
        await game.Until(() => game.ReceivedFrom(Player) == 51, $"cuma {game.ReceivedFrom(Player)} paket yang sampai");
        await game.Until(() => _host.Filter.ReadCounts().Of(Verdict.NotAPlayer) == 50, "penyusup tidak terlihat filter");

        Assert.Equal(0, game.ReceivedFrom(Stranger));
        Assert.Equal(102, _host.Filter.ReadCounts().Seen);
        Assert.Equal(0, _host.SendFailures);
    }

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public async Task Everything_passes_while_only_watching()
    {
        using var game = new GameTraffic();
        await StartFilter(game, isProtecting: false);

        game.Send(Stranger, EnetPackets.Data(), count: 50);

        await game.Until(() => game.ReceivedFrom(Stranger) == 50, "paket hilang di mode monitor");
        await game.Until(() => _host.Filter.ReadCounts().Of(Verdict.NotAPlayer) == 50, "salinan paket tidak terbaca");
        Assert.Equal(0, _host.Filter.Removed);
    }

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public async Task Player_loses_nothing_while_the_mode_keeps_changing()
    {
        using var game = new GameTraffic();
        await StartFilter(game, isProtecting: false);
        await game.Join(Player);
        await game.Until(() => _host.Flows.UsageOf(Address(Player)) is { HalfOpen: 0 }, "balasan server tidak terbaca");

        for (var i = 0; i < 400; i++)
        {
            if (i % 50 == 0)
                _isProtecting = !_isProtecting;
            game.Send(Player, EnetPackets.Data());
            await Task.Delay(10, Cancelled);
        }

        await game.Until(() => game.ReceivedFrom(Player) >= 401, $"cuma {game.ReceivedFrom(Player)} dari 401 paket yang sampai");
        Assert.Equal(401, game.ReceivedFrom(Player));
    }

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public async Task Traffic_flows_freely_once_the_filter_has_stopped()
    {
        using var game = new GameTraffic();
        await StartFilter(game, isProtecting: true);

        await _filter!.StopAsync(Cancelled);
        game.Send(Stranger, EnetPackets.Data(), count: 50);

        await game.Until(() => game.ReceivedFrom(Stranger) == 50, "paket masih tertahan setelah filter berhenti");
    }

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public async Task Stuck_filter_lets_go_of_the_game_within_seconds()
    {
        using var mayGoOn = new ManualResetEventSlim();
        using var game = new GameTraffic();
        var driver = new StickingDriver(mayGoOn);
        await StartFilter(game, isProtecting: true, driver);

        driver.IsSticking = true;
        game.Send(Player, EnetPackets.Connect());
        await game.Until(() => driver.IsStuck, "filter tidak macet");
        driver.IsSticking = false;

        // selagi macet, paket lain harus tetap sampai
        await Task.Delay(2_000, Cancelled);
        await game.Join(Stranger);
        mayGoOn.Set();

        await game.Until(
            () => _logger.MessagesAt(LogLevel.Error).Any(message => message.Contains("macet")), "tidak dicatat di log");
    }

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public async Task Player_keeps_playing_during_a_flood()
    {
        using var game = new GameTraffic();
        await StartFilter(game, isProtecting: true);
        await game.Join(Player);
        await game.Until(() => _host.Flows.UsageOf(Address(Player)) is { HalfOpen: 0 }, "balasan server tidak terbaca");

        // cukup buat ngisi antrean driver, semuanya tetap di dalam komputer ini
        var sent = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 200; i++)
        {
            game.Send($"198.18.{1 + i % 200}.9", EnetPackets.Data(), count: 1_000);
            game.Send(Player, EnetPackets.Data());
            sent++;
            await Task.Delay(1, Cancelled);
        }

        var seconds = clock.Elapsed.TotalSeconds;
        await game.Until(() => _host.Filter.ReadCounts().Seen > 150_000, "filter tidak kebagian paket", seconds: 20);
        await Task.Delay(1_000, Cancelled);
        var arrived = game.ReceivedFrom(Player) - 1;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{200_000 / seconds:N0} paket/detik, terlihat {_host.Filter.ReadCounts().Seen:N0}, pemain {arrived} dari {sent}");

        Assert.InRange(arrived, sent * 0.95, sent);
        Assert.Equal(arrived + 2, game.Total);
    }

    private async Task StartFilter(GameTraffic game, bool isProtecting, IPacketDriver? driver = null)
    {
        _isProtecting = isProtecting;
        _replies = new ReplyWatchService(
            new WinDivertDriver(), _host, () => _config, TimeProvider.System, new ListLogger<ReplyWatchService>());
        _filter = new UdpFilterService(
            driver ?? new WinDivertDriver(), _host, () => _config, () => _isProtecting,
            kill: () => Assert.Fail("driver tidak bisa ditutup"), TimeProvider.System, _logger);

        await _replies.StartAsync(Cancelled);
        await _filter.StartAsync(Cancelled);
        var wanted = isProtecting ? FilterState.Blocking : FilterState.Watching;
        await game.Until(() => _host.Status.State == wanted, $"filter tidak jalan: {_host.Status}");

        // aturan "bukan pemain" baru dipakai setelah 10 detik mengamati dan ada pemain yang dibalas
        await game.Join(SomeoneElse);
        await game.Until(
            () => _host.Flows.IsReliable(TimeProvider.System.GetTimestamp()), "server tidak diamati", seconds: 15);
    }

    private static ClientAddress Address(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));
        return address;
    }

    private sealed class PeriodicSweep(FlowTable flows) : IDisposable
    {
        private readonly Timer _timer = new(
            _ => flows.Sweep(TimeProvider.System.GetTimestamp()), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));

        public void Dispose() => _timer.Dispose();
    }

    private sealed class StickingDriver(ManualResetEventSlim mayGoOn) : IPacketDriver
    {
        public volatile bool IsSticking;
        public volatile bool IsStuck;

        public IPacketPort Open(string filter, PortFlags flags, short priority = 0) =>
            new StickingPort(this, new WinDivertDriver().Open(filter, flags, priority), mayGoOn);

        private sealed class StickingPort(StickingDriver owner, IPacketPort port, ManualResetEventSlim mayGoOn) : IPacketPort
        {
            public bool IsReleased => port.IsReleased;

            public int Receive(Span<byte> packets, Span<PacketAddress> addresses, out int length) =>
                port.Receive(packets, addresses, out length);

            public bool Send(ReadOnlySpan<byte> packets, ReadOnlySpan<PacketAddress> addresses)
            {
                if (owner.IsSticking)
                {
                    owner.IsStuck = true;
                    mayGoOn.Wait(TimeSpan.FromSeconds(30));
                }

                return port.Send(packets, addresses);
            }

            public void StopReceiving() => port.StopReceiving();

            public void Dispose() => port.Dispose();
        }
    }
}
