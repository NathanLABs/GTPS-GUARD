using GtpsGuard.Configuration;
using GtpsGuard.Net;

namespace GtpsGuard.Filtering;

public sealed record FilterRules(
    AddressSet Allowed, AddressSet Blocked, SourceLimits Limits, int ConnectionsPerIp, int Slots)
{
    private const int NewConnectionsPerSecondPerIp = 10;

    public static FilterRules From(GuardConfig config, AddressSet allowed, AddressSet blocked) => new(
        allowed,
        blocked,
        new SourceLimits(
            config.UdpFilter.PacketsPerSecondPerIp,
            config.UdpFilter.KilobytesPerSecondPerIp * 1024.0,
            NewConnectionsPerSecondPerIp),
        config.UdpFilter.ConnectionsPerIp,
        config.Game.Slots);
}
