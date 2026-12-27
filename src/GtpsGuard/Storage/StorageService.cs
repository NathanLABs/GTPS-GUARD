using System.Security.Cryptography;
using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Hosting;
using GtpsGuard.Protection;
using GtpsGuard.Windows;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Storage;

// jalan sendiri di belakang. jalur paket cuma lihat memori, gak pernah nunggu ini
internal sealed class StorageService(
    BanList bans, UdpFilterHost game, SecretStore secrets, Func<GuardConfig> readConfig, TimeProvider time,
    ILogger<StorageService> logger)
    : SupervisedService(time, logger)
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan LastSyncPatience = TimeSpan.FromMilliseconds(1_500);

    private readonly TimeProvider _time = time;
    private StorageStatus _status = StorageStatus.Memory;

    public StorageStatus Status => Volatile.Read(ref _status);

    public async Task<IReadOnlyList<CheckResult>> CheckAsync()
    {
        const string name = "Penyimpanan";
        var settings = readConfig().Storage;
        if (settings.Type == StorageKind.Memory)
            return [];

        var probe = $"{settings.Prefix}:tes:{RandomNumberGenerator.GetHexString(16, lowercase: true)}";
        var value = RandomNumberGenerator.GetBytes(32);
        var server = $"{settings.Type.ToString().ToLowerInvariant()} di {settings.Address}";
        try
        {
            await using var store = Open(settings, ReadSecrets().Password);
            await store.Remote.WriteAsync(probe, value, TimeSpan.FromMinutes(1), CancellationToken.None);
            return (await store.Remote.ReadAsync([probe], CancellationToken.None))[0] is { } back && back.AsSpan().SequenceEqual(value)
                ? [new CheckResult(name, CheckOutcome.Passed, $"{server} bisa ditulis dan dibaca")]
                : [new CheckResult(name, CheckOutcome.Warning, $"{server} tidak mengembalikan data yang disimpan", "Periksa apakah memorinya penuh")];
        }
        catch (RemoteStoreException error)
        {
            return
            [
                new CheckResult(
                    name, CheckOutcome.Warning, $"{server} tidak bisa dipakai: {error.Message}. Memori sendiri dipakai dulu",
                    "Periksa bagian storage di file pengaturan, dan isi password-nya dengan GTPS-GUARD.exe --secret storage-password")
            ];
        }
    }

    protected override async Task RunAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            var settings = readConfig().Storage;
            if (settings.Type == StorageKind.Memory)
                Volatile.Write(ref _status, StorageStatus.Memory);
            else
                await KeepInSyncAsync(settings, stopping);

            await PauseAsync(CheckEvery, stopping);
        }
    }

    private async Task KeepInSyncAsync(StorageConfig settings, CancellationToken stopping)
    {
        Volatile.Write(ref _status, new StorageStatus(settings.Type, settings.Address));
        var memory = new SharedMemory(bans, game.Flows, new SharedCodec(ReadKey(), settings.Prefix, settings.Compression));
        var used = ReadSecrets();
        await using var store = Open(settings, used.Password);
        bool IsCurrent() => !stopping.IsCancellationRequested && readConfig().Storage == settings;

        // password atau kunci yang baru disimpan langsung dipakai, gak usah restart
        while (IsCurrent() && ReadSecrets() == used)
        {
            await TrySyncAsync(memory, store.Remote, stopping);
            var startedAt = _time.GetTimestamp();
            while (_time.GetElapsedTime(startedAt) < TimeSpan.FromSeconds(settings.SyncSeconds) && IsCurrent())
                await PauseAsync(CheckEvery, stopping);
        }

        // titip yang terakhir sebelum pergi
        using var patience = new CancellationTokenSource(LastSyncPatience, _time);
        if (Status.Problem.Length == 0)
            await TrySyncAsync(memory, store.Remote, patience.Token);
    }

    private async Task TrySyncAsync(SharedMemory memory, IRemoteStore remote, CancellationToken cancellation)
    {
        var before = Status;
        try
        {
            var result = await memory.SyncAsync(remote, cancellation);
            Volatile.Write(ref _status, before with { SyncedAt = _time.GetUtcNow(), Problem = "" });
            if (before.SyncedAt is null || before.Problem.Length > 0)
            {
                logger.LogInformation(
                    "Penyimpanan {Kind} di {Server} tersambung. Sekarang ada {Bans} ban dan {Regulars} alamat pemain lama",
                    before.Name, before.Server, bans.Active.Count, game.Flows.ExportRegulars().Count);
            }

            if (result.Damaged > 0)
                logger.LogWarning("{Count} bagian data di {Server} rusak atau diubah orang lain, jadi diganti", result.Damaged, before.Server);
        }
        catch (RemoteStoreException error)
        {
            Volatile.Write(ref _status, before with { Problem = error.Message });
            if (before.Problem != error.Message)
            {
                logger.LogWarning(
                    "Penyimpanan {Kind} di {Server} tidak bisa dipakai: {Problem}. Memori sendiri dipakai dulu, dan terus dicoba lagi",
                    before.Name, before.Server, error.Message);
            }
        }
        catch (OperationCanceledException)
        {
            // disuruh berhenti
        }
    }

    private byte[] ReadKey() => secrets.Read(SecretStore.StorageKey) is { } text
        ? SharedCodec.KeyFrom(text)
        : secrets.ReadOrCreateKey(SecretStore.StorageKey, error => logger.LogWarning(
            "Kunci penyimpanan tidak bisa disimpan: {Reason}. Data lama tidak akan terbaca lagi setelah restart", Wording.Reason(error)));

    private (string? Password, string? Key) ReadSecrets() =>
        (secrets.Read(SecretStore.StoragePassword), secrets.Read(SecretStore.StorageKey));

    private OpenStore Open(StorageConfig settings, string? password) => new(settings.Type == StorageKind.Redis
        ? new RedisStore(settings, password)
        : new MemcachedStore(settings, password, _time));

    private async Task PauseAsync(TimeSpan duration, CancellationToken stopping) =>
        await Task.Delay(duration, _time, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private sealed record OpenStore(IRemoteStore Remote) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Remote is IAsyncDisposable disposable ? disposable.DisposeAsync() : ValueTask.CompletedTask;
    }
}
