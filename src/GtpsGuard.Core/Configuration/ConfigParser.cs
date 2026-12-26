using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Configuration;

public static partial class ConfigParser
{
    private const int MaxPorts = 16;
    private const int MaxAddresses = 5_000;
    private const int MaxBanSteps = 10;
    private const int MaxBanMinutes = 30 * 24 * 60;

    private const string BackslashHint =
        @"garis miring terbalik harus ditulis dua kali, contoh ""C:\\logs"". Bisa juga memakai ""C:/logs""";

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly Dictionary<string, GuardMode> Modes = new()
    {
        ["monitor"] = GuardMode.Monitor
    };

    private static readonly Dictionary<string, LogLevel> LogLevels = new()
    {
        ["debug"] = LogLevel.Debug,
        ["info"] = LogLevel.Information,
        ["warning"] = LogLevel.Warning
    };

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
            try
            {
                var config = Read(root, rdpPorts);
                root.RejectUnknownKeys();
                return new ConfigResult(problems.All(p => p.IsUnknownKey) ? config : null, problems);
            }
            catch (InvalidOperationException)
            {
                // teks kayak "D:\udada" kebaca sebagai kode huruf yang rusak
                return new ConfigResult(null, [new ConfigProblem("isi file", BackslashHint)]);
            }
        }
    }

    private static GuardConfig Read(ConfigSection root, IReadOnlySet<int> rdpPorts)
    {
        var defaults = new GuardConfig();

        return new GuardConfig
        {
            Mode = root.Choice("mode", defaults.Mode, Modes, "Mode protect belum tersedia di versi ini"),
            Game = root.Section("game", game => new GameConfig
            {
                UdpPorts = game.Ports("udpPorts", defaults.Game.UdpPorts, MaxPorts, rdpPorts)
            }),
            Web = root.Section("web", web => new WebConfig
            {
                Ports = web.Ports("ports", defaults.Web.Ports, MaxPorts, rdpPorts)
            }),
            UdpFilter = root.Section("udpFilter", filter => ReadUdpFilter(filter, defaults.UdpFilter)),
            Access = root.Section("access", access => new AccessConfig
            {
                Whitelist = access.Addresses("whitelist", MaxAddresses),
                Blacklist = access.Addresses("blacklist", MaxAddresses)
            }),
            Ban = root.Section("ban", ban => new BanConfig
            {
                Minutes = ban.RisingIntegers("minutes", defaults.Ban.Minutes, MaxBanSteps, MaxBanMinutes),
                ForgetAfterHours = ban.Integer("forgetAfterHours", defaults.Ban.ForgetAfterHours, 1, 720)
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

    private static UdpFilterConfig ReadUdpFilter(ConfigSection filter, UdpFilterConfig defaults) => new()
    {
        Enabled = filter.Boolean("enabled", defaults.Enabled),
        PacketsPerSecondPerIp = filter.Integer("packetsPerSecondPerIp", defaults.PacketsPerSecondPerIp, 100, 1_000_000),
        KilobytesPerSecondPerIp = filter.Integer("kilobytesPerSecondPerIp", defaults.KilobytesPerSecondPerIp, 50, 1_000_000),
        NewPlayersPerSecond = filter.Integer("newPlayersPerSecond", defaults.NewPlayersPerSecond, 5, 10_000),
        NewPlayersPerSecondPerIp = filter.Integer("newPlayersPerSecondPerIp", defaults.NewPlayersPerSecondPerIp, 1, 1_000)
    };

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

        if (config.MaxTotalSizeMb < config.MaxFileSizeMb * 2)
            logging.Reject("maxTotalSizeMb", $"minimal 2 kali maxFileSizeMb, jadi paling kecil {config.MaxFileSizeMb * 2}");

        return config;
    }

    private static ConfigProblem DescribeSyntaxError(JsonException error, string json)
    {
        var lineIndex = (int)(error.LineNumber ?? 0);
        var line = json.Split('\n').ElementAtOrDefault(lineIndex)?.TrimEnd('\r') ?? "";
        var column = CharacterIndex(line, (int)(error.BytePositionInLine ?? 0));

        return new ConfigProblem($"baris {lineIndex + 1}, kolom {column + 1}", ExplainSyntaxError(line, column));
    }

    private static int CharacterIndex(string line, int bytePosition)
    {
        var bytes = Encoding.UTF8.GetBytes(line);
        return Encoding.UTF8.GetCharCount(bytes, 0, Math.Clamp(bytePosition, 0, bytes.Length));
    }

    private static string ExplainSyntaxError(string line, int column)
    {
        // yang dobel sudah benar, cari yang sendirian aja
        var singles = line.Replace(@"\\", "  ");
        var start = Math.Max(0, column - 6);
        if (singles.IndexOf('\\', start, Math.Min(line.Length, column + 1) - start) >= 0)
            return BackslashHint;

        return DottedNumber().Match(line) is { Success: true } number
            ? $"tulis angkanya tanpa titik: {number.Value.Replace(".", "")}"
            : "tulisan JSON salah. Periksa koma, tanda kutip, dan kurung di baris ini dan baris sebelumnya";
    }

    [GeneratedRegex(@"[0-9]{1,3}(\.[0-9]{3}){2,}")]
    private static partial Regex DottedNumber();
}
