using System.Net;
using System.Net.Http;
using System.Text;
using GtpsGuard.Configuration;
using GtpsGuard.Protection;

namespace GtpsGuard.Web;

internal sealed class WebChecks(WebProxyHost host, Func<GuardConfig> readConfig, TimeProvider time)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan CertificateNotice = TimeSpan.FromDays(14);

    public async Task<IReadOnlyList<CheckResult>> RunAsync()
    {
        var web = readConfig().Web;
        if (!web.Enabled)
        {
            return
            [
                new CheckResult(
                    "Proxy web", CheckOutcome.Warning, "dimatikan, jadi web dan login belum dilindungi",
                    "Ikuti docs/web.md, lalu isi web.enabled dengan true")
            ];
        }

        using var upstream = new Upstream(web);
        return [CheckProxy(web), .. CheckCertificates(), await CheckUpstreamAsync(upstream, web), .. await CheckLoginAsync(upstream, web)];
    }

    private CheckResult CheckProxy(WebConfig web)
    {
        const string name = "Proxy web";
        return host.Status switch
        {
            { State: WebState.Running } => new(
                name, CheckOutcome.Passed, $"jalan di port {string.Join(", ", web.Ports)}", IsRequired: true),
            { State: WebState.Failed } failed => new(name, CheckOutcome.Failed, failed.Problem, failed.Solution, IsRequired: true),
            _ => new(name, CheckOutcome.Failed, "masih disiapkan", "Tunggu beberapa detik, lalu coba lagi", IsRequired: true)
        };
    }

    private IEnumerable<CheckResult> CheckCertificates()
    {
        const string name = "Sertifikat";
        var now = time.GetUtcNow();
        foreach (var certificate in host.Certificates?.All ?? [])
        {
            var left = certificate.ExpiresAt - now;
            var names = string.Join(", ", certificate.Names);
            yield return left <= TimeSpan.Zero
                ? new(name, CheckOutcome.Failed, $"{certificate.File} sudah kedaluwarsa", "Ganti dengan file .pfx yang baru")
                : left <= CertificateNotice
                    ? new(name, CheckOutcome.Warning, $"{certificate.File} kedaluwarsa dalam {Wording.TimeLeft(left)}", "Siapkan file .pfx yang baru")
                    : new(name, CheckOutcome.Passed, $"{certificate.File} untuk {names}, berlaku {Wording.TimeLeft(left)} lagi");
        }
    }

    private static async Task<CheckResult> CheckUpstreamAsync(Upstream upstream, WebConfig web)
    {
        const string name = "Web server GTPS";
        var address = WebProxyService.Shown(web.Upstream);
        try
        {
            var (status, _) = await SendAsync(upstream, HttpMethod.Get, "/");
            return new(name, CheckOutcome.Passed, $"menjawab di {address} (HTTP {(int)status})");
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException)
        {
            return new(
                name, CheckOutcome.Warning, $"{address} tidak bisa dihubungi: {WebTrouble.DescribeUpstream(error, web.Upstream)}",
                "Nyalakan server GTPS, atau betulkan web.upstream");
        }
    }

    // sama kayak yang dikirim game pertama kali
    private static async Task<IReadOnlyList<CheckResult>> CheckLoginAsync(Upstream upstream, WebConfig web)
    {
        const string name = "Jalur login";
        if (web.LoginPaths.Paths.FirstOrDefault(path => !path.EndsWith('/')) is not { } path)
            return [];

        try
        {
            var (status, body) = await SendAsync(upstream, HttpMethod.Post, path);
            return
            [
                status == HttpStatusCode.OK && body.Contains("server|", StringComparison.Ordinal)
                    ? new(name, CheckOutcome.Passed, $"{path} menjawab alamat server game")
                    : new(
                        name, CheckOutcome.Warning, $"{path} menjawab HTTP {(int)status} tanpa alamat server game",
                        "Kalau login di server Anda memakai alamat lain, betulkan web.loginPaths")
            ];
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException)
        {
            return [new(name, CheckOutcome.Warning, $"{path} tidak bisa dicoba", "Bereskan dulu Web server GTPS di atas")];
        }
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(Upstream upstream, HttpMethod method, string path)
    {
        using var timeout = new CancellationTokenSource(Patience);
        using var request = new HttpRequestMessage(method, upstream.PrefixFor(default) + path);
        request.Headers.Host = "www.growtopia1.com";
        request.Headers.ConnectionClose = true;
        if (method == HttpMethod.Post)
            request.Content = new StringContent("", Encoding.UTF8, "application/x-www-form-urlencoded");

        using var response = await upstream.InvokerFor(method.Method).SendAsync(request, timeout.Token);
        var start = new byte[64 * 1024];
        await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
        var length = await body.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, timeout.Token);
        return (response.StatusCode, Encoding.UTF8.GetString(start, 0, length));
    }
}
