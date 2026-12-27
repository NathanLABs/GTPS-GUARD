using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace GtpsGuard.Tests.Support;

internal sealed record ReceivedRequest(string Head, byte[] Body, IPAddress From)
{
    public string Line => Head.Split("\r\n")[0];

    public IEnumerable<string> ValuesOf(string header) => Head.Split("\r\n").Skip(1)
        .Where(line => line.StartsWith(header + ":", StringComparison.OrdinalIgnoreCase))
        .Select(line => line[(header.Length + 1)..].Trim());
}

// web server tiruan pakai soket mentah, kayak kebanyakan .exe gtps
internal sealed class GameWebServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly X509Certificate2? _certificate;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentBag<Task> _work = [];
    private bool _isStopped;
    private int _connections;
    private int _busy;
    private int _mostBusy;

    public GameWebServer(X509Certificate2? certificate = null, int port = 0, IPAddress? address = null)
    {
        _certificate = certificate;
        _listener = new TcpListener(address ?? IPAddress.Loopback, port);
        _listener.Start(1_000);
        _work.Add(AcceptAsync());
    }

    public Uri Address => new($"{(_certificate is null ? "http" : "https")}://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}");

    public ConcurrentQueue<ReceivedRequest> Requests { get; } = [];

    public int Connections => Volatile.Read(ref _connections);

    public int MostBusy => Volatile.Read(ref _mostBusy);

    public Func<ReceivedRequest, byte[]> Answer { get; set; } = _ => Reply("server|127.0.0.1\nport|17091\ntype|1\n");

    public TimeSpan ThinkingTime { get; set; }

    public bool KeepsConnections { get; set; }

    public static byte[] Reply(string body, string status = "200 OK", string headers = "Content-Type: text/html; charset=UTF-8\r\n") =>
        Encoding.UTF8.GetBytes($"HTTP/1.1 {status}\r\n{headers}Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");

    public async ValueTask DisposeAsync()
    {
        if (_isStopped)
            return;

        _isStopped = true;
        await _stop.CancelAsync();
        _listener.Stop();
        await Task.WhenAll(_work).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            Interlocked.Increment(ref _connections);
            _work.Add(ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            await using var stream = await OpenAsync(client);
            var from = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
            do
            {
                if (await ReadAsync(stream, from) is not { } request)
                    return;

                Requests.Enqueue(request);
                NoteBusy(Interlocked.Increment(ref _busy));
                try
                {
                    if (ThinkingTime > TimeSpan.Zero)
                        await Task.Delay(ThinkingTime, _stop.Token);
                }
                finally
                {
                    // dikurangi sebelum dijawab, soalnya begitu jawabannya sampai yang berikutnya langsung datang
                    Interlocked.Decrement(ref _busy);
                }

                await stream.WriteAsync(Answer(request), _stop.Token);
            }
            while (KeepsConnections);
        }
    }

    private void NoteBusy(int busy)
    {
        int seen;
        while (busy > (seen = MostBusy) && Interlocked.CompareExchange(ref _mostBusy, busy, seen) != seen)
        {
        }
    }

    private async Task<Stream> OpenAsync(TcpClient client)
    {
        if (_certificate is null)
            return client.GetStream();

        var secure = new SslStream(client.GetStream());
        await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, _stop.Token);
        return secure;
    }

    private async Task<ReceivedRequest?> ReadAsync(Stream stream, IPAddress from)
    {
        var received = new List<byte>();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var count = await stream.ReadAsync(buffer, _stop.Token);
            if (count == 0)
                return null;

            received.AddRange(buffer.AsSpan(0, count));
            var bytes = received.ToArray();
            var end = bytes.AsSpan().IndexOf("\r\n\r\n"u8);
            if (end < 0)
                continue;

            var request = new ReceivedRequest(Encoding.Latin1.GetString(bytes, 0, end), bytes[(end + 4)..], from);
            if (request.Body.Length >= int.Parse(request.ValuesOf("Content-Length").FirstOrDefault() ?? "0"))
                return request;
        }
    }
}
