using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Configuration;

public static class ConfigParser
{
    private const int MaxGamePorts = 16;

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly Dictionary<string, GuardMode> Modes = new()
    {
        ["monitor"] = GuardMode.Monitor,
        ["protect"] = GuardMode.Protect
    };

    private static readonly Dictionary<string, LogLevel> LogLevels = new()
    {
        ["debug"] = LogLevel.Debug,
        ["info"] = LogLevel.Information,
        ["warning"] = LogLevel.Warning,
        ["error"] = LogLevel.Error
    };

    /// <param name="json">Isi config.json. Komentar dan koma di akhir daftar diperbolehkan.</param>
    /// <param name="rdpPorts">Port Remote Desktop yang tidak boleh dipakai sebagai port yang disaring.</param>
    public static ConfigResult Parse(string json, IReadOnlySet<int> rdpPorts)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, JsonOptions);
        }
        catch (JsonException error)
        {
            return new ConfigResult(null, [DescribeSyntaxError(error, json)]);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return new ConfigResult(null, [new ConfigProblem("baris 1", "isi file harus diawali { dan diakhiri }")]);

            var problems = new List<ConfigProblem>();
            var root = new ConfigSection(document.RootElement, "", problems);
            var config = Read(root, rdpPorts);
            root.RejectUnknownKeys();

            return new ConfigResult(problems.All(p => p.IsUnknownKey) ? config : null, problems);
        }
    }

    private static GuardConfig Read(ConfigSection root, IReadOnlySet<int> rdpPorts)
    {
        var defaults = new GuardConfig();

        return new GuardConfig
        {
            Mode = ReadMode(root, defaults.Mode),
            Game = root.Section("game", game => new GameConfig
            {
                UdpPorts = game.Ports("udpPorts", defaults.Game.UdpPorts, MaxGamePorts, rdpPorts)
            }),
            Monitor = root.Section("monitor", monitor => new MonitorConfig
            {
                StatusEverySeconds = monitor.Integer("statusEverySeconds", defaults.Monitor.StatusEverySeconds, 0, 3600),
                SummaryMinutes = monitor.Integer("summaryMinutes", defaults.Monitor.SummaryMinutes, 1, 1440)
            }),
            AttackDetection = root.Section("attackDetection", detection => new AttackDetectionConfig
            {
                Udp = detection.Section("udp", udp => ReadUdpAttack(udp, defaults.AttackDetection.Udp))
            }),
            Logging = root.Section("logging", logging => ReadLogging(logging, defaults.Logging))
        };
    }

    private static GuardMode ReadMode(ConfigSection root, GuardMode fallback)
    {
        var mode = root.Choice("mode", fallback, Modes);
        if (mode == GuardMode.Protect)
            root.Reject("mode", "\"protect\" belum tersedia karena versi ini belum bisa memblokir. Pakai \"monitor\"");

        return mode;
    }

    private static UdpAttackConfig ReadUdpAttack(ConfigSection udp, UdpAttackConfig defaults) => new()
    {
        PacketsPerSecond = udp.Integer("packetsPerSecond", defaults.PacketsPerSecond, 100, 10_000_000),
        StartAfterSeconds = udp.Integer("startAfterSeconds", defaults.StartAfterSeconds, 1, 300),
        StopAfterSeconds = udp.Integer("stopAfterSeconds", defaults.StopAfterSeconds, 5, 3600)
    };

    private static LoggingConfig ReadLogging(ConfigSection logging, LoggingConfig defaults)
    {
        var config = new LoggingConfig
        {
            Directory = logging.Directory("directory", defaults.Directory),
            Level = logging.Choice("level", defaults.Level, LogLevels),
            MaxFileSizeMb = logging.Integer("maxFileSizeMb", defaults.MaxFileSizeMb, 1, 500),
            MaxTotalSizeMb = logging.Integer("maxTotalSizeMb", defaults.MaxTotalSizeMb, 20, 100_000),
            RetentionDays = logging.Integer("retentionDays", defaults.RetentionDays, 1, 365)
        };

        if (config.MaxTotalSizeMb < config.MaxFileSizeMb)
            logging.Reject("maxTotalSizeMb", $"tidak boleh lebih kecil dari maxFileSizeMb ({config.MaxFileSizeMb})");

        return config;
    }

    private static ConfigProblem DescribeSyntaxError(JsonException error, string json)
    {
        var lineIndex = (int)(error.LineNumber ?? 0);
        var line = json.Split('\n').ElementAtOrDefault(lineIndex)?.TrimEnd('\r') ?? "";
        var column = CharacterIndex(line, (int)(error.BytePositionInLine ?? 0));

        var message = HasBackslashNear(line, column)
            ? @"garis miring terbalik harus ditulis dua kali, contoh ""C:\\logs"". Bisa juga memakai ""C:/logs"""
            : "tulisan JSON salah. Periksa koma, tanda kutip, dan kurung di baris ini dan baris sebelumnya";

        return new ConfigProblem($"baris {lineIndex + 1}, kolom {column + 1}", message);
    }

    // JsonException menghitung posisi dalam byte, sedangkan editor menghitung per huruf.
    private static int CharacterIndex(string line, int bytePosition)
    {
        var bytes = Encoding.UTF8.GetBytes(line);
        return Encoding.UTF8.GetCharCount(bytes, 0, Math.Clamp(bytePosition, 0, bytes.Length));
    }

    private static bool HasBackslashNear(string line, int column) =>
        line.ElementAtOrDefault(column) == '\\' || line.ElementAtOrDefault(column - 1) == '\\';
}
