using System.Net;
using System.Net.Sockets;
using GtpsGuard.Configuration;
using GtpsGuard.Hosting;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Web;

internal sealed class WebProxyService(
    WebProxyParts parts, string certificateFolder, Func<string?> readCertificatePassword, ILogger<WebProxyService> logger,
    TimeSpan? retryEvery = null, TimeSpan? lookEvery = null, Func<WebConfig, CancellationToken, Task<bool>>? isAnswering = null)
    : SupervisedService(parts.Time, logger)
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan ProbePatience = TimeSpan.FromSeconds(5);
    private const int MostSilentProbes = 3;

    private readonly TimeSpan _retryEvery = retryEvery ?? TimeSpan.FromSeconds(5);
    private readonly TimeSpan _lookEvery = lookEvery ?? TimeSpan.FromSeconds(30);
    private readonly Func<WebConfig, CancellationToken, Task<bool>> _isAnswering = isAnswering ?? IsAnsweringAsync;
    private string _lastProblem = "";

    protected override async Task RunAsync(CancellationToken stopping)
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                var web = parts.ReadConfig().Web;
                if (web.Enabled)
                    await RunProxyAsync(web, stopping);
                else
                    TurnOff();

                await PauseAsync(CheckEvery, stopping);
            }
        }
        finally
        {
            TurnOff();
        }
    }

    private async Task RunProxyAsync(WebConfig web, CancellationToken stopping)
    {
        if (parts.Host.Status.State != WebState.Failed)
            parts.Host.Status = new WebStatus(WebState.Starting);

        WebProxy proxy;
        try
        {
            parts.Host.Certificates = web.HttpsPorts.Count > 0 ? LoadCertificates(web) : null;
            proxy = await WebProxy.StartAsync(web, parts, stopping);
        }
        catch (Exception error) when (!stopping.IsCancellationRequested)
        {
            Report(WebTrouble.DescribeStart(error, web));
            await PauseWhileUnchangedAsync(web, _retryEvery, stopping);
            return;
        }

        await using (proxy)
        {
            _lastProblem = "";
            parts.Host.Status = new WebStatus(WebState.Running);
            logger.LogInformation(
                "Proxy web jalan di port {Ports}, diteruskan ke {Upstream}", string.Join(", ", web.Ports), Shown(web.Upstream));
            var silentProbes = 0;
            while (await PauseWhileUnchangedAsync(web, _lookEvery, stopping))
            {
                RefreshCertificates(web);
                silentProbes = await _isAnswering(web, stopping) ? 0 : silentProbes + 1;
                if (silentProbes < MostSilentProbes)
                    continue;

                logger.LogError("Proxy web tidak menerima koneksi lagi, jadi dinyalakan ulang");
                return;
            }

            if (!stopping.IsCancellationRequested)
                logger.LogInformation("Pengaturan web berubah, proxy web dinyalakan ulang");
        }
    }

    // nyambung ke port sendiri, sekadar tahu masih diangkat atau gak
    private static async Task<bool> IsAnsweringAsync(WebConfig web, CancellationToken stopping)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        patience.CancelAfter(ProbePatience);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(web.ListenAddress ?? IPAddress.Loopback, web.Ports[0], patience.Token);
            return true;
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException)
        {
            return stopping.IsCancellationRequested;
        }
    }

    internal static string Shown(Uri upstream) => upstream.GetLeftPart(UriPartial.Authority);

    // yang di luar daftar ini langsung kepakai tanpa nyalain ulang proxy
    private static string Describe(WebConfig web) => string.Join('|',
        web.Enabled, web.ListenAddress, string.Join(',', web.HttpPorts), string.Join(',', web.HttpsPorts), web.Upstream,
        string.Join('*', web.Certificates), web.Timeouts, web.Limits.BodyKilobytes, web.Limits.Connections);

    private void TurnOff()
    {
        if (parts.Host.Status.State != WebState.TurnedOff)
            parts.Host.Status = new WebStatus(WebState.TurnedOff);
        _lastProblem = "";
    }

    private void Report(WebStatus status)
    {
        parts.Host.Status = status;
        if (status.Problem != _lastProblem)
            logger.LogError("Proxy web tidak jalan: {Problem}. {Solution}", status.Problem, status.Solution);
        _lastProblem = status.Problem;
    }

    private CertificateBook LoadCertificates(WebConfig web) =>
        CertificateBook.Load(web.Certificates, certificateFolder, readCertificatePassword());

    private void RefreshCertificates(WebConfig web)
    {
        if (parts.Host.Certificates is not { HasChanged: true })
            return;

        try
        {
            parts.Host.Certificates = LoadCertificates(web);
            logger.LogInformation("Sertifikat baru sudah dipakai");
        }
        catch (CertificateProblem error)
        {
            // bisa jadi filenya lagi ditulis, yang lama tetap jalan
            if (error.Message != _lastProblem)
                logger.LogWarning("Sertifikat baru belum bisa dipakai, yang lama tetap jalan: {Problem}", error.Message);
            _lastProblem = error.Message;
        }
    }

    // false = pengaturannya berubah atau disuruh berhenti
    private async Task<bool> PauseWhileUnchangedAsync(WebConfig web, TimeSpan duration, CancellationToken stopping)
    {
        var settings = Describe(web);
        var startedAt = parts.Time.GetTimestamp();
        while (parts.Time.GetElapsedTime(startedAt) < duration)
        {
            await PauseAsync(CheckEvery, stopping);
            if (stopping.IsCancellationRequested || Describe(parts.ReadConfig().Web) != settings)
                return false;
        }

        return true;
    }

    private async Task PauseAsync(TimeSpan duration, CancellationToken stopping) =>
        await Task.Delay(duration, parts.Time, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
}
