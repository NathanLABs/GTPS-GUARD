using System.Net.Security;
using System.Security.Authentication;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.App.Web;

public class ForwardingTests
{
    private const string LoginPath = "/growtopia/server_data.php";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Login_goes_through_byte_for_byte_both_ways(bool isSecure)
    {
        using var certificate = TestCertificates.Create("www.growtopia1.com");
        await using var proxy = new WebProxyFixture(new GameWebServer(isSecure ? certificate : null));
        var answer = "server|203.0.113.7\r\nport|17091\nmaint|Ä\u0001 ` ''RTENDMARKERBS1001";
        proxy.Game.Answer = _ => GameWebServer.Reply(answer, headers: "Content-Type: text/html\r\nX-Asli: a\r\nX-Asli: b\r\n");
        await proxy.StartAsync();
        var body = Enumerable.Range(0, 3_000).Select(i => (byte)(i * 7)).ToArray();

        await using var visitor = await proxy.VisitAsync();
        await visitor.WriteAsync(
            $"POST {LoginPath}?platform=0&protocol=%7c225|x HTTP/1.1\r\nHost: www.growtopia1.com\r\n"
            + "User-Agent: UbiServices_SDK_2022.Release.9_PC64_ansi_static\r\nAccept: */*\r\n"
            + $"Content-Type: application/x-www-form-urlencoded\r\nContent-Length: {body.Length}\r\n\r\n");
        await visitor.WriteAsync(body);
        var response = await visitor.ReadAsync();

        var received = Assert.Single(proxy.Game.Requests);
        Assert.Equal($"POST {LoginPath}?platform=0&protocol=%7c225|x HTTP/1.1", received.Line);
        Assert.Equal(body, received.Body);
        Assert.Equal(["www.growtopia1.com"], received.ValuesOf("Host"));
        Assert.Equal(["UbiServices_SDK_2022.Release.9_PC64_ansi_static"], received.ValuesOf("User-Agent"));
        Assert.Equal(["application/x-www-form-urlencoded"], received.ValuesOf("Content-Type"));
        Assert.Equal(200, response.Status);
        Assert.Equal(answer, response.Text);
        Assert.Contains("X-Asli: a\r\nX-Asli: b", response.Head);
        Assert.DoesNotContain("Kestrel", response.Head);
    }

    [Fact]
    public async Task Redirects_cookies_and_errors_are_passed_on_untouched()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        proxy.Game.Answer = _ => GameWebServer.Reply(
            "pindah", "307 Temporary Redirect", "Location: /player/growid/login/validate?token=a%2Fb\r\nSet-Cookie: x=1\r\nSet-Cookie: y=2\r\n");
        var redirect = await proxy.GetAsync("/player/login/dashboard");
        proxy.Game.Answer = _ => GameWebServer.Reply("rusak", "500 Internal Server Error");
        var broken = await proxy.GetAsync();

