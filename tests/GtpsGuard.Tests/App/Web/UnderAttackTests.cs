using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GtpsGuard.Configuration;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.App.Web;

public class UnderAttackTests
{
    private const string Browser = "User-Agent: Mozilla/5.0\r\nAccept: text/html,*/*\r\n";

    [Fact]
    public async Task Visitor_solves_the_puzzle_once_and_then_browses_freely()
    {
        await using var proxy = await StartAsync();

        var puzzle = await proxy.GetAsync("/toko", headers: Browser);
        Assert.Equal(503, puzzle.Status);
        Assert.Contains("lagi diserang", puzzle.Text);
        Assert.Contains("Cache-Control: no-store", puzzle.Head);
        Assert.Empty(proxy.Game.Requests);

        var solved = await proxy.GetAsync("/toko", headers: $"{Browser}Cookie: a=1; gtpsguard_soal=x; gtpsguard_jawaban={Solve(CookieOf(puzzle, "soal"))}; b=2\r\n");
        Assert.Equal(200, solved.Status);
        var pass = CookieOf(solved, "lolos");
        Assert.Contains("httponly", solved.Head, StringComparison.OrdinalIgnoreCase);

        var next = await proxy.GetAsync("/lain", headers: $"{Browser}Cookie: gtpsguard_lolos={pass}\r\n");
        Assert.Equal(200, next.Status);
        Assert.DoesNotContain("gtpsguard", next.Head);
        Assert.Equal(["a=1; b=2"], proxy.Game.Requests.First().ValuesOf("Cookie"));
        Assert.Empty(proxy.Game.Requests.Last().ValuesOf("Cookie"));
        Assert.Equal(1, proxy.Host.Counters.Read().Solved);
        Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d puzzle berhasil ip=127\.9\.0\.1 path=/toko$", Assert.Single(proxy.PuzzleLines));
    }

    [Fact]
    public async Task Pass_does_not_work_for_someone_else()
    {
        await using var proxy = await StartAsync();
        var puzzle = await proxy.GetAsync(headers: Browser);
        var solved = await proxy.GetAsync(headers: $"{Browser}Cookie: gtpsguard_jawaban={Solve(CookieOf(puzzle, "soal"))}\r\n");
        var cookie = $"Cookie: gtpsguard_lolos={CookieOf(solved, "lolos")}\r\n";

        Assert.Equal(200, (await proxy.GetAsync(headers: Browser + cookie)).Status);
        Assert.Equal(503, (await proxy.GetAsync(from: "127.9.0.2", headers: Browser + cookie)).Status);
        Assert.Equal(503, (await proxy.GetAsync(headers: "User-Agent: lain\r\nAccept: text/html\r\n" + cookie)).Status);
    }

    [Fact]
    public async Task Growtopia_client_is_never_asked()
    {
        await using var proxy = await StartAsync();

        Assert.Equal(200, (await proxy.GetAsync("/growtopia/server_data.php")).Status);
        Assert.Equal(200, (await proxy.GetAsync("/player/login/dashboard?x=1", headers: Browser)).Status);
        Assert.Equal(200, (await proxy.GetAsync("/cache/tiles.rttex")).Status);
        await using var client = await proxy.VisitAsync();
        await client.WriteAsync("POST /growtopia/server_data.php HTTP/1.1\r\nHost: a\r\nUser-Agent: UbiServices_SDK\r\nContent-Length: 1\r\n\r\nx");
        Assert.Equal(200, (await client.ReadAsync()).Status);
    }

    [Theory]
    [InlineData("/player/../toko")]
    [InlineData("/player/..%2ftoko")]
    [InlineData("/player/%2e%2e/toko")]
    [InlineData("/player/..%5ctoko")]
    public async Task Page_that_pretends_to_be_a_login_address_still_gets_the_puzzle(string path)
    {
        await using var proxy = await StartAsync();

        Assert.Equal(503, (await proxy.GetAsync(path, headers: Browser)).Status);
    }

