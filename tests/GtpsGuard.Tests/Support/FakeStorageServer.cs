using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace GtpsGuard.Tests.Support;

// redis dan memcached mini, cukup buat perintah yang dipakai
internal abstract class FakeStorageServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly X509Certificate2? _certificate;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<TcpClient, Task> _clients = [];
    private readonly Task _accepting;

    protected FakeStorageServer(string? password, int port, X509Certificate2? certificate)
    {
        Password = password;
        _certificate = certificate;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public ConcurrentDictionary<string, byte[]> Data { get; init; } = [];

    protected string? Password { get; }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        foreach (var client in _clients.Keys)
            client.Dispose();
        await Task.WhenAll([_accepting, .. _clients.Values]).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }

    protected abstract Task TalkAsync(LineStream stream, CancellationToken stop);

    private async Task AcceptAsync()
    {
        while (true)
        {
            var client = await _listener.AcceptTcpClientAsync(_stop.Token);
            _clients[client] = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            Stream stream = client.GetStream();
            if (_certificate is not null)
            {
                var secure = new SslStream(stream);
                await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, _stop.Token);
                stream = secure;
            }

            await TalkAsync(new LineStream(stream), _stop.Token);
        }
    }

    protected sealed class LineStream(Stream stream)
    {
        private readonly BufferedStream _input = new(stream);

        public async Task<string> ReadLineAsync(CancellationToken stop)
        {
            var line = new List<byte>();
            var one = new byte[1];
            while (true)
            {
                await _input.ReadExactlyAsync(one, stop);
                if (one[0] == '\n')
                    return Encoding.UTF8.GetString([.. line]).TrimEnd('\r');
                line.Add(one[0]);
            }
        }

        public async Task<byte[]> ReadValueAsync(int length, CancellationToken stop)
        {
            var value = new byte[length + 2];
            await _input.ReadExactlyAsync(value, stop);
            return value[..length];
        }

        public async Task WriteAsync(string text, CancellationToken stop) => await stream.WriteAsync(Encoding.UTF8.GetBytes(text), stop);

        public async Task WriteAsync(string before, byte[] value, CancellationToken stop) =>
            await stream.WriteAsync((byte[])[.. Encoding.UTF8.GetBytes(before), .. value, .. "\r\n"u8], stop);
    }
}

internal sealed class FakeRedis(string? password = null, int port = 0, X509Certificate2? certificate = null)
    : FakeStorageServer(password, port, certificate)
{
    protected override async Task TalkAsync(LineStream stream, CancellationToken stop)
    {
        var isWelcome = Password is null;
        while (true)
        {
            var count = int.Parse((await stream.ReadLineAsync(stop))[1..], CultureInfo.InvariantCulture);
            var parts = new List<byte[]>();
            for (var i = 0; i < count; i++)
                parts.Add(await stream.ReadValueAsync(int.Parse((await stream.ReadLineAsync(stop))[1..], CultureInfo.InvariantCulture), stop));

            var words = parts.Select(Encoding.UTF8.GetString).ToList();
            var command = words[0].ToUpperInvariant();
            if (command == "AUTH")
            {
                isWelcome = words[^1] == Password;
                await stream.WriteAsync(isWelcome ? "+OK\r\n" : "-WRONGPASS invalid username-password pair or user is disabled.\r\n", stop);
            }
            else if (!isWelcome)
            {
                await stream.WriteAsync("-NOAUTH Authentication required.\r\n", stop);
            }
            else
            {
                await AnswerAsync(stream, command, words, parts, stop);
            }
        }
    }

    private async Task AnswerAsync(LineStream stream, string command, List<string> words, List<byte[]> parts, CancellationToken stop)
    {
        switch (command)
        {
            case "GET" when Data.TryGetValue(words[1], out var value):
                await stream.WriteAsync($"${value.Length}\r\n", value, stop);
                break;
            case "GET":
                await stream.WriteAsync("$-1\r\n", stop);
                break;
            case "SET":
                Data[words[1]] = parts[2];
                await stream.WriteAsync("+OK\r\n", stop);
                break;
            case "SETEX":
                Data[words[1]] = parts[3];
                await stream.WriteAsync("+OK\r\n", stop);
                break;
            case "ECHO":
                await stream.WriteAsync($"${parts[1].Length}\r\n", parts[1], stop);
                break;
            case "PING":
                await stream.WriteAsync("+PONG\r\n", stop);
                break;
            case "SELECT":
                await stream.WriteAsync("+OK\r\n", stop);
                break;
            case "SUBSCRIBE":
                await stream.WriteAsync($"*3\r\n$9\r\nsubscribe\r\n${parts[1].Length}\r\n{words[1]}\r\n:1\r\n", stop);
                break;
            case "INFO":
                var info = "redis_version:7.4.0\r\nredis_mode:standalone\r\nrole:master\r\n"u8.ToArray();
                await stream.WriteAsync($"${info.Length}\r\n", info, stop);
                break;
            default:
                await stream.WriteAsync($"-ERR unknown command '{command}'\r\n", stop);
                break;
        }
    }
}

internal sealed class FakeMemcached(string? password = null, int port = 0, X509Certificate2? certificate = null)
    : FakeStorageServer(password, port, certificate)
{
    public string? StrangeAnswer { get; set; }

    protected override async Task TalkAsync(LineStream stream, CancellationToken stop)
    {
        var isWelcome = Password is null;
        while (true)
        {
            var words = (await stream.ReadLineAsync(stop)).Split(' ');
            var value = words[0] == "set" ? await stream.ReadValueAsync(int.Parse(words[4], CultureInfo.InvariantCulture), stop) : [];
            if (StrangeAnswer is { } strange)
            {
                await stream.WriteAsync(strange, stop);
            }
            else if (!isWelcome)
            {
                isWelcome = words[0] == "set" && Encoding.UTF8.GetString(value).Split(' ', 2)[1] == Password;
                await stream.WriteAsync(isWelcome ? "STORED\r\n" : "CLIENT_ERROR authentication failure\r\n", stop);
            }
            else if (words[0] == "set")
            {
                // tanggalnya harus di depan, lebih dari 30 hari dihitung sebagai tanggal
                Assert.True(long.Parse(words[3], CultureInfo.InvariantCulture) > DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                Data[words[1]] = value;
                await stream.WriteAsync("STORED\r\n", stop);
            }
            else
            {
                foreach (var name in words.Skip(1))
                {
                    if (Data.TryGetValue(name, out var found))
                        await stream.WriteAsync($"VALUE {name} 0 {found.Length}\r\n", found, stop);
                }

                await stream.WriteAsync("END\r\n", stop);
            }
        }
    }
}
