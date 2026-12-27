using GtpsGuard.Net;

namespace GtpsGuard.Firewall;

public static class FirewallPlan
{
    public const string AllowWebName = FirewallRule.Prefix + "Allow_Web";
    public const string CloseUpstreamName = FirewallRule.Prefix + "Block_Upstream";

    private const int AddressesPerRule = 1_000;

    public static IReadOnlyList<FirewallRule> Create(
        AddressSet blocked, IReadOnlyList<int> udpPorts, IReadOnlyList<int> tcpPorts, IReadOnlySet<int> rdpPorts,
        AddressSet? blockedFromWeb = null) =>
    [
        .. RulesFor(FirewallProtocol.Udp, blocked, udpPorts, rdpPorts),
        .. RulesFor(FirewallProtocol.Tcp, blockedFromWeb ?? blocked, tcpPorts, rdpPorts)
    ];

    // tanpa ini port 80/443 biasanya masih ditutup buat program baru
    public static IReadOnlyList<FirewallRule> AllowWeb(string program, IReadOnlyList<int> ports, IReadOnlySet<int> rdpPorts) =>
        JoinPorts(ports, rdpPorts) is { Length: > 0 } allowed ? [FirewallRule.Allow(AllowWebName, program, allowed)] : [];

    public static IReadOnlyList<FirewallRule> CloseUpstream(int port, IReadOnlyList<int> webPorts, IReadOnlySet<int> rdpPorts) =>
        webPorts.Contains(port) || rdpPorts.Contains(port) ? [] : [FirewallRule.CloseToOutsiders(CloseUpstreamName, port)];

    private static IEnumerable<FirewallRule> RulesFor(
        FirewallProtocol protocol, AddressSet blocked, IReadOnlyList<int> ports, IReadOnlySet<int> rdpPorts)
    {
        var allowedPorts = JoinPorts(ports, rdpPorts);
        if (allowedPorts.Length == 0)
            return [];

        return blocked.Ranges.Chunk(AddressesPerRule).Select((ranges, index) => new FirewallRule(
            $"{FirewallRule.Prefix}Ban_{protocol.ToString().ToUpperInvariant()}_{index + 1:00}",
            protocol, allowedPorts, string.Join(',', ranges)));
    }

    private static string JoinPorts(IReadOnlyList<int> ports, IReadOnlySet<int> rdpPorts) =>
        string.Join(',', ports.Where(port => !rdpPorts.Contains(port)));
}