    [Fact]
    public async Task What_is_not_a_page_gets_a_short_refusal_instead_of_a_puzzle()
    {
        await using var proxy = await StartAsync();
        await using var poster = await proxy.VisitAsync();
        await poster.WriteAsync($"POST /beli HTTP/1.1\r\nHost: a\r\n{Browser}Content-Length: 1\r\n\r\nx");
        var post = await poster.ReadAsync();
        var image = await proxy.GetAsync("/favicon.ico", headers: "Accept: image/*\r\n");

        Assert.Equal((403, 403), (post.Status, image.Status));
        Assert.DoesNotContain("html", post.Head);
        Assert.Empty(proxy.Game.Requests);
    }

    [Fact]
    public async Task Listed_program_and_whitelisted_address_skip_the_puzzle_but_the_program_keeps_its_limits()
    {
        await using var proxy = await StartAsync();
        proxy.Web = proxy.Web with
        {
            AllowedUserAgents = new UserAgentList(["bot-saya"]),
            Limits = new WebLimitsConfig { RequestsPerSecondPerIp = 1 }
        };
        proxy.Lists = new AccessConfig { Whitelist = [Addresses.Range("127.9.0.9")] };

        Assert.Equal(200, (await proxy.GetAsync(from: "127.9.0.9", headers: Browser)).Status);
        await using var bot = await proxy.VisitAsync();
        var statuses = new List<int>();
        for (var i = 0; i < 15; i++)
        {
            await bot.GetAsync("/", "User-Agent: bot-saya/1.0\r\n");
            statuses.Add((await bot.ReadAsync()).Status);
        }

        Assert.InRange(statuses.Count(s => s == 200), 10, 11);
        Assert.Equal(429, statuses.Last());
    }

    [Theory]
    [InlineData(false, AttackSetting.On)]
    [InlineData(true, AttackSetting.Off)]
    [InlineData(true, AttackSetting.Auto)]
    public async Task Nobody_is_asked_while_monitoring_or_while_there_is_no_attack(bool isProtecting, AttackSetting setting)
    {
        await using var proxy = await StartAsync();
        proxy.Attack.Choose(setting);
        proxy.IsProtecting = isProtecting;

        Assert.Equal(200, (await proxy.GetAsync(headers: Browser)).Status);
        Assert.Equal(isProtecting ? 0 : 1, proxy.Host.Counters.Read().Of(WebVerdict.NeedsPuzzle));
    }

    [Fact]
    public async Task Wrong_answer_is_logged_and_gets_a_new_puzzle()
    {
        await using var proxy = await StartAsync();
        var puzzle = CookieOf(await proxy.GetAsync(headers: Browser), "soal");

        var wrong = await proxy.GetAsync("/a%0A2026-01-01%20b", headers: $"{Browser}Cookie: gtpsguard_jawaban={Solve(puzzle, isRight: false)}\r\n");
        var foreign = await proxy.GetAsync(from: "127.9.0.2", headers: $"{Browser}Cookie: gtpsguard_jawaban={Solve(puzzle)}\r\n");

        Assert.Equal((503, 503), (wrong.Status, foreign.Status));
        Assert.NotEqual(puzzle, CookieOf(wrong, "soal"));
        Assert.Collection(
            proxy.PuzzleLines.Select(line => line[20..]),
            line => Assert.Equal("puzzle gagal ip=127.9.0.1 alasan=salah path=/a?2026-01-01?b", line),
            line => Assert.Equal("puzzle gagal ip=127.9.0.2 alasan=bukan-miliknya path=/", line));
    }

    [Fact]
    public async Task Address_that_only_keeps_asking_ends_up_banned()
    {
        await using var proxy = await StartAsync();
        proxy.Web = proxy.Web with { Limits = new WebLimitsConfig { RefusedPerMinuteToBan = 30 } };
        await using var bot = await proxy.VisitAsync();
        for (var i = 0; i < 60 && proxy.Bans.Active.Count == 0; i++)
        {
            await bot.GetAsync("/", Browser);
            await bot.ReadAsync();
        }

        Assert.Equal("tidak mengerjakan puzzle", Assert.Single(proxy.Bans.Active).Reason);
        Assert.InRange(proxy.PuzzleLines.Count(line => line.Contains("gagal ip=127.9.0.1 alasan=tidak-dijawab")), 30, 45);
    }

