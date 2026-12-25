namespace GtpsGuard.Configuration;

public enum ConfigSource
{
    File,

    /// <summary>config.json belum ada, jadi dibuatkan dari contoh bawaan.</summary>
    NewDefault,

    /// <summary>config.json hilang atau salah, jadi dipakai salinan terakhir yang pernah berhasil.</summary>
    LastGoodCopy
}

/// <param name="Store">Null bila tidak ada satu pun config yang bisa dipakai.</param>
/// <param name="Source">Asal config yang dipakai.</param>
/// <param name="Problems">Hal yang perlu diberitahukan ke pemilik server.</param>
public sealed record ConfigStartup(ConfigStore? Store, ConfigSource Source, IReadOnlyList<ConfigProblem> Problems);

/// <summary>
/// Memegang config yang sedang berlaku. Config baru hanya menggantikan yang lama bila lolos pemeriksaan.
/// </summary>
public sealed class ConfigStore
{
    private readonly string _lastGoodPath;
    private readonly Func<IReadOnlySet<int>> _readRdpPorts;
    private readonly Lock _reloadLock = new();
    private GuardConfig _current = new();

    private ConfigStore(string path, Func<IReadOnlySet<int>> readRdpPorts)
    {
        FilePath = path;
        _lastGoodPath = Path.ChangeExtension(path, ".lastgood" + Path.GetExtension(path));
        _readRdpPorts = readRdpPorts;
    }

    public string FilePath { get; }

    public GuardConfig Current => Volatile.Read(ref _current);

    /// <param name="path">Lokasi config.json.</param>
    /// <param name="readRdpPorts">Dibaca ulang setiap kali config dimuat, karena port RDP bisa diganti kapan saja.</param>
    public static ConfigStartup Open(string path, Func<IReadOnlySet<int>> readRdpPorts)
    {
        var store = new ConfigStore(path, readRdpPorts);
        var source = ConfigSource.File;

        if (!File.Exists(path) && !File.Exists(store._lastGoodPath))
        {
            source = ConfigSource.NewDefault;
            if (TryWrite(path, () => WriteExample(path)) is { } writeProblem)
                return new ConfigStartup(null, source, [writeProblem]);
        }

        var (result, json) = store.Load(path);
        if (result.Config is { } config)
        {
            store._current = config;
            return new ConfigStartup(store, source, [.. result.Problems, .. store.KeepCopy(json)]);
        }

        if (store.Load(store._lastGoodPath).Result.Config is not { } lastGood)
            return new ConfigStartup(null, source, result.Problems);

        store._current = lastGood;
        return new ConfigStartup(store, ConfigSource.LastGoodCopy, result.Problems);
    }

    /// <summary>
    /// Membaca ulang config.json. <see cref="ConfigResult.Config"/> null berarti ditolak dan config lama tetap berlaku.
    /// </summary>
    public ConfigResult Reload()
    {
        lock (_reloadLock)
        {
            var (result, json) = Load(FilePath);

            // Berbeda dengan saat start: di sini ada orang yang menunggu jawaban,
            // jadi kunci yang salah ketik lebih baik langsung ditolak.
            if (result.Config is null || result.Problems.Count > 0)
                return result with { Config = null };

            Volatile.Write(ref _current, result.Config);
            return result with { Problems = KeepCopy(json) };
        }
    }

    private (ConfigResult Result, string Json) Load(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            return (ConfigParser.Parse(json, _readRdpPorts()), json);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            var message = error is FileNotFoundException or DirectoryNotFoundException
                ? "file tidak ditemukan"
                : $"tidak bisa dibaca: {error.Message}";
            return (new ConfigResult(null, [new ConfigProblem(Path.GetFileName(path), message)]), "");
        }
    }

    // Ditulis ke file sementara dulu, supaya listrik mati di tengah jalan tidak merusak salinan lama.
    private IReadOnlyList<ConfigProblem> KeepCopy(string json)
    {
        var problem = TryWrite(_lastGoodPath, () =>
        {
            var temporary = _lastGoodPath + ".tmp";
            File.WriteAllText(temporary, json);
            File.Move(temporary, _lastGoodPath, overwrite: true);
        });

        return problem is null ? [] : [problem];
    }

    private static void WriteExample(string path)
    {
        using var example = typeof(ConfigStore).Assembly.GetManifestResourceStream("config.example.json")!;
        using var file = new FileStream(path, FileMode.CreateNew);
        example.CopyTo(file);
    }

    private static ConfigProblem? TryWrite(string path, Action write)
    {
        try
        {
            write();
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new ConfigProblem(Path.GetFileName(path), $"tidak bisa ditulis: {error.Message}");
        }
    }
}
