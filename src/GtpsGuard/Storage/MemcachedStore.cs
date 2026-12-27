using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using GtpsGuard.Configuration;

namespace GtpsGuard.Storage;

// protokol teksnya sederhana, jadi gak perlu library. koneksinya baru tiap putaran
internal sealed class MemcachedStore(StorageConfig settings, string? password, TimeProvider time) : IRemoteStore
{
    private const int LongestLine = 2_048;
    private const int LargestValue = 8 * 1024 * 1024;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    public Task<IReadOnlyList<byte[]?>> ReadAsync(IReadOnlyList<string> names, CancellationToken cancellation) =>
        UseAsync<IReadOnlyList<byte[]?>>(async (stream, stop) =>
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"get {string.Join(' ', names)}\r\n"), stop);
            var found = new Dictionary<string, byte[]>();
            while (await ReadLineAsync(stream, stop) is var line && line != "END")
            {
                if (line.Split(' ') is not ["VALUE", var name, _, var lengthText, ..]
                    || !int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length > LargestValue)
                    throw Unexpected(line);

                var value = new byte[length];
                await stream.ReadExactlyAsync(value, stop);
                await ReadLineAsync(stream, stop);
                found[name] = value;
            }

            return [.. names.Select(name => found.GetValueOrDefault(name))];
        }, cancellation);

    public Task WriteAsync(string name, byte[] value, TimeSpan lifetime, CancellationToken cancellation) =>
        UseAsync(async (stream, stop) =>
        {
            // lebih dari 30 hari harus ditulis sebagai tanggal
            var until = time.GetUtcNow().Add(lifetime).ToUnixTimeSeconds();
            await SetAsync(stream, $"set {name} 0 {until} {value.Length}", value, stop);
            return true;
        }, cancellation);

    private async Task<T> UseAsync<T>(Func<Stream, CancellationToken, Task<T>> work, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(Patience);
        try
        {
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(settings.Host, settings.Port, timeout.Token);
            await using var stream = await OpenAsync(client, timeout.Token);
            if (password is not null)
                await LogInAsync(stream, timeout.Token);
            return await work(stream, timeout.Token);
        }
        catch (OperationCanceledException error) when (!cancellation.IsCancellationRequested)
        {
            throw new RemoteStoreException("tidak menjawab", error);
        }
        catch (AuthenticationException error)
        {
            throw new RemoteStoreException("sambungan TLS ditolak, periksa storage.tls dan sertifikat servernya", error);
        }
        catch (Exception error) when (error is SocketException or IOException)
        {
            throw new RemoteStoreException("tidak bisa dihubungi", error);
        }
    }

    private async Task<Stream> OpenAsync(TcpClient client, CancellationToken stop)
    {
        if (!settings.Tls)
            return new BufferedStream(client.GetStream());

        var secure = new SslStream(client.GetStream());
        await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = settings.Host,
            RemoteCertificateValidationCallback = (_, _, _, errors) => errors == SslPolicyErrors.None || RedisStore.IsLocal(settings.Host)
        }, stop);
        return new BufferedStream(secure);
    }

    // memcached -Y minta password lewat perintah set yang pertama
    private async Task LogInAsync(Stream stream, CancellationToken stop)
    {
        var login = Encoding.UTF8.GetBytes($"{settings.User} {password}");
        try
        {
            await SetAsync(stream, $"set masuk 0 0 {login.Length}", login, stop);
        }
        catch (RemoteStoreException error)
        {
            throw new RemoteStoreException("nama atau password-nya salah", error);
        }
    }

    private static async Task SetAsync(Stream stream, string command, byte[] value, CancellationToken stop)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"{command}\r\n"), stop);
        await stream.WriteAsync(value, stop);
        await stream.WriteAsync("\r\n"u8.ToArray(), stop);
        var answer = await ReadLineAsync(stream, stop);
        if (answer != "STORED")
            throw Unexpected(answer);
    }

    private static RemoteStoreException Unexpected(string answer) => new(
        answer.StartsWith("CLIENT_ERROR unauth", StringComparison.Ordinal) ? "password-nya salah atau belum diisi"
        : answer.Contains("too large", StringComparison.Ordinal) ? "datanya lebih besar dari batas server itu, naikkan pilihan -I di memcached"
        : $"jawabannya tidak dikenal: {(answer.Length > 80 ? answer[..80] : answer)}");

    private static async Task<string> ReadLineAsync(Stream stream, CancellationToken stop)
    {
        await stream.FlushAsync(stop);
        var line = new List<byte>();
        var one = new byte[1];
        while (line.Count < LongestLine)
        {
            await stream.ReadExactlyAsync(one, stop);
            if (one[0] == '\n')
                return Encoding.ASCII.GetString([.. line]).TrimEnd('\r');
            line.Add(one[0]);
        }

        throw new RemoteStoreException("jawabannya bukan dari memcached");
    }
}