    [Fact]
    public async Task Logging_can_be_switched_off_for_each_outcome()
    {
        await using var proxy = await StartAsync();
        proxy.Web = proxy.Web with { UnderAttack = proxy.Web.UnderAttack with { LogSolved = false } };
        var puzzle = CookieOf(await proxy.GetAsync(headers: Browser), "soal");
        await proxy.GetAsync(headers: $"{Browser}Cookie: gtpsguard_jawaban={Solve(puzzle)}\r\n");
        await proxy.GetAsync(headers: $"{Browser}Cookie: gtpsguard_jawaban=ngawur\r\n");
        Assert.Contains("alasan=ngawur", Assert.Single(proxy.PuzzleLines));

        proxy.Web = proxy.Web with { UnderAttack = proxy.Web.UnderAttack with { LogFailed = false } };
        await proxy.GetAsync(headers: $"{Browser}Cookie: gtpsguard_jawaban=ngawur\r\n");
        Assert.Single(proxy.PuzzleLines);
    }

    [Theory]
    [InlineData("br")]
    [InlineData("gzip")]
    [InlineData("")]
    public async Task Page_is_small_and_needs_nothing_from_elsewhere(string encoding)
    {
        await using var proxy = await StartAsync();

        var page = await proxy.GetAsync(headers: $"{Browser}Accept-Encoding: {encoding}\r\n");

        using Stream body = encoding switch
        {
            "br" => new BrotliStream(new MemoryStream(page.Body), CompressionMode.Decompress),
            "gzip" => new GZipStream(new MemoryStream(page.Body), CompressionMode.Decompress),
            _ => new MemoryStream(page.Body)
        };
        var html = await new StreamReader(body).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("<title>", html);
        Assert.DoesNotMatch(new Regex(@"https?://|\bsrc=|<link|@import|url\("), html.Replace("URL.createObjectURL(", ""));
        Assert.InRange(page.Body.Length, 1, encoding.Length > 0 ? 3_800 : 10_000);
    }

    [Fact]
    public async Task Bad_programs_and_greedy_ranges_are_refused_even_without_an_attack()
    {
        await using var proxy = await StartAsync();
        proxy.Attack.Choose(AttackSetting.Off);
        proxy.Web = proxy.Web with { BlockedUserAgents = new UserAgentList(["sqlmap"]) };

        Assert.Equal(403, (await proxy.GetAsync("/growtopia/server_data.php", headers: "User-Agent: sqlmap/1.7\r\n")).Status);
        Assert.Equal(416, (await proxy.GetAsync("/cache/a", headers: "Range: bytes=0-1,2-3,4-5\r\n")).Status);
        Assert.Equal(200, (await proxy.GetAsync("/cache/a", headers: "Range: bytes=0-1\r\n")).Status);
        Assert.Equal(["bytes=0-1"], Assert.Single(proxy.Game.Requests).ValuesOf("Range"));

        proxy.IsProtecting = false;
        Assert.Equal(200, (await proxy.GetAsync(headers: "User-Agent: sqlmap/1.7\r\nRange: bytes=0-1,2-3\r\n")).Status);
        Assert.Equal(2, proxy.Host.Counters.Read().Of(WebVerdict.BadUserAgent));
    }

    private static async Task<WebProxyFixture> StartAsync()
    {
        var proxy = new WebProxyFixture();
        proxy.Web = proxy.Web with { UnderAttack = new UnderAttackConfig { Difficulty = 10 } };
        proxy.Attack.Choose(AttackSetting.On);
        proxy.IsProtecting = true;
        return await proxy.StartAsync();
    }

    private static string CookieOf(RawResponse response, string name) =>
        Regex.Match(response.Head, $@"Set-Cookie: gtpsguard_{name}=([^;\s]+)").Groups[1].Value;

    private static string Solve(string puzzle, bool isRight = true)
    {
        var parts = puzzle.Split('.');
        for (var i = 0; ; i++)
        {
            var hash = SHA256.HashData(Encoding.ASCII.GetBytes($"{parts[3]}.{i}"));
            if ((hash[0] == 0 && hash[1] < 1 << (16 - int.Parse(parts[1]))) == isRight)
                return $"{puzzle}.{i}";
        }
    }
}
