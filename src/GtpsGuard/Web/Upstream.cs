using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using GtpsGuard.Configuration;
using GtpsGuard.Net;

namespace GtpsGuard.Web;

// sambungan ke web server asli di .exe gtps
internal sealed class Upstream : IDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    private readonly HttpMessageInvoker _reused;
    private readonly HttpMessageInvoker _fresh;
    private readonly Uri _address;
    private readonly IPAddress? _loopback;
    private volatile bool _keepsConnections;

    public Upstream(WebConfig web)
    {
        _address = web.Upstream;
        if (IPAddress.TryParse(_address.IdnHost, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork && IPAddress.IsLoopback(ip))
            _loopback = ip;
        else if (_address.IdnHost.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            _loopback = IPAddress.Loopback;

        _reused = CreateInvoker(Timeout.InfiniteTimeSpan);
        _fresh = CreateInvoker(TimeSpan.Zero);
    }

    // banyak .exe gtps nutup koneksinya diam-diam, request berikutnya yang numpang jadi gagal.
    // makanya baru dipakai ulang kalau servernya bilang sanggup, dan gak pernah buat login
    public HttpMessageInvoker InvokerFor(string method) => _keepsConnections && MayReuse(method) ? _reused : _fresh;

    public static bool MayReuse(string method) => method is "GET" or "HEAD";

    public void NoteAnswer(HttpResponseMessage answer) =>
        _keepsConnections = answer.Headers.ConnectionClose != true
            && (answer.Headers.Contains("Keep-Alive")
                || answer.Headers.Connection.Contains("keep-alive", StringComparer.OrdinalIgnoreCase));

    // tiap pengunjung keluar dari 127.x.x.x yang beda. ada .exe gtps yang nge-ban IP kalau
    // request-nya kebanyakan, kalau semuanya dari 127.0.0.1 ya semua orang ikut keban
    public string PrefixFor(ClientAddress visitor) =>
        $"http://{(_loopback is null ? _address.Host : LocalAddressFor(visitor))}:{_address.Port}";

    public static bool IsAccepted(Uri upstream, SslPolicyErrors errors) => errors == SslPolicyErrors.None || upstream.IsLoopback;

    public void Dispose()
    {
        _reused.Dispose();
        _fresh.Dispose();
    }

    private static IPAddress LocalAddressFor(ClientAddress visitor)
    {
        // 127.0.x.x sengaja dilewat, ada program yang percaya penuh sama 127.0.0.1
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, visitor.Network.GetHashCode());
        return new IPAddress([127, (byte)(1 + (bytes[0] % 254)), bytes[1], (byte)(1 + (bytes[2] % 254))]);
    }

    private HttpMessageInvoker CreateInvoker(TimeSpan lifetime) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        UseProxy = false,
        ActivityHeadersPropagator = null,
        ConnectTimeout = ConnectTimeout,
        ConnectCallback = ConnectAsync,
        PooledConnectionLifetime = lifetime,
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(1),
        MaxResponseHeadersLength = 64
    });

    // TLS-nya diurus di sini, jadi buat HttpClient alamatnya selalu http://
    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellation)
    {
        var socket = _loopback is null
            ? new Socket(SocketType.Stream, ProtocolType.Tcp)
            : new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            if (_loopback is null)
            {
                await socket.ConnectAsync(new DnsEndPoint(_address.IdnHost, _address.Port), cancellation);
            }
            else
            {
                socket.Bind(new IPEndPoint(IPAddress.Parse(context.DnsEndPoint.Host), 0));
                await socket.ConnectAsync(new IPEndPoint(_loopback, _address.Port), cancellation);
            }

            var stream = new NetworkStream(socket, ownsSocket: true);
            return _address.Scheme == Uri.UriSchemeHttps ? await SecureAsync(stream, cancellation) : stream;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private async Task<Stream> SecureAsync(Stream stream, CancellationToken cancellation)
    {
        var secure = new SslStream(stream);
        try
        {
            await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = _address.IdnHost,
                RemoteCertificateValidationCallback = (_, _, _, errors) => IsAccepted(_address, errors)
            }, cancellation);
            return secure;
        }
        catch
        {
            await secure.DisposeAsync();
            throw;
        }
    }
}
