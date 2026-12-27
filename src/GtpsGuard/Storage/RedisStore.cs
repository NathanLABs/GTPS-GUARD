using System.Net;
using System.Net.Security;
using GtpsGuard.Configuration;
using StackExchange.Redis;

namespace GtpsGuard.Storage;

internal sealed class RedisStore(StorageConfig settings, string? password) : IRemoteStore, IAsyncDisposable
{
    private const int TimeoutMilliseconds = 3_000;

    private ConnectionMultiplexer? _connection;

    public Task<IReadOnlyList<byte[]?>> ReadAsync(IReadOnlyList<string> names, CancellationToken cancellation) =>
        UseAsync<IReadOnlyList<byte[]?>>(async database =>
        {
            // satu-satu tapi dikirim barengan, soalnya di cluster MGET gak bisa lintas node
            var values = await Task.WhenAll(names.Select(name => database.StringGetAsync(name)));
            return [.. values.Select(value => (byte[]?)value)];
        }, cancellation);

    public Task WriteAsync(string name, byte[] value, TimeSpan lifetime, CancellationToken cancellation) =>
        UseAsync(database => database.StringSetAsync(name, value, lifetime), cancellation);

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
            await _connection.DisposeAsync();
    }

    private async Task<T> UseAsync<T>(Func<IDatabase, Task<T>> work, CancellationToken cancellation)
    {
        try
        {
            _connection ??= await ConnectionMultiplexer.ConnectAsync(CreateOptions()).WaitAsync(cancellation);
            return await work(_connection.GetDatabase()).WaitAsync(cancellation);
        }
        catch (RedisException error)
        {
            throw new RemoteStoreException(Describe(error), error);
        }
        catch (TimeoutException error)
        {
            throw new RemoteStoreException("tidak menjawab", error);
        }
    }

    private static string Describe(RedisException error)
    {
        var text = error.ToString();
        if (text.Contains("WRONGPASS", StringComparison.Ordinal) || text.Contains("NOAUTH", StringComparison.Ordinal)
            || text.Contains("invalid password", StringComparison.OrdinalIgnoreCase)
            || error is RedisConnectionException { FailureType: ConnectionFailureType.AuthenticationFailure })
            return "password-nya salah atau belum diisi";

        return error is RedisConnectionException ? "tidak bisa dihubungi" : error.Message;
    }

    private ConfigurationOptions CreateOptions()
    {
        var options = new ConfigurationOptions
        {
            EndPoints = { { settings.Host, settings.Port } },
            User = settings.User.Length > 0 ? settings.User : null,
            Password = password,
            DefaultDatabase = settings.Database,
            Ssl = settings.Tls,
            SslHost = settings.Tls ? settings.Host : null,
            ClientName = "GTPS-GUARD",
            AbortOnConnectFail = true,
            ConnectRetry = 1,
            ConnectTimeout = TimeoutMilliseconds,
            AsyncTimeout = TimeoutMilliseconds,
            SyncTimeout = TimeoutMilliseconds,
            IncludeDetailInExceptions = false
        };

        // sertifikat buatan sendiri cuma diterima kalau servernya di komputer ini
        options.CertificateValidation += (_, _, _, errors) => errors == SslPolicyErrors.None || IsLocal(settings.Host);
        return options;
    }

    internal static bool IsLocal(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
}
