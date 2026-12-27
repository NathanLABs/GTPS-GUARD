using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GtpsGuard.Net;
using GtpsGuard.Storage;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Configuration;

public static partial class ConfigParser
{
    private const int MaxPorts = 16;
    private const int MaxAddresses = 5_000;
    private const int MaxPaths = 100;
    private const int MaxCertificates = 20;
    private const int MaxUserAgents = 200;
    private const int MaxProtectedAreas = 50;
    private const int MaxUsersPerArea = 50;
    private const int FewestRefusalsToBan = 30;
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
        ["monitor"] = GuardMode.Monitor,
        ["protect"] = GuardMode.Protect
    };

    private static readonly Dictionary<string, StorageKind> StorageKinds = new()
    {
        ["memory"] = StorageKind.Memory,
        ["redis"] = StorageKind.Redis,
        ["memcached"] = StorageKind.Memcached
    };

    private static readonly Dictionary<string, CompressionKind> CompressionKinds = new()
    {
        ["none"] = CompressionKind.None,
        ["lzw"] = CompressionKind.Lzw,
        ["brotli"] = CompressionKind.Brotli,
        ["zstd"] = CompressionKind.Zstd,
        ["zlib"] = CompressionKind.Zlib,
        ["gzip"] = CompressionKind.GZip,
        ["snappy"] = CompressionKind.Snappy
    };

    private static readonly Dictionary<string, AttackSetting> AttackSettings = new()
    {
        ["auto"] = AttackSetting.Auto,
        ["on"] = AttackSetting.On,
        ["off"] = AttackSetting.Off
    };

    private static readonly Dictionary<string, RangeAction> RangeActions = new()
    {
        ["allow"] = RangeAction.Allow,
        ["limit"] = RangeAction.Limit,
        ["block"] = RangeAction.Block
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
            Mode = root.Choice("mode", defaults.Mode, Modes),
            Game = root.Section("game", game => new GameConfig
            {
                UdpPorts = game.Ports("udpPorts", defaults.Game.UdpPorts, MaxPorts, rdpPorts),
                Slots = game.Integer("slots", defaults.Game.Slots, 20, 4095)
            }),
            Web = root.Section("web", web => ReadWeb(web, defaults.Web, rdpPorts)),
            UdpFilter = root.Section("udpFilter", filter => ReadUdpFilter(filter, defaults.UdpFilter)),
            Access = root.Section("access", access => new AccessConfig
            {
                Whitelist = access.Addresses("whitelist", MaxAddresses, isBlocking: false),
                Blacklist = access.Addresses("blacklist", MaxAddresses, isBlocking: true)
            }),
            Ban = root.Section("ban", ban => new BanConfig
            {
                Minutes = ban.RisingIntegers("minutes", defaults.Ban.Minutes, MaxBanSteps, MaxBanMinutes),
                ForgetAfterHours = ban.Integer("forgetAfterHours", defaults.Ban.ForgetAfterHours, 1, 720)
            }),
            Storage = root.Section("storage", storage => ReadStorage(storage, defaults.Storage)),
            Discord = root.Section("discord", discord => new DiscordConfig
            {
                ServerName = discord.Text("serverName", defaults.Discord.ServerName, maxLength: 60),
                PauseMinutes = discord.Integer("pauseMinutes", defaults.Discord.PauseMinutes, 1, 1440)
            }),
            Monitor = root.Section("monitor", monitor => new MonitorConfig
            {
                StatusEverySeconds = monitor.Integer("statusEverySeconds", defaults.Monitor.StatusEverySeconds, 0, 3600),
                SummaryMinutes = monitor.Integer("summaryMinutes", defaults.Monitor.SummaryMinutes, 1, 1440)
            }),
            AttackDetection = root.Section("attackDetection", detection => new AttackDetectionConfig
            {
                Udp = detection.Section("udp", udp => ReadUdpAttack(udp, defaults.AttackDetection.Udp)),
                Web = detection.Section("web", web => ReadWebAttack(web, defaults.AttackDetection.Web))
            }),
            Logging = root.Section("logging", logging => ReadLogging(logging, defaults.Logging))
        };
    }

    private static StorageConfig ReadStorage(ConfigSection storage, StorageConfig defaults)
    {
        var (host, port) = storage.HostAndPort("server", (defaults.Host, defaults.Port));
        return new StorageConfig
        {
            Type = storage.Choice("type", defaults.Type, StorageKinds),
            Host = host,
            Port = port,
            Tls = storage.Boolean("tls", defaults.Tls),
            User = storage.Name("user", defaults.User, minLength: 0),
            Database = storage.Integer("database", defaults.Database, 0, 1_000),
            Prefix = storage.Name("prefix", defaults.Prefix, minLength: 1),
            Compression = storage.Choice("compression", defaults.Compression, CompressionKinds),
            SyncSeconds = storage.Integer("syncSeconds", defaults.SyncSeconds, 5, 3_600)
        };
    }

    private static WebConfig ReadWeb(ConfigSection web, WebConfig defaults, IReadOnlySet<int> rdpPorts)
    {
        var userAgents = web.Section("userAgents", agents => (
            Allowed: agents.UserAgents("whitelist", MaxUserAgents), Blocked: agents.UserAgents("blacklist", MaxUserAgents)));
        var config = new WebConfig
        {
            Enabled = web.Boolean("enabled", defaults.Enabled),
            ListenAddress = web.OwnAddress("listenAddress"),
            HttpPorts = web.Ports("httpPorts", defaults.HttpPorts, MaxPorts, rdpPorts, minCount: 0),
            HttpsPorts = web.Ports("httpsPorts", defaults.HttpsPorts, MaxPorts, rdpPorts, minCount: 0),
            Upstream = web.ServerUrl("upstream", defaults.Upstream),
            Certificates = web.FileNames("certificates", MaxCertificates),
            TrustedProxies = AddressSet.From(web.Addresses("trustedProxies", MaxAddresses, isBlocking: false)),
            LoginPaths = web.Paths("loginPaths", defaults.LoginPaths, MaxPaths),
            AssetPaths = web.Paths("assetPaths", defaults.AssetPaths, MaxPaths),
            UnderAttack = web.Section("underAttack", attack => new UnderAttackConfig
            {
                Mode = attack.Choice("mode", defaults.UnderAttack.Mode, AttackSettings),
                Difficulty = attack.Integer("difficulty", defaults.UnderAttack.Difficulty, 10, 24),
                PassMinutes = attack.Integer("passMinutes", defaults.UnderAttack.PassMinutes, 5, 1440),
                LogSolved = attack.Boolean("logSolved", defaults.UnderAttack.LogSolved),
                LogFailed = attack.Boolean("logFailed", defaults.UnderAttack.LogFailed)
            }),
            AllowedUserAgents = userAgents.Allowed,
            BlockedUserAgents = userAgents.Blocked,
            Range = web.Section("range", range => new RangeRules(
                range.Choice("default", RangeAction.Limit, RangeActions), range.PathChoices("paths", MaxPaths, RangeActions))),
            ProtectedAreas = web.List("protectedAreas", MaxProtectedAreas, area => new ProtectedArea(
                new PathList([area.Path("path")]), area.Users("users", MaxUsersPerArea))),
            Limits = web.Section("limits", limits => ReadWebLimits(limits, defaults.Limits)),
            Timeouts = web.Section("timeouts", timeouts => new WebTimeoutsConfig
            {
                HeadersSeconds = timeouts.Integer("headersSeconds", defaults.Timeouts.HeadersSeconds, 2, 60),
                IdleSeconds = timeouts.Integer("idleSeconds", defaults.Timeouts.IdleSeconds, 2, 300),
                UpstreamSeconds = timeouts.Integer("upstreamSeconds", defaults.Timeouts.UpstreamSeconds, 5, 600),
                SlowestBytesPerSecond = timeouts.Integer(
                    "slowestBytesPerSecond", defaults.Timeouts.SlowestBytesPerSecond, 1, 100_000)
            })
        };

        if (config.HttpPorts.Intersect(config.HttpsPorts).ToList() is [var both, ..])
            web.Reject("httpsPorts", $"port {both} sudah ada di httpPorts");

        if (rdpPorts.Contains(config.Upstream.Port))
            web.Reject("upstream", $"port {config.Upstream.Port} dipakai Remote Desktop (RDP)");
        else if (config.Ports.Contains(config.Upstream.Port) && PointsToItself(config))
            web.Reject("upstream", $"port {config.Upstream.Port} itu port GTPS-GUARD sendiri, isi dengan port web server GTPS yang baru");

        if (!config.Enabled)
            return config;

        if (config.Ports.Count == 0)
            web.Reject("httpPorts", "isi minimal satu port di httpPorts atau httpsPorts");
        else if (config.HttpsPorts.Count > 0 && config.Certificates.Count == 0)
            web.Reject("certificates", "port HTTPS butuh file .pfx, contoh [\"sertifikat.pfx\"]. Kalau tidak pakai HTTPS, isi httpsPorts dengan []");
        return config;
    }

    // kalau cuma pasang di IP publik, web server game boleh tetap di port yang sama
    private static bool PointsToItself(WebConfig web) =>
        web.ListenAddress is { } address ? address.ToString() == web.Upstream.IdnHost : web.Upstream.IsLoopback;

    private static WebLimitsConfig ReadWebLimits(ConfigSection limits, WebLimitsConfig defaults)
    {
        const int most = 100_000;
        var config = new WebLimitsConfig
        {
            RequestsPerSecondPerIp = limits.Integer("requestsPerSecondPerIp", defaults.RequestsPerSecondPerIp, 1, most),
            LoginsPerSecondPerIp = limits.Integer("loginsPerSecondPerIp", defaults.LoginsPerSecondPerIp, 1, most),
            AssetsPerSecondPerIp = limits.Integer("assetsPerSecondPerIp", defaults.AssetsPerSecondPerIp, 1, most),
            NewConnectionsPerSecondPerIp = limits.Integer(
                "newConnectionsPerSecondPerIp", defaults.NewConnectionsPerSecondPerIp, 1, most),
            ConnectionsPerIp = limits.Integer("connectionsPerIp", defaults.ConnectionsPerIp, 10, most),
            Connections = limits.Integer("connections", defaults.Connections, 100, 60_000),
            UpstreamRequests = limits.Integer("upstreamRequests", defaults.UpstreamRequests, 4, 10_000),
            BodyKilobytes = limits.Integer("bodyKilobytes", defaults.BodyKilobytes, 16, 102_400),
            RefusedPerMinuteToBan = limits.Integer("refusedPerMinuteToBan", defaults.RefusedPerMinuteToBan, 0, most)
        };

        if (config.RefusedPerMinuteToBan is > 0 and < FewestRefusalsToBan)
            limits.Reject("refusedPerMinuteToBan", $"minimal {FewestRefusalsToBan}, atau 0 untuk mematikan ban otomatis");
        return config;
    }

    private static UdpFilterConfig ReadUdpFilter(ConfigSection filter, UdpFilterConfig defaults) => new()
    {
        Enabled = filter.Boolean("enabled", defaults.Enabled),
        PacketsPerSecondPerIp = filter.Integer("packetsPerSecondPerIp", defaults.PacketsPerSecondPerIp, 100, 1_000_000),
        KilobytesPerSecondPerIp = filter.Integer("kilobytesPerSecondPerIp", defaults.KilobytesPerSecondPerIp, 50, 1_000_000),
        ConnectionsPerIp = filter.Integer("connectionsPerIp", defaults.ConnectionsPerIp, 3, 4095)
    };

    private static UdpAttackConfig ReadUdpAttack(ConfigSection udp, UdpAttackConfig defaults) => new()
    {
        PacketsPerSecond = udp.Integer("packetsPerSecond", defaults.PacketsPerSecond, 100, 10_000_000),
        StartAfterSeconds = udp.Integer("startAfterSeconds", defaults.StartAfterSeconds, 1, 300),
        StopAfterSeconds = udp.Integer("stopAfterSeconds", defaults.StopAfterSeconds, 5, 3600)
    };

    private static WebAttackConfig ReadWebAttack(ConfigSection web, WebAttackConfig defaults) => new()
    {
        RequestsPerSecond = web.Integer("requestsPerSecond", defaults.RequestsPerSecond, 10, 1_000_000),
        StartAfterSeconds = web.Integer("startAfterSeconds", defaults.StartAfterSeconds, 1, 300),
        StopAfterSeconds = web.Integer("stopAfterSeconds", defaults.StopAfterSeconds, 5, 3600)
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
