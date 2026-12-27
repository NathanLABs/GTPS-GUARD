using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.App.Web;

public class LimitTests
{
    private const string LoginPath = "/growtopia/server_data.php";

    [Fact]
    public async Task Too_many_requests_get_an_answer_that_says_when_to_come_back()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { RequestsPerSecondPerIp = 1 });
        proxy.IsProtecting = true;

        var answers = await GetManyAsync(proxy, "/", 15);

        Assert.InRange(answers.Count(a => a.Status == 200), 10, 11);
        var refused = answers.Last();
        Assert.Equal(429, refused.Status);
        Assert.Contains("Retry-After: 5", refused.Head);
        Assert.InRange(proxy.Game.Requests.Count, 10, 11);
        Assert.Equal(15 - proxy.Game.Requests.Count, proxy.Host.Counters.Read().Of(WebVerdict.RequestsTooFast));
    }

    [Fact]
    public async Task Nothing_is_refused_in_monitor_mode_but_it_is_counted()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { RequestsPerSecondPerIp = 1 });

        var answers = await GetManyAsync(proxy, "/", 30);

        Assert.All(answers, a => Assert.Equal(200, a.Status));
        Assert.InRange(proxy.Host.Counters.Read().Of(WebVerdict.RequestsTooFast), 18, 20);
    }

    [Fact]
    public async Task Someone_hammering_the_site_can_still_log_in_and_others_are_not_affected()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { RequestsPerSecondPerIp = 1 });
        proxy.IsProtecting = true;
        await GetManyAsync(proxy, "/", 20);

        Assert.Equal(200, (await proxy.GetAsync(LoginPath)).Status);
        Assert.Equal(200, (await proxy.GetAsync("/cache/a.png")).Status);
        Assert.Equal(429, (await proxy.GetAsync("/")).Status);
        Assert.Equal(200, (await proxy.GetAsync("/", from: "127.9.0.2")).Status);
    }

    [Fact]
    public async Task Whitelisted_address_has_no_limits()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { RequestsPerSecondPerIp = 1 });
        proxy.Lists = new AccessConfig { Whitelist = [Addresses.Range("127.9.0.1")] };
        proxy.IsProtecting = true;

        Assert.All(await GetManyAsync(proxy, "/", 30), a => Assert.Equal(200, a.Status));
        Assert.Equal(0, proxy.Host.Counters.Read().Refused);
    }

    [Fact]
    public async Task Visitors_behind_a_trusted_proxy_each_have_their_own_limit()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { RequestsPerSecondPerIp = 1, ConnectionsPerIp = 10 });
        proxy.Web = proxy.Web with { TrustedProxies = Addresses.Set("127.7.0.1") };
        proxy.IsProtecting = true;
        await using var shared = await proxy.VisitAsync(from: "127.7.0.1");
        var noisy = 0;
        for (var i = 0; i < 15; i++)
        {
            await shared.GetAsync("/", "X-Forwarded-For: 203.0.113.1\r\n");
            noisy += (await shared.ReadAsync()).Status == 200 ? 1 : 0;
        }

        await shared.GetAsync("/", "X-Forwarded-For: 203.0.113.2\r\n");
        Assert.Equal(200, (await shared.ReadAsync()).Status);
        Assert.InRange(noisy, 10, 11);

        var many = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => proxy.VisitAsync(from: "127.7.0.1")));
        Assert.All(await Task.WhenAll(many.Select(v => v.IsClosedWithinAsync(0.3))), Assert.False);
        foreach (var visitor in many)
            await visitor.DisposeAsync();
    }

    [Fact]
    public async Task One_address_cannot_hold_more_connections_than_allowed()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { ConnectionsPerIp = 10 });
        proxy.IsProtecting = true;

        var visitors = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => proxy.VisitAsync()));
        var closed = await Task.WhenAll(visitors.Select(v => v.IsClosedWithinAsync(1)));

        Assert.Equal(6, closed.Count(isClosed => isClosed));
        Assert.Equal(6, proxy.Host.Counters.Read().Of(WebVerdict.TooManyConnections));
        Assert.Equal(10, proxy.Host.Visitors.OpenConnections);
        Assert.Equal(200, (await proxy.GetAsync(from: "127.9.0.2")).Status);

        foreach (var visitor in visitors)
            await visitor.DisposeAsync();
        await WebProxyFixture.UntilAsync(() => proxy.Host.Visitors.OpenConnections == 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Banned_address_gets_no_connection_at_all(bool isWebOnly)
    {
        await using var proxy = await StartAsync(new WebLimitsConfig());
        proxy.Bans.Add(Addresses.Range("127.9.0.1"), "coba", isWebOnly: isWebOnly);
        proxy.Access.Refresh();
        Assert.Equal(200, (await proxy.GetAsync()).Status);

        proxy.IsProtecting = true;
        await using var visitor = await proxy.VisitAsync();
        Assert.True(await visitor.IsClosedWithinAsync(5));
        Assert.Equal(200, (await proxy.GetAsync(from: "127.9.0.2")).Status);
    }

    [Fact]
    public async Task Ban_also_ends_a_connection_that_was_already_open()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig());
        proxy.IsProtecting = true;
        await using var visitor = await proxy.VisitAsync();
        await visitor.GetAsync();
        Assert.Equal(200, (await visitor.ReadAsync()).Status);

        proxy.Bans.Add(Addresses.Range("127.9.0.1"), "coba");
        proxy.Access.Refresh();
        await visitor.GetAsync();

        Assert.Equal(403, (await visitor.ReadAsync()).Status);
        Assert.True(await visitor.IsClosedWithinAsync(5));
    }

    [Fact]
    public async Task Address_that_ignores_every_refusal_is_banned_from_the_web()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { RequestsPerSecondPerIp = 1, RefusedPerMinuteToBan = 30 });
        proxy.IsProtecting = true;
        await using var visitor = await proxy.VisitAsync();
        for (var i = 0; i < 60 && proxy.Bans.Active.Count == 0; i++)
        {
            await visitor.GetAsync();
            await visitor.ReadAsync();
        }

        var ban = Assert.Single(proxy.Bans.Active);
        Assert.Equal(("127.9.0.1", true), (ban.Target.ToString(), ban.IsWebOnly));
        Assert.Contains("10 menit", Assert.Single(proxy.OffenderLogger.MessagesAt(LogLevel.Warning)));
        await visitor.GetAsync();
        Assert.Equal(403, (await visitor.ReadAsync()).Status);
    }

    [Theory]
    [InlineData("TRACE / HTTP/1.1\r\nHost: a\r\n\r\n")]
    [InlineData("GET / HTTP/1.1\r\nHost: a\r\nUser-Agent: sqlmap/1.7\r\n\r\n")]
    [InlineData("GET / HTTP/1.1\r\nHost: a\r\nRange: bytes=0-1,2-3\r\n\r\n")]
    public async Task Requests_that_are_never_allowed_do_not_escape_the_ban(string request)
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { RequestsPerSecondPerIp = 1, RefusedPerMinuteToBan = 30 });
        proxy.Web = proxy.Web with { BlockedUserAgents = new UserAgentList(["sqlmap"]) };
        proxy.IsProtecting = true;
        await using var visitor = await proxy.VisitAsync();
        for (var i = 0; i < 80 && proxy.Bans.Active.Count == 0; i++)
        {
            await visitor.WriteAsync(request);
            Assert.InRange((await visitor.ReadAsync()).Status, 400, 499);
        }

        Assert.Equal("127.9.0.1", Assert.Single(proxy.Bans.Active).Target.ToString());
        Assert.Empty(proxy.Game.Requests);
    }

    [Theory]
    [InlineData(false, 60)]
    [InlineData(true, 10)]
    public async Task Address_with_players_behind_it_never_gets_more_than_the_shortest_ban(bool isRegular, int minutes)
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { RequestsPerSecondPerIp = 1, RefusedPerMinuteToBan = 30 });
        var address = Addresses.One("127.9.0.1");
        if (isRegular)
            proxy.Regulars[address] = true;
        proxy.Bans.Add(new AddressRange(address, address), "yang lalu", TimeSpan.FromMilliseconds(1), isWebOnly: true);
        await Task.Delay(20, TestContext.Current.CancellationToken);
        proxy.Access.Refresh();
        proxy.IsProtecting = true;

        await using var visitor = await proxy.VisitAsync();
        for (var i = 0; i < 60 && proxy.Bans.Active.Count == 0; i++)
        {
            await visitor.GetAsync();
            await visitor.ReadAsync();
        }

        Assert.InRange(Assert.Single(proxy.Bans.Active).Left.TotalMinutes, minutes - 1, minutes);
    }

    [Fact]
    public async Task Game_server_never_gets_more_than_it_can_handle_and_nobody_is_turned_away()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { UpstreamRequests = 4 });
        proxy.Game.ThinkingTime = TimeSpan.FromMilliseconds(100);
        proxy.IsProtecting = true;

        var answers = await Task.WhenAll(Enumerable.Range(1, 12).Select(i => proxy.GetAsync(from: $"127.9.0.{i}")));

        Assert.All(answers, a => Assert.Equal(200, a.Status));
        Assert.Equal(3, proxy.Game.MostBusy);
    }

    [Fact]
    public async Task Regular_player_gets_a_place_while_strangers_keep_the_game_server_busy()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { UpstreamRequests = 4 });
        proxy.Game.ThinkingTime = TimeSpan.FromSeconds(1);
        proxy.Regulars[Addresses.One("127.9.0.200")] = true;
        proxy.IsProtecting = true;
        var strangers = Enumerable.Range(1, 12).Select(i => proxy.GetAsync(from: $"127.9.0.{i}")).ToList();
        await WebProxyFixture.UntilAsync(() => proxy.Game.Requests.Count == 3);

        var regular = proxy.GetAsync(LoginPath, from: "127.9.0.200");
        await WebProxyFixture.UntilAsync(() => proxy.Game.Requests.Any(r => r.Line.Contains(LoginPath)));

        Assert.Equal(200, (await regular).Status);
        Assert.InRange(strangers.Count(s => s.IsCompleted), 0, 3);
        await Task.WhenAll(strangers);
    }

    [Fact]
    public async Task One_address_cannot_occupy_the_game_server_alone()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { UpstreamRequests = 40 });
        proxy.Game.ThinkingTime = TimeSpan.FromSeconds(1);
        proxy.IsProtecting = true;

        var greedy = Enumerable.Range(0, 20).Select(_ => proxy.GetAsync()).ToList();
        await WebProxyFixture.UntilAsync(() => proxy.Game.MostBusy == 10);
        var other = proxy.GetAsync("/lain", from: "127.9.0.2");
        await WebProxyFixture.UntilAsync(() => proxy.Game.Requests.Any(r => r.Line.Contains("/lain")));

        Assert.InRange(greedy.Count(g => g.IsCompleted), 0, 10);
        Assert.Equal(200, (await other).Status);
        Assert.All(await Task.WhenAll(greedy), a => Assert.Equal(200, a.Status));
        Assert.Equal(11, proxy.Game.MostBusy);
    }

    [Fact]
    public async Task Connections_are_not_kept_open_once_places_run_out()
    {
        await using var proxy = await StartAsync(new WebLimitsConfig { Connections = 100, ConnectionsPerIp = 100 });
        await using var early = await proxy.VisitAsync();
        await early.GetAsync();
        Assert.DoesNotContain("Connection: close", (await early.ReadAsync()).Head);

        var crowd = await Task.WhenAll(Enumerable.Range(1, 80).Select(i => proxy.VisitAsync(from: $"127.9.1.{i}")));
        await WebProxyFixture.UntilAsync(() => proxy.Host.Visitors.OpenConnections == 81);
        await early.GetAsync();

        Assert.Contains("Connection: close", (await early.ReadAsync()).Head);
        foreach (var visitor in crowd)
            await visitor.DisposeAsync();
    }

    private static async Task<WebProxyFixture> StartAsync(WebLimitsConfig limits)
    {
        var proxy = new WebProxyFixture();
        proxy.Web = proxy.Web with { Limits = limits };
        return await proxy.StartAsync();
    }

    private static async Task<List<RawResponse>> GetManyAsync(WebProxyFixture proxy, string path, int times)
    {
        await using var visitor = await proxy.VisitAsync();
        var answers = new List<RawResponse>();
        for (var i = 0; i < times; i++)
        {
            await visitor.GetAsync(path);
            answers.Add(await visitor.ReadAsync());
        }

        return answers;
    }
}
