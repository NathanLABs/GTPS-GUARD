namespace GtpsGuard.Configuration;

public enum ConfigSource
{
    File,

    NewDefault,

    LastGoodCopy
}

public sealed record ConfigStartup(ConfigStore? Store, ConfigSource Source, IReadOnlyList<ConfigProblem> Problems);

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

    public ConfigResult Reload()
    {
        lock (_reloadLock)
        {
            var (result, json) = Load(FilePath);

            // beda sama start: di sini typo langsung ditolak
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
