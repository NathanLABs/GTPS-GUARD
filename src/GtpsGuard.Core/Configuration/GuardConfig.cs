using System.Net;
using GtpsGuard.Monitoring;
using GtpsGuard.Net;
using GtpsGuard.Storage;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Configuration;

public enum GuardMode
{
    Monitor,
    Protect
}

public sealed record GuardConfig
{
    public GuardMode Mode { get; init; } = GuardMode.Monitor;

    public GameConfig Game { get; init; } = new();

    public WebConfig Web { get; init; } = new();

    public UdpFilterConfig UdpFilter { get; init; } = new();

    public AccessConfig Access { get; init; } = new();

    public BanConfig Ban { get; init; } = new();

    public StorageConfig Storage { get; init; } = new();

    public DiscordConfig Discord { get; init; } = new();

    public MonitorConfig Monitor { get; init; } = new();

    public AttackDetectionConfig AttackDetection { get; init; } = new();

    public LoggingConfig Logging { get; init; } = new();
}

public sealed record GameConfig
{
    public IReadOnlyList<int> UdpPorts { get; init; } = [17091];

    public int Slots { get; init; } = 128;
}

public sealed record WebConfig
{
    public bool Enabled { get; init; }

    // null = semua alamat di server ini
    public IPAddress? ListenAddress { get; init; }

    public IReadOnlyList<int> HttpPorts { get; init; } = [80];

    public IReadOnlyList<int> HttpsPorts { get; init; } = [443];

    public Uri Upstream { get; init; } = new("https://127.0.0.1:8444");

    public IReadOnlyList<string> Certificates { get; init; } = [];

    public AddressSet TrustedProxies { get; init; } = AddressSet.Empty;

    public PathList LoginPaths { get; init; } = new(["/growtopia/server_data.php", "/player/"]);

    public PathList AssetPaths { get; init; } = new(["/cache/", "/growtopia/cache/"]);

    public UnderAttackConfig UnderAttack { get; init; } = new();

    public UserAgentList AllowedUserAgents { get; init; } = new([]);

    public UserAgentList BlockedUserAgents { get; init; } = new([]);

    public RangeRules Range { get; init; } = new(RangeAction.Limit, new Dictionary<string, RangeAction>());

    public IReadOnlyList<ProtectedArea> ProtectedAreas { get; init; } = [];

    public WebLimitsConfig Limits { get; init; } = new();

    public WebTimeoutsConfig Timeouts { get; init; } = new();

    public IReadOnlyList<int> Ports => [.. HttpPorts, .. HttpsPorts];
}

public sealed record UnderAttackConfig
{
    public AttackSetting Mode { get; init; } = AttackSetting.Auto;

    public int Difficulty { get; init; } = 18;

    public int PassMinutes { get; init; } = 60;

    public bool LogSolved { get; init; } = true;

    public bool LogFailed { get; init; } = true;
}

public sealed record ProtectedArea(PathList Path, IReadOnlyDictionary<string, string> Users);

public sealed record WebLimitsConfig
{
    public int RequestsPerSecondPerIp { get; init; } = 30;

    public int LoginsPerSecondPerIp { get; init; } = 30;

    public int AssetsPerSecondPerIp { get; init; } = 300;

    public int NewConnectionsPerSecondPerIp { get; init; } = 50;

    public int ConnectionsPerIp { get; init; } = 200;

    public int Connections { get; init; } = 4_000;

    public int UpstreamRequests { get; init; } = 100;

    public int BodyKilobytes { get; init; } = 1_024;

    public int RefusedPerMinuteToBan { get; init; } = 600;
}

public sealed record WebTimeoutsConfig
{
    public int HeadersSeconds { get; init; } = 10;

    public int IdleSeconds { get; init; } = 15;

    public int UpstreamSeconds { get; init; } = 30;

    public int SlowestBytesPerSecond { get; init; } = 240;
}

public sealed record UdpFilterConfig
{
    public bool Enabled { get; init; } = true;

    public int PacketsPerSecondPerIp { get; init; } = 2_000;

    public int KilobytesPerSecondPerIp { get; init; } = 2_000;

    public int ConnectionsPerIp { get; init; } = 30;
}

public sealed record AccessConfig
{
    public IReadOnlyList<AddressRange> Whitelist { get; init; } = [];

    public IReadOnlyList<AddressRange> Blacklist { get; init; } = [];
}

public sealed record BanConfig
{
    public IReadOnlyList<int> Minutes { get; init; } = [10, 60, 1440];

    public int ForgetAfterHours { get; init; } = 24;
}

public enum StorageKind
{
    Memory,
    Redis,
    Memcached
}

public sealed record StorageConfig
{
    public StorageKind Type { get; init; } = StorageKind.Memory;

    public string Host { get; init; } = "127.0.0.1";

    public int Port { get; init; } = 6379;

    public bool Tls { get; init; }

    public string User { get; init; } = "";

    public int Database { get; init; }

    public string Prefix { get; init; } = "gtpsguard";

    public CompressionKind Compression { get; init; } = CompressionKind.None;

    public int SyncSeconds { get; init; } = 15;

    public string Address => Host.Contains(':') ? $"[{Host}]:{Port}" : $"{Host}:{Port}";
}

public sealed record DiscordConfig
{
    public string ServerName { get; init; } = "";

    public int PauseMinutes { get; init; } = 5;
}

public sealed record MonitorConfig
{
    public int StatusEverySeconds { get; init; } = 10;

    public int SummaryMinutes { get; init; } = 5;
}

public sealed record AttackDetectionConfig
{
    public UdpAttackConfig Udp { get; init; } = new();

    public WebAttackConfig Web { get; init; } = new();
}

public sealed record UdpAttackConfig
{
    public int PacketsPerSecond { get; init; } = 20_000;

    public int StartAfterSeconds { get; init; } = 5;

    public int StopAfterSeconds { get; init; } = 60;

    public AttackLimits Limits => new(PacketsPerSecond, StartAfterSeconds, StopAfterSeconds);
}

public sealed record WebAttackConfig
{
    public int RequestsPerSecond { get; init; } = 200;

    public int StartAfterSeconds { get; init; } = 5;

    public int StopAfterSeconds { get; init; } = 120;

    public AttackLimits Limits => new(RequestsPerSecond, StartAfterSeconds, StopAfterSeconds);
}

public sealed record LoggingConfig
{
    public string Directory { get; init; } = "logs";

    public LogLevel Level { get; init; } = LogLevel.Information;

    public int MaxFileSizeMb { get; init; } = 20;

    public int MaxTotalSizeMb { get; init; } = 500;

    public int RetentionDays { get; init; } = 14;
}
