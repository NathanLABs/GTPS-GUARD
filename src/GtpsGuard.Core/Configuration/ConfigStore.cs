using System.Text;
using GtpsGuard.Logging;

namespace GtpsGuard.Configuration;

public enum ConfigSource
{
    File,
    NewDefault,
    Restored,
    LastGoodCopy
}

public sealed record ConfigStartup(ConfigStore? Store, ConfigSource Source, IReadOnlyList<ConfigProblem> Problems);

public sealed class ConfigStore
{
    private readonly string _folder;
    private readonly string _lastGoodPath;
    private readonly Func<IReadOnlySet<int>> _readRdpPorts;
    private readonly Lock _reloadLock = new();
    private GuardConfig _current = new();
    private volatile bool _usesLastGoodCopy;

    private ConfigStore(string path, Func<IReadOnlySet<int>> readRdpPorts)
    {
        FilePath = path;
        _folder = Path.GetDirectoryName(path)!;
        _lastGoodPath = Path.ChangeExtension(path, ".lastgood" + Path.GetExtension(path));
        _readRdpPorts = readRdpPorts;
    }

    public string FilePath { get; }

    public GuardConfig Current => Volatile.Read(ref _current);

    public string LastGoodName => Path.GetFileName(_lastGoodPath);

    public bool UsesLastGoodCopy => _usesLastGoodCopy;

    public LogFileOptions LogFile => LogFileOptions.From(Current.Logging, _folder);

    public static ConfigStartup Open(string path, Func<IReadOnlySet<int>> readRdpPorts)
    {
        var store = new ConfigStore(path, readRdpPorts);
        var source = ConfigSource.File;

        if (!File.Exists(path) && !File.Exists(path + ".txt"))
        {
            source = File.Exists(store._lastGoodPath) ? ConfigSource.Restored : ConfigSource.NewDefault;
            var problem = TryWrite(path, store.WriteMissingFile);
            if (problem is not null && source == ConfigSource.NewDefault)
                return new ConfigStartup(null, source, [problem]);
        }

        var (result, json) = store.Load(path);
        if (result.Config is { } config)
        {
            store._current = config;
            return new ConfigStartup(
                store, source, [.. result.Problems, .. store.KeepCopy(json), .. store.CheckLogFolder(config)]);
        }

        if (store.Load(store._lastGoodPath).Result.Config is not { } lastGood)
            return new ConfigStartup(null, source, result.Problems);

        store._current = lastGood;
        store._usesLastGoodCopy = true;
        return new ConfigStartup(store, ConfigSource.LastGoodCopy, result.Problems);
    }

    public ConfigResult Reload()
    {
        lock (_reloadLock)
        {
            var (result, json) = Load(FilePath);

            // beda sama start: di sini typo langsung ditolak
            if (result.Config is not { } config || result.Problems.Count > 0)
                return result with { Config = null };

            var folderProblems = CheckLogFolder(config);
            if (folderProblems.Count > 0 && config.Logging.Directory != Current.Logging.Directory)
                return new ConfigResult(null, folderProblems);

            Volatile.Write(ref _current, config);
            _usesLastGoodCopy = false;
            return result with { Problems = [.. KeepCopy(json), .. folderProblems] };
        }
    }

    private (ConfigResult Result, string Json) Load(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            return (ConfigParser.Parse(json, _readRdpPorts()), json);
        }
        catch (Exception error)
        {
            return (new ConfigResult(null, [DescribeReadError(path, error)]), "");
        }
    }

    private static ConfigProblem DescribeReadError(string path, Exception error)
    {
        var name = Path.GetFileName(path);
        if (error is not (FileNotFoundException or DirectoryNotFoundException))
            return new ConfigProblem(name, $"tidak bisa dibaca: {Wording.Reason(error)}");

        return new ConfigProblem(name, File.Exists(path + ".txt")
            ? $"tidak ditemukan, yang ada {name}.txt. Tampilkan akhiran nama file di File Explorer, lalu hapus .txt-nya"
            : "file tidak ditemukan");
    }

    private IReadOnlyList<ConfigProblem> CheckLogFolder(GuardConfig config)
    {
        try
        {
            var folder = LogFileOptions.From(config.Logging, _folder).Folder;
            Directory.CreateDirectory(folder);
            using var probe = new FileStream(
                Path.Combine(folder, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1, FileOptions.DeleteOnClose);
            return [];
        }
        catch (Exception error)
        {
            return [new ConfigProblem("logging.directory", $"folder ini tidak bisa dipakai: {Wording.Reason(error)}")];
        }
    }

    private IReadOnlyList<ConfigProblem> KeepCopy(string json)
    {
        var problem = TryWrite(_lastGoodPath, () =>
        {
            var temporary = _lastGoodPath + ".tmp";
            using (var file = new FileStream(temporary, FileMode.Create))
            {
                file.Write(Encoding.UTF8.GetBytes(json));
                file.Flush(flushToDisk: true);
            }

            File.Move(temporary, _lastGoodPath, overwrite: true);
        });

        return problem is null ? [] : [problem];
    }

    private void WriteMissingFile()
    {
        if (File.Exists(_lastGoodPath))
        {
            File.Copy(_lastGoodPath, FilePath);
            return;
        }

        Directory.CreateDirectory(_folder);
        using var example = typeof(ConfigStore).Assembly.GetManifestResourceStream("config.example.json")!;
        using var file = new FileStream(FilePath, FileMode.CreateNew);
        example.CopyTo(file);
    }

    private static ConfigProblem? TryWrite(string path, Action write)
    {
        try
        {
            write();
            return null;
        }
        catch (Exception error)
        {
            return new ConfigProblem(Path.GetFileName(path), $"tidak bisa ditulis: {Wording.Reason(error)}");
        }
    }
}
