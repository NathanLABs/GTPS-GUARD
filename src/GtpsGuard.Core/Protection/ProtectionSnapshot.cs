using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Firewall;

namespace GtpsGuard.Protection;

public sealed record ProtectionSnapshot(
    GuardMode Mode, TimeSpan? ConfirmTimeLeft, FilterStatus Filter, FilterCounts Counts, double DroppedPerSecond,
    TimeSpan QueueDelay, int? Players, IReadOnlyList<TopSource> Loudest, int Bans, FirewallStatus Firewall);
