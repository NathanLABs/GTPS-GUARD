using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Storage;
using GtpsGuard.Tests.App.Web;
using GtpsGuard.Tests.Support;
using GtpsGuard.Windows;

namespace GtpsGuard.Tests.App.Storage;

internal sealed class StorageGuard : IAsyncDisposable
{
    private static readonly string Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private readonly TempFolder _folder = new();
    private volatile GuardConfig _config;

    public StorageGuard(StorageKind kind, int port, string? password = null, bool isSecure = false, int syncSeconds = 1)
    {
        _config = new GuardConfig
        {
            Storage = new StorageConfig { Type = kind, Port = port, Tls = isSecure, User = "guard", SyncSeconds = syncSeconds }
        };
        if (kind == StorageKind.Redis)
            Settings = Settings with { User = "" };
        Secrets = new SecretStore(_folder.PathOf("config.secrets.json"));
        Secrets.Write(SecretStore.StorageKey, Key);
        if (password is not null)
            Secrets.Write(SecretStore.StoragePassword, password);
        Bans = new BanList(() => _config.Ban, TimeProvider.System);
        Service = new StorageService(Bans, new UdpFilterHost(TimeProvider.System), Secrets, () => _config, TimeProvider.System, Logger);
    }

    public SecretStore Secrets { get; }

    public BanList Bans { get; }

    public StorageService Service { get; }

    public ListLogger<StorageService> Logger { get; } = new();

    public StorageConfig Settings
    {
        get => _config.Storage;
        set => _config = _config with { Storage = value };
    }

    public static FakeStorageServer StartServer(
        StorageKind kind, string? password = null, int port = 0, X509Certificate2? certificate = null) =>
        kind == StorageKind.Redis ? new FakeRedis(password, port, certificate) : new FakeMemcached(password, port, certificate);

    public async Task StartAsync()
    {
        await Service.StartAsync(TestContext.Current.CancellationToken);
        await WebProxyFixture.UntilAsync(() => Service.Status.SyncedAt is not null);
    }

    public async ValueTask DisposeAsync()
    {
        await Service.StopAsync(CancellationToken.None);
        Service.Dispose();
        _folder.Dispose();
    }
}
