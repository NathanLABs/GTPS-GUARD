namespace GtpsGuard.Firewall;

public sealed record FirewallStatus(int Rules, bool IsEffective, string Problem = "");
