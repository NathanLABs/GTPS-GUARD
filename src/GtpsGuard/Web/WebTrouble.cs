using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using GtpsGuard.Configuration;
using GtpsGuard.Windows;

namespace GtpsGuard.Web;

// error dari .NET dijelasin pakai bahasa yang bisa ditindaklanjuti
internal static class WebTrouble
{
    public static WebStatus DescribeStart(Exception error, WebConfig web)
    {
        if (error is CertificateProblem certificate)
            return Failed(certificate.Message, certificate.Solution);

        return Find<SocketException>(error)?.SocketErrorCode switch
        {
            SocketError.AddressAlreadyInUse or SocketError.AccessDenied => DescribeBusyPort(web),
            SocketError.AddressNotAvailable => Failed(
                $"{web.ListenAddress} bukan alamat server ini", "Betulkan web.listenAddress, alamatnya bisa dilihat lewat ipconfig"),
            _ => Failed(Wording.Reason(error), "Periksa bagian web di file pengaturan, lalu ketik reload")
        };
    }

    public static string DescribeUpstream(Exception? error, Uri upstream)
    {
        if (Find<SocketException>(error)?.SocketErrorCode == SocketError.ConnectionRefused)
            return $"belum ada program yang membuka port {upstream.Port}";

        if (Find<AuthenticationException>(error) is not null)
            return "sambungan TLS ditolak, mungkin seharusnya http:// bukan https://";

        return error switch
        {
            null or OperationCanceledException or TimeoutException => "tidak menjawab",
            HttpRequestException { HttpRequestError: HttpRequestError.InvalidResponse or HttpRequestError.ResponseEnded } =>
                upstream.Scheme == Uri.UriSchemeHttp
                    ? "jawabannya bukan HTTP, mungkin seharusnya https:// bukan http://"
                    : "jawabannya terputus di tengah jalan",
            _ => Wording.Reason(Find<SocketException>(error) ?? error)
        };
    }

    private static WebStatus DescribeBusyPort(WebConfig web)
    {
        var owners = OpenTcpPorts.Read().Where(o => web.Ports.Contains(o.Port) && o.ProcessId != Environment.ProcessId).ToList();
        var busy = owners.Count == 0
            ? $"port {string.Join(" atau ", web.Ports)} tidak bisa dibuka"
            : string.Join(", ", owners.DistinctBy(o => o.Port).Select(o => $"port {o.Port} sudah dipakai {o.Describe()}"));
        return Failed(busy, "Pindahkan port web server GTPS dulu, atau isi web.listenAddress. Caranya ada di docs/web.md");
    }

    private static WebStatus Failed(string problem, string solution) => new(WebState.Failed, problem, solution);

    private static T? Find<T>(Exception? error) where T : Exception
    {
        for (; error is not null; error = error.InnerException)
        {
            if (error is T found)
                return found;
        }

        return null;
    }
}
