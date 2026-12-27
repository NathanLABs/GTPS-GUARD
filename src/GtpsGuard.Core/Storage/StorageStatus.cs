using GtpsGuard.Configuration;

namespace GtpsGuard.Storage;

public sealed record StorageStatus(StorageKind Kind, string Server = "", DateTimeOffset? SyncedAt = null, string Problem = "")
{
    public static StorageStatus Memory { get; } = new(StorageKind.Memory);

    public string Describe(DateTimeOffset now) => this switch
    {
        { Kind: StorageKind.Memory } => "memory, ban dan alamat pemain lama hilang saat restart",
        { Problem.Length: > 0 } => $"{Name} di {Server} TIDAK BISA DIPAKAI, {Problem}. Memori sendiri dipakai dulu",
        { SyncedAt: { } at } => $"{Name} di {Server}, disamakan {Wording.Duration(now - at)} lalu",
        _ => $"{Name} di {Server}, sedang disambungkan"
    };

    public string Name => Kind.ToString().ToLowerInvariant();
}
