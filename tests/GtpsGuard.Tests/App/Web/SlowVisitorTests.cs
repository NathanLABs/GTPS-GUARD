using System.Diagnostics;
using GtpsGuard.Configuration;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.App.Web;

public class SlowVisitorTests
{
    [Fact]
    public async Task Headers_that_never_end_cost_the_visitor_the_connection()
    {
        await using var proxy = await StartAsync(new WebTimeoutsConfig { HeadersSeconds = 2 });
        await using var visitor = await proxy.VisitAsync();
        var startedAt = Stopwatch.GetTimestamp();
        await visitor.WriteAsync("GET / HTTP/1.1\r\nHost: a\r\n");
        var dripping = DripAsync(visitor, "X-a: b\r\n", TimeSpan.FromMilliseconds(300));

        Assert.Equal(408, (await visitor.ReadAsync()).Status);
        Assert.InRange(Stopwatch.GetElapsedTime(startedAt).TotalSeconds, 1.5, 6);
        Assert.True(await visitor.IsClosedWithinAsync(5));
        Assert.Equal(0, proxy.Game.Connections);
        await dripping;
    }

    [Fact]
    public async Task Silent_and_idle_connections_are_closed()
    {
        await using var proxy = await StartAsync(new WebTimeoutsConfig { IdleSeconds = 2 });
        await using var silent = await proxy.VisitAsync();
        await using var idle = await proxy.VisitAsync();
        await idle.GetAsync();
        await idle.ReadAsync();

        Assert.All(await Task.WhenAll(silent.IsClosedWithinAsync(6), idle.IsClosedWithinAsync(6)), Assert.True);
        await WebProxyFixture.UntilAsync(() => proxy.Host.Visitors.OpenConnections == 0);
    }

    [Fact]
    public async Task Body_that_trickles_in_is_cut_off_without_bothering_the_game_server()
    {
        await using var proxy = await StartAsync(new WebTimeoutsConfig { SlowestBytesPerSecond = 1_000 });
        await using var visitor = await proxy.VisitAsync();
        await visitor.WriteAsync("POST /growtopia/server_data.php HTTP/1.1\r\nHost: a\r\nContent-Length: 5000\r\n\r\n");
        var dripping = DripAsync(visitor, "x", TimeSpan.FromMilliseconds(200));

        Assert.Equal(408, (await visitor.ReadAsync()).Status);
        Assert.Equal(0, proxy.Game.Connections);
        await dripping;
    }

    [Fact]
    public async Task Body_that_is_too_large_is_refused_before_it_is_sent()
    {
        await using var proxy = new WebProxyFixture();
        proxy.Web = proxy.Web with { Limits = new WebLimitsConfig { BodyKilobytes = 16 } };
        await proxy.StartAsync();
        await using var announced = await proxy.VisitAsync();
        await announced.WriteAsync("POST / HTTP/1.1\r\nHost: a\r\nContent-Length: 16385\r\n\r\n");
        Assert.Equal(413, (await announced.ReadAsync()).Status);

        await using var hidden = await proxy.VisitAsync();
        await hidden.WriteAsync("POST / HTTP/1.1\r\nHost: a\r\nTransfer-Encoding: chunked\r\n\r\n");
        await hidden.WriteAsync($"4001\r\n{new string('x', 0x4001)}\r\n0\r\n\r\n");
        Assert.Equal(413, (await hidden.ReadAsync()).Status);
        Assert.Equal(0, proxy.Game.Connections);
    }

    [Fact]
    public async Task Game_server_that_hangs_does_not_hold_visitors_forever()
    {
        await using var proxy = await StartAsync(new WebTimeoutsConfig { UpstreamSeconds = 1 });
        proxy.Game.ThinkingTime = TimeSpan.FromMinutes(1);

        Assert.Equal(504, (await proxy.GetAsync()).Status);
    }

    private static async Task DripAsync(RawVisitor visitor, string text, TimeSpan pause)
    {
        try
        {
            while (true)
            {
                await Task.Delay(pause, TestContext.Current.CancellationToken);
                await visitor.WriteAsync(text);
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // sudah ditutup proxy-nya
        }
    }

    private static async Task<WebProxyFixture> StartAsync(WebTimeoutsConfig timeouts)
    {
        var proxy = new WebProxyFixture();
        proxy.Web = proxy.Web with { Timeouts = timeouts };
        return await proxy.StartAsync();
    }
}
