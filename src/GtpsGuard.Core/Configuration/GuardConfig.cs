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

    public MonitorConfig Monitor { get; init; } = new();

    public AttackDetectionConfig AttackDetection { get; init; } = new();

    public LoggingConfig Logging { get; init; } = new();
}

public sealed record GameConfig
{
    public IReadOnlyList<int> UdpPorts { get; init; } = [17091];
}

public sealed record MonitorConfig
{
    /// <summary>Jeda antar baris status di console. 0 berarti dimatikan.</summary>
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
