using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Firewall;
using GtpsGuard.Web;

namespace GtpsGuard.Protection;

public sealed record ProtectionSnapshot(
    GuardMode Mode, TimeSpan? ConfirmTimeLeft, FilterStatus Filter, FilterCounts Counts, double DroppedPerSecond,
    TimeSpan QueueDelay, int? Players, IReadOnlyList<TopSource> Loudest, int Bans, FirewallStatus Firewall)
{
    public WebSnapshot Web { get; init; } = WebSnapshot.None;
}
