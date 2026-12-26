using GtpsGuard.Net;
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

    public MonitorConfig Monitor { get; init; } = new();

    public AttackDetectionConfig AttackDetection { get; init; } = new();

    public LoggingConfig Logging { get; init; } = new();
}

public sealed record GameConfig
{
    public IReadOnlyList<int> UdpPorts { get; init; } = [17091];
}

public sealed record WebConfig
{
    public IReadOnlyList<int> Ports { get; init; } = [80, 443];
}

public sealed record UdpFilterConfig
{
    public bool Enabled { get; init; } = true;

    public int PacketsPerSecondPerIp { get; init; } = 2_000;

    public int KilobytesPerSecondPerIp { get; init; } = 2_000;

    public int NewPlayersPerSecond { get; init; } = 30;

    public int NewPlayersPerSecondPerIp { get; init; } = 10;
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

public sealed record MonitorConfig
{
    public int StatusEverySeconds { get; init; } = 10;

    public int SummaryMinutes { get; init; } = 5;
}

public sealed record AttackDetectionConfig
{
    public UdpAttackConfig Udp { get; init; } = new();
}

public sealed record UdpAttackConfig
{
    public int PacketsPerSecond { get; init; } = 20_000;

    public int StartAfterSeconds { get; init; } = 5;

    public int StopAfterSeconds { get; init; } = 60;
}

public sealed record LoggingConfig
{
    public string Directory { get; init; } = "logs";

    public LogLevel Level { get; init; } = LogLevel.Information;

    public int MaxFileSizeMb { get; init; } = 20;

    public int MaxTotalSizeMb { get; init; } = 500;

    public int RetentionDays { get; init; } = 14;
}
