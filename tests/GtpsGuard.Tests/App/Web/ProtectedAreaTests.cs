using System.Text;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.App.Web;

public class ProtectedAreaTests
{
    private const string Https = "X-Forwarded-Proto: https\r\nX-Forwarded-For: 203.0.113.1\r\n";

    private static readonly string Hash = PasswordHash.Create("kucing terbang", 100_000);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Page_opens_with_the_right_password_only_in_every_mode(bool isProtecting)
    {
        await using var proxy = await StartAsync();
        proxy.IsProtecting = isProtecting;

        var asked = await proxy.GetAsync("/admin/", headers: Https);
        Assert.Equal(401, asked.Status);
        Assert.Contains("WWW-Authenticate: Basic", asked.Head);
        Assert.Equal(401, (await proxy.GetAsync("/admin/", headers: Https + Login("budi", "salah"))).Status);
        Assert.Equal(401, (await proxy.GetAsync("/admin/", headers: Https + Login("siti", "kucing terbang"))).Status);
        Assert.Empty(proxy.Game.Requests);

        Assert.Equal(200, (await proxy.GetAsync("/admin/", headers: Https + Login("budi", "kucing terbang"))).Status);
        Assert.Empty(Assert.Single(proxy.Game.Requests).ValuesOf("Authorization"));
        Assert.Equal(200, (await proxy.GetAsync("/", headers: Https)).Status);
        Assert.All(proxy.PasswordLogger.MessagesAt(LogLevel.Warning), m => Assert.Equal("Password salah untuk /admin/ dari 203.0.113.1", m));
    }

    [Theory]
    [InlineData("//admin/")]
    [InlineData("/%61dmin/panel")]
    [InlineData("/admin%2fpanel")]
    [InlineData("/x/%2e%2e/admin/")]
    [InlineData("/admin./")]
    [InlineData("/admin::$INDEX_ALLOCATION/panel")]
    public async Task Writing_the_path_differently_does_not_open_the_door(string path)
    {
        await using var proxy = await StartAsync();

        Assert.Equal(401, (await proxy.GetAsync(path, headers: Https)).Status);
        Assert.Empty(proxy.Game.Requests);
    }

    [Fact]
    public async Task Password_is_never_asked_over_plain_http()
    {
        await using var proxy = await StartAsync();

        var answer = await proxy.GetAsync("/admin/", headers: "X-Forwarded-For: 203.0.113.1\r\n" + Login("budi", "kucing terbang"));

        Assert.Equal(403, answer.Status);
        Assert.DoesNotContain("WWW-Authenticate", answer.Head);
    }

    [Fact]
    public async Task Guessing_stops_after_five_wrong_passwords_for_that_address_only()
    {
        await using var proxy = await StartAsync();
        var statuses = new List<int>();
        for (var i = 0; i < 7; i++)
            statuses.Add((await proxy.GetAsync("/admin/", headers: Https + Login("budi", $"tebakan {i}"))).Status);

        Assert.Equal([401, 401, 401, 401, 401, 429, 429], statuses);
        Assert.Equal(429, (await proxy.GetAsync("/admin/", headers: Https + Login("budi", "kucing terbang"))).Status);
        var other = Https.Replace("203.0.113.1", "203.0.113.2");
        Assert.Equal(200, (await proxy.GetAsync("/admin/", headers: other + Login("budi", "kucing terbang"))).Status);
    }

    [Fact]
    public async Task Right_password_is_remembered_so_every_picture_does_not_cost_a_new_calculation()
    {
        await using var proxy = await StartAsync();

        for (var i = 0; i < 30; i++)
            Assert.Equal(200, (await proxy.GetAsync($"/admin/{i}.png", headers: Https + Login("budi", "kucing terbang"))).Status);
        Assert.Equal(401, (await proxy.GetAsync("/admin/", headers: Https + Login("budi", "kucing"))).Status);
    }

    [Fact]
    public async Task Changed_password_ends_what_was_remembered()
    {
        await using var proxy = await StartAsync();
        var login = Https + Login("budi", "kucing terbang");
        Assert.Equal(200, (await proxy.GetAsync("/admin/", headers: login)).Status);

        proxy.Web = proxy.Web with { ProtectedAreas = [Area(PasswordHash.Create("yang baru", 100_000))] };

        Assert.Equal(401, (await proxy.GetAsync("/admin/", headers: login)).Status);
        Assert.Equal(200, (await proxy.GetAsync("/admin/", headers: Https + Login("budi", "yang baru"))).Status);
    }

    [Theory]
    [InlineData("Basic")]
    [InlineData("Basic !!!")]
    [InlineData("Basic YWJj")]
    [InlineData("Bearer abc")]
    public async Task Damaged_login_header_is_treated_as_no_login(string header)
    {
        await using var proxy = await StartAsync();

        Assert.Equal(401, (await proxy.GetAsync("/admin/", headers: $"{Https}Authorization: {header}\r\n")).Status);
    }

    private static async Task<WebProxyFixture> StartAsync()
    {
        var proxy = new WebProxyFixture();
        proxy.Web = proxy.Web with { TrustedProxies = Addresses.Set("127.9.0.0/16"), ProtectedAreas = [Area(Hash)] };
        return await proxy.StartAsync();
    }

    private static ProtectedArea Area(string hash) => new(new PathList(["/admin/"]), new Dictionary<string, string> { ["budi"] = hash });

    private static string Login(string name, string password) =>
        $"Authorization: Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{name}:{password}"))}\r\n";
}
