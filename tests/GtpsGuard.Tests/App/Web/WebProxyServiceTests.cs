using System.Net;
using System.Net.Sockets;
using GtpsGuard.Configuration;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.App.Web;

public class WebProxyServiceTests
{
    [Fact]
    public async Task Port_in_use_is_explained_with_the_name_of_the_program_and_taken_as_soon_as_it_is_free()
    {
        await using var proxy = new WebProxyFixture();
        using (var other = new TcpListener(IPAddress.Loopback, proxy.HttpPort))
        {
            other.Start();
            await proxy.Service.StartAsync(TestContext.Current.CancellationToken);
            await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.Failed);

            Assert.Contains($"{proxy.HttpPort}", proxy.Host.Status.Problem);
            Assert.Contains("docs/web.md", proxy.Host.Status.Solution);
            Assert.Single(proxy.Logger.MessagesAt(LogLevel.Error));
        }

        await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.Running);
        Assert.Equal(200, (await proxy.GetAsync()).Status);
    }

    [Fact(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public async Task Default_setting_listens_everywhere_and_names_whoever_holds_the_port()
    {
        await using var proxy = new WebProxyFixture();
        proxy.Web = proxy.Web with { ListenAddress = null };
        using (var other = new TcpListener(IPAddress.Any, proxy.HttpPort))
        {
            other.Start();
            await proxy.Service.StartAsync(TestContext.Current.CancellationToken);
            await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.Failed);
        }

        await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.Running);
        Assert.Equal(200, (await proxy.GetAsync(from: "127.9.0.5")).Status);
        using var visitor = new HttpClient();
        await visitor.GetStringAsync($"http://{WebProxyFixture.FindOwnAddress()}:{proxy.HttpPort}/", TestContext.Current.CancellationToken);
        await visitor.GetStringAsync($"http://[::1]:{proxy.HttpPort}/", TestContext.Current.CancellationToken);
        Assert.Equal(
            ["127.9.0.5", WebProxyFixture.FindOwnAddress().ToString(), "::1"],
            proxy.Game.Requests.Select(r => r.ValuesOf("X-Forwarded-For").Single()));
    }

    [Fact]
    public async Task Address_that_this_computer_does_not_have_is_explained()
    {
        await using var proxy = new WebProxyFixture();
        proxy.Web = proxy.Web with { ListenAddress = IPAddress.Parse("203.0.113.10") };

        await proxy.Service.StartAsync(TestContext.Current.CancellationToken);
        await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.Failed);

        Assert.Contains("203.0.113.10 bukan alamat server ini", proxy.Host.Status.Problem);
    }

    // cuma di GitHub, soalnya di komputer biasa Windows bakal nanya izin firewall
    [Theory(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Game_server_that_cannot_change_its_port_may_share_it(bool isGameFirst)
    {
        var port = WebProxyFixture.FindFreePort();
        var own = WebProxyFixture.FindOwnAddress();
        await using var proxy = new WebProxyFixture(new GameWebServer());
        proxy.Web = proxy.Web with { ListenAddress = own, HttpPorts = [port], Upstream = new Uri($"http://127.0.0.1:{port}") };
        if (!isGameFirst)
            await proxy.StartAsync();
        await using var game = new GameWebServer(port: port, address: IPAddress.Any);
        if (isGameFirst)
            await proxy.StartAsync();

        using var visitor = new HttpClient();
        Assert.Contains("server|", await visitor.GetStringAsync($"http://{own}:{port}/", TestContext.Current.CancellationToken));

        var request = Assert.Single(game.Requests);
        Assert.Equal([own.ToString()], request.ValuesOf("X-Forwarded-For"));
        Assert.StartsWith("127.", request.From.ToString());
    }

    [Fact]
    public async Task Changed_port_moves_the_proxy_and_changed_limits_leave_connections_alone()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        await using var visitor = await proxy.VisitAsync();
        await visitor.GetAsync();
        await visitor.ReadAsync();

        proxy.Web = proxy.Web with { Limits = new WebLimitsConfig { RequestsPerSecondPerIp = 5 } };
        await Task.Delay(500, TestContext.Current.CancellationToken);
        await visitor.GetAsync();
        Assert.Equal(200, (await visitor.ReadAsync()).Status);

        var port = WebProxyFixture.FindFreePort();
        proxy.Web = proxy.Web with { HttpPorts = [port] };
        await WebProxyFixture.UntilAsync(() => proxy.Logger.Entries.Count(e => e.Message.Contains($"{port}")) == 1);
        await using var moved = await RawVisitor.ConnectAsync(port);
        await moved.GetAsync();
        Assert.Equal(200, (await moved.ReadAsync()).Status);
        await Assert.ThrowsAsync<SocketException>(() => RawVisitor.ConnectAsync(proxy.HttpPort));
    }

    [Fact]
    public async Task Proxy_that_stops_answering_is_started_again()
    {
        var isDeaf = true;
        await using var proxy = await new WebProxyFixture(isAnswering: (_, _) => Task.FromResult(!isDeaf)).StartAsync();

        await WebProxyFixture.UntilAsync(() => proxy.Logger.MessagesAt(LogLevel.Error).Any(m => m.Contains("tidak menerima koneksi")));
        isDeaf = false;
        await WebProxyFixture.UntilAsync(() => proxy.Logger.MessagesAt(LogLevel.Information).Count(m => m.Contains("Proxy web jalan")) >= 2);
        Assert.Equal(200, (await proxy.GetAsync()).Status);
    }

    [Fact]
    public async Task Turning_the_proxy_off_and_stopping_free_the_port()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        proxy.Web = proxy.Web with { Enabled = false };
        await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.TurnedOff);
        using (var free = new TcpListener(IPAddress.Loopback, proxy.HttpPort))
            free.Start();

        proxy.Web = proxy.Web with { Enabled = true };
        await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.Running);
        await proxy.Service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebState.TurnedOff, proxy.Host.Status.State);
        using var again = new TcpListener(IPAddress.Loopback, proxy.HttpPort);
        again.Start();
    }

    [Fact]
    public async Task Stopping_does_not_wait_long_for_a_visitor_who_is_still_busy()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        proxy.Game.ThinkingTime = TimeSpan.FromMinutes(1);
        await using var visitor = await proxy.VisitAsync();
        await visitor.GetAsync();
        await WebProxyFixture.UntilAsync(() => proxy.Game.Requests.Count == 1);

        await proxy.Service.StopAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);
    }
}