        Assert.Equal(307, redirect.Status);
        Assert.Contains("Location: /player/growid/login/validate?token=a%2Fb\r\n", redirect.Head);
        Assert.Contains("Set-Cookie: x=1\r\nSet-Cookie: y=2", redirect.Head);
        Assert.Equal((500, "rusak"), (broken.Status, broken.Text));
    }

    [Fact]
    public async Task Answer_without_a_length_and_a_large_file_arrive_complete()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        proxy.Game.Answer = _ => "HTTP/1.1 200 OK\r\nConnection: close\r\n\r\ntanpa panjang"u8.ToArray();
        Assert.Equal("tanpa panjang", (await proxy.GetAsync()).Text);

        var file = new string('x', 5_000_000);
        proxy.Game.Answer = _ => GameWebServer.Reply(file);
        Assert.Equal(file.Length, (await proxy.GetAsync("/cache/items.dat")).Body.Length);
    }

    [Fact]
    public async Task Real_address_replaces_everything_a_visitor_claims()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();

        await proxy.GetAsync(from: "127.9.0.77", headers:
            "X-Forwarded-For: 1.1.1.1\r\nx-forwarded-for: 2.2.2.2\r\nX_Forwarded_For: 3.3.3.3\r\nForwarded: for=4.4.4.4\r\n"
            + "X-Real-IP: 5.5.5.5\r\nCF-Connecting-IP: 6.6.6.6\r\nTrue-Client-IP: 7.7.7.7\r\nX-Forwarded-Proto: https\r\n"
            + "X-Forwarded-Host: jahat.id\r\n");

        var received = Assert.Single(proxy.Game.Requests);
        Assert.Equal(["127.9.0.77"], received.ValuesOf("X-Forwarded-For"));
        Assert.Equal(["http"], received.ValuesOf("X-Forwarded-Proto"));
        Assert.DoesNotMatch(@"\d\.\d\.\d\.\d|jahat|Forwarded_|Real-IP|Connecting", received.Head.Replace("127.9.0.77", ""));
    }

    [Fact]
    public async Task Address_from_a_trusted_proxy_is_believed()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        proxy.Web = proxy.Web with { TrustedProxies = Addresses.Set("127.7.0.0/16") };

        await proxy.GetAsync(from: "127.7.0.1", headers: "X-Forwarded-For: 1.1.1.1, 203.0.113.9\r\nX-Forwarded-Proto: https\r\n");
        await proxy.GetAsync(from: "127.7.0.1", headers: "X-Forwarded-For: ngawur\r\n");
        await proxy.GetAsync(from: "127.8.0.1", headers: "X-Forwarded-For: 203.0.113.9\r\n");

        Assert.Equal(
            ["203.0.113.9", "127.7.0.1", "127.8.0.1"],
            proxy.Game.Requests.Select(r => Assert.Single(r.ValuesOf("X-Forwarded-For"))));
        Assert.Equal(["https", "http", "http"], proxy.Game.Requests.Select(r => r.ValuesOf("X-Forwarded-Proto").Single()));
    }

    [Fact]
    public async Task Game_server_sees_every_visitor_come_from_its_own_local_address()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        for (var i = 1; i <= 20; i++)
        {
            await proxy.GetAsync(from: $"127.9.0.{i}");
            await proxy.GetAsync(from: $"127.9.0.{i}");
        }

        var origins = proxy.Game.Requests.Select(r => r.From.ToString()).ToList();
        Assert.All(origins, origin => Assert.StartsWith("127.", origin));
        Assert.DoesNotContain("127.0.0.1", origins);
        Assert.All(origins.Chunk(2), pair => Assert.Equal(pair[0], pair[1]));
        Assert.InRange(origins.Distinct().Count(), 19, 20);
    }

    [Fact]
    public async Task Slow_sender_does_not_keep_the_game_server_waiting()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        await using var visitor = await proxy.VisitAsync();

        await visitor.WriteAsync($"POST {LoginPath} HTTP/1.1\r\nHost: a\r\nExpect: 100-continue\r\nContent-Length: 10\r\n\r\n");
        Assert.Equal(100, (await visitor.ReadAsync()).Status);
        await visitor.WriteAsync("12345");
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.Equal(0, proxy.Game.Connections);

        await visitor.WriteAsync("67890");
        Assert.Equal(200, (await visitor.ReadAsync()).Status);
        var received = Assert.Single(proxy.Game.Requests);
        Assert.Equal("1234567890"u8.ToArray(), received.Body);
        Assert.Empty(received.ValuesOf("Expect"));
    }

    [Fact]
    public async Task Body_larger_than_what_is_held_back_still_arrives_whole()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        var body = Enumerable.Range(0, 700_000).Select(i => (byte)(i * 31 >> 3)).ToArray();
        await using var visitor = await proxy.VisitAsync();

        await visitor.WriteAsync($"POST /unggah HTTP/1.1\r\nHost: a\r\nContent-Length: {body.Length}\r\n\r\n");
        await visitor.WriteAsync(body);

        Assert.Equal(200, (await visitor.ReadAsync()).Status);
        Assert.Equal(body, Assert.Single(proxy.Game.Requests).Body);
    }

    [Fact]
    public async Task Login_never_travels_over_a_connection_the_game_server_may_have_closed()
    {
        await using var proxy = await new WebProxyFixture(new GameWebServer { KeepsConnections = true }).StartAsync();
        proxy.Game.Answer = _ => GameWebServer.Reply("ok", headers: "Connection: keep-alive\r\n");
        await using var visitor = await proxy.VisitAsync();
        for (var i = 0; i < 3; i++)
        {
            await visitor.WriteAsync($"POST {LoginPath} HTTP/1.1\r\nHost: a\r\nContent-Length: 1\r\n\r\n{i}");
            Assert.Equal(200, (await visitor.ReadAsync()).Status);
        }

        Assert.Equal(3, proxy.Game.Connections);
        Assert.All(proxy.Game.Requests, r => Assert.Equal(["close"], r.ValuesOf("Connection")));

        for (var i = 0; i < 5; i++)
        {
            await visitor.GetAsync("/cache/a.png");
            await visitor.ReadAsync();
        }

        // yang pertama buat nyoba, sisanya numpang di satu koneksi
        Assert.Equal(5, proxy.Game.Connections);
    }

    [Fact]
    public async Task Game_server_that_closes_without_a_word_never_costs_anyone_a_file()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();

        var files = await Task.WhenAll(Enumerable.Range(0, 200).Select(i => proxy.GetAsync($"/cache/{i}.png", from: $"127.9.0.{1 + i % 3}")));

        Assert.All(files, file => Assert.Equal(200, file.Status));
        Assert.Equal(200, proxy.Game.Connections);
    }

    [Theory]
    [InlineData("TRACE / HTTP/1.1\r\nHost: a\r\n\r\n", 405)]
    [InlineData("CONNECT a:443 HTTP/1.1\r\nHost: a:443\r\n\r\n", 405)]
    [InlineData("OPTIONS * HTTP/1.1\r\nHost: a\r\n\r\n", 405)]
    [InlineData("GET / HTTP/1.1\r\n\r\n", 400)]
    [InlineData("GET / HTTP/1.1\r\nHost: a\r\nHost: b\r\n\r\n", 400)]
    [InlineData("POST / HTTP/1.1\r\nHost: a\r\nContent-Length: 5\r\nContent-Length: 6\r\n\r\n", 400)]
    [InlineData("ngawur\r\n\r\n", 400)]
    public async Task Odd_requests_stop_at_the_proxy(string request, int status)
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        await using var visitor = await proxy.VisitAsync();

        await visitor.WriteAsync(request);

        Assert.Equal(status, (await visitor.ReadAsync()).Status);
        Assert.Equal(0, proxy.Game.Connections);
    }

    [Fact]
    public async Task Full_url_in_the_request_line_still_reaches_the_right_page()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        await using var visitor = await proxy.VisitAsync();

        await visitor.WriteAsync("GET http://contoh.id/player/login?a=1 HTTP/1.1\r\nHost: contoh.id\r\n\r\n");
        await visitor.ReadAsync();

        Assert.Equal("GET /player/login?a=1 HTTP/1.1", Assert.Single(proxy.Game.Requests).Line);
    }

    [Fact]
    public async Task Game_server_that_is_down_gives_a_clear_answer_and_works_again_later()
    {
        await using var proxy = new WebProxyFixture();
        var port = proxy.Game.Address.Port;
        await proxy.Game.DisposeAsync();
        await proxy.StartAsync();

        var down = await proxy.GetAsync();
        Assert.Equal(502, down.Status);
        Assert.Contains("tidak bisa dihubungi", down.Text);
        Assert.Equal(1, proxy.Host.Counters.Read().UpstreamFailures);
        Assert.Contains($"port {port}", WebTrouble.DescribeUpstream(proxy.Host.Counters.LastUpstreamError, proxy.Web.Upstream));

        await using var back = new GameWebServer(port: port);
        Assert.Equal(200, (await proxy.GetAsync()).Status);
    }

    [Fact]
    public async Task Wrong_kind_of_upstream_address_is_explained()
    {
        using var certificate = TestCertificates.Create("a");
        await using var secure = new WebProxyFixture(new GameWebServer(certificate));
        secure.Web = secure.Web with { Upstream = new Uri($"http://127.0.0.1:{secure.Game.Address.Port}") };
        await secure.StartAsync();
        await secure.GetAsync();
        Assert.Contains("seharusnya https://", WebTrouble.DescribeUpstream(secure.Host.Counters.LastUpstreamError, secure.Web.Upstream));

        var refused = new HttpRequestException("ditolak", new AuthenticationException("bukan TLS"));
        Assert.Contains("seharusnya http://", WebTrouble.DescribeUpstream(refused, new Uri("https://127.0.0.1")));
    }

    [Theory]
    [InlineData("https://127.0.0.1:8444", SslPolicyErrors.RemoteCertificateChainErrors, true)]
    [InlineData("https://localhost:8444", SslPolicyErrors.RemoteCertificateNameMismatch, true)]
    [InlineData("https://203.0.113.5", SslPolicyErrors.RemoteCertificateChainErrors, false)]
    [InlineData("https://contoh.id", SslPolicyErrors.RemoteCertificateNameMismatch, false)]
    [InlineData("https://contoh.id", SslPolicyErrors.None, true)]
    public void Self_signed_certificate_is_only_accepted_on_this_computer(string upstream, SslPolicyErrors errors, bool isAccepted)
    {
        Assert.Equal(isAccepted, Upstream.IsAccepted(new Uri(upstream), errors));
    }

    [Fact]
    public async Task Refused_logins_are_counted_as_a_warning_sign()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        proxy.Game.Answer = _ => GameWebServer.Reply("", "429 Too Many Requests");

        await proxy.GetAsync("/player/login/dashboard");
        await proxy.GetAsync("/halaman/lain");

        Assert.Equal(1, proxy.Host.Counters.Read().LoginRefusals);
    }
}
