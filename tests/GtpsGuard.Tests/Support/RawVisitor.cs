using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace GtpsGuard.Tests.Support;

internal sealed record RawResponse(int Status, string Head, byte[] Body)
{
    public string Text => Encoding.UTF8.GetString(Body);
}

// pengunjung dengan soket mentah. alamat asalnya bisa dipilih karena semua 127.x.x.x itu lokal
internal sealed class RawVisitor : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly List<byte> _received = [];
    private Stream _stream;

    private RawVisitor(Socket socket)
    {
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
    }

    private static CancellationToken Cancelled => TestContext.Current.CancellationToken;

    public static async Task<RawVisitor> ConnectAsync(int port, string from = "127.9.0.1", string? secureName = null)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        socket.Bind(new IPEndPoint(IPAddress.Parse(from), 0));
        await socket.ConnectAsync(IPAddress.Loopback, port, Cancelled);
        var visitor = new RawVisitor(socket);
        if (secureName is not null)
        {
            var secure = new SslStream(visitor._stream, leaveInnerStreamOpen: false, (_, _, _, _) => true);
            await secure.AuthenticateAsClientAsync(secureName);
            visitor._stream = secure;
        }

        return visitor;
    }

    public async Task WriteAsync(string text) => await _stream.WriteAsync(Encoding.Latin1.GetBytes(text), Cancelled);

    public async Task WriteAsync(byte[] bytes) => await _stream.WriteAsync(bytes, Cancelled);

    public Task GetAsync(string path = "/", string headers = "") =>
        WriteAsync($"GET {path} HTTP/1.1\r\nHost: contoh.id\r\n{headers}\r\n");

    public async Task<RawResponse> ReadAsync()
    {
        var end = -1;
        while ((end = Received.IndexOf("\r\n\r\n"u8)) < 0)
            Assert.True(await ReceiveAsync(), $"koneksi ditutup sebelum dijawab: {Encoding.Latin1.GetString([.. _received])}");

        var head = Encoding.Latin1.GetString(Received[..end]);
        _received.RemoveRange(0, end + 4);
        var status = int.Parse(head.Split(' ')[1]);
        if (head.Contains("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase))
            return new RawResponse(status, head, await ReadChunksAsync());

        var length = head.Split("\r\n").Where(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            .Select(l => int.Parse(l.Split(':')[1])).FirstOrDefault();
        return new RawResponse(status, head, await TakeAsync(length));
    }

    // true = ditutup servernya
    public async Task<bool> IsClosedWithinAsync(double seconds)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancelled);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            while (await _stream.ReadAsync(new byte[1024], timeout.Token) > 0)
            {
            }

            return true;
        }
        catch (IOException)
        {
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stream.DisposeAsync();
        _socket.Dispose();
    }

    private Span<byte> Received => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_received);

    private async Task<bool> ReceiveAsync()
    {
        var buffer = new byte[64 * 1024];
        var count = await _stream.ReadAsync(buffer, Cancelled);
        _received.AddRange(buffer.AsSpan(0, count));
        return count > 0;
    }

    private async Task<byte[]> TakeAsync(int length)
    {
        while (_received.Count < length)
            Assert.True(await ReceiveAsync(), "jawabannya terpotong");

        var taken = Received[..length].ToArray();
        _received.RemoveRange(0, length);
        return taken;
    }

    private async Task<byte[]> ReadChunksAsync()
    {
        var body = new List<byte>();
        while (true)
        {
            int end;
            while ((end = Received.IndexOf("\r\n"u8)) < 0)
                Assert.True(await ReceiveAsync(), "jawabannya terpotong");

            var length = Convert.ToInt32(Encoding.ASCII.GetString(Received[..end]), 16);
            _received.RemoveRange(0, end + 2);
            body.AddRange(await TakeAsync(length));
            await TakeAsync(2);
            if (length == 0)
                return [.. body];
        }
    }
}
