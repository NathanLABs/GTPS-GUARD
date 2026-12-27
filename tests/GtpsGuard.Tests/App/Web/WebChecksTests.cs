using GtpsGuard.Configuration;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.App.Web;

public class WebChecksTests
{
    [Fact]
    public async Task Working_proxy_passes_every_check()
    {
        await using var proxy = new WebProxyFixture();
        File.WriteAllBytes(proxy.PathOf("a.pfx"), TestCertificates.CreatePfx(["login.contoh.id"]));
        proxy.Web = proxy.Web with { HttpsPorts = [WebProxyFixture.FindFreePort()], Certificates = ["a.pfx"] };
        await proxy.StartAsync();

        var checks = await RunAsync(proxy);

        Assert.Equal(["Proxy web", "Sertifikat", "Web server GTPS", "Jalur login"], checks.Select(c => c.Name));
        Assert.All(checks, c => Assert.Equal(CheckOutcome.Passed, c.Outcome));
        Assert.Contains("login.contoh.id", checks[1].Detail);
        Assert.Equal(["GET / HTTP/1.1", "POST /growtopia/server_data.php HTTP/1.1"], proxy.Game.Requests.Select(r => r.Line));
    }

    [Fact]
    public async Task Proxy_that_is_turned_off_is_only_a_warning()
    {
        await using var proxy = new WebProxyFixture();
        proxy.Web = proxy.Web with { Enabled = false };

        Assert.Equal(CheckOutcome.Warning, Assert.Single(await RunAsync(proxy)).Outcome);
    }

    [Fact]
    public async Task Proxy_that_does_not_run_stops_protect()
    {
        await using var proxy = new WebProxyFixture();
        proxy.Host.Status = new WebStatus(WebState.Failed, "port 443 sudah dipakai game.exe", "pindahkan");

        var check = (await RunAsync(proxy))[0];

        Assert.Equal((CheckOutcome.Failed, true, "pindahkan"), (check.Outcome, check.IsRequired, check.Solution));
    }

    [Fact]
    public async Task Silent_game_web_server_is_a_warning_with_advice()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        await proxy.Game.DisposeAsync();

        var checks = await RunAsync(proxy);

        Assert.Equal([CheckOutcome.Passed, CheckOutcome.Warning, CheckOutcome.Warning], checks.Select(c => c.Outcome));
        Assert.Contains("belum ada program yang membuka port", checks[1].Detail);
        Assert.DoesNotContain(checks, c => c.IsRequired && c.Outcome == CheckOutcome.Failed);
    }

    [Fact]
    public async Task Login_page_without_a_server_address_is_noticed()
    {
        await using var proxy = await new WebProxyFixture().StartAsync();
        proxy.Game.Answer = _ => GameWebServer.Reply("tidak ada", "404 Not Found");

        var check = (await RunAsync(proxy)).Single(c => c.Name == "Jalur login");

        Assert.Equal(CheckOutcome.Warning, check.Outcome);
        Assert.Contains("HTTP 404", check.Detail);
    }

    private static Task<IReadOnlyList<CheckResult>> RunAsync(WebProxyFixture proxy) =>
        new WebChecks(proxy.Host, () => new GuardConfig { Web = proxy.Web }, TimeProvider.System).RunAsync();
}
