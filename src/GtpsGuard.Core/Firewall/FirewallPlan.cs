using GtpsGuard.Net;

namespace GtpsGuard.Firewall;

public static class FirewallPlan
{
    private const int AddressesPerRule = 1_000;

    public static IReadOnlyList<FirewallRule> Create(
        AddressSet blocked, IReadOnlyList<int> udpPorts, IReadOnlyList<int> tcpPorts, IReadOnlySet<int> rdpPorts) =>
    [
        .. RulesFor(FirewallProtocol.Udp, blocked, udpPorts, rdpPorts),
        .. RulesFor(FirewallProtocol.Tcp, blocked, tcpPorts, rdpPorts)
    ];

    private static IEnumerable<FirewallRule> RulesFor(
        FirewallProtocol protocol, AddressSet blocked, IReadOnlyList<int> ports, IReadOnlySet<int> rdpPorts)
    {
        var allowedPorts = string.Join(',', ports.Where(port => !rdpPorts.Contains(port)));
        if (allowedPorts.Length == 0)
            return [];

        return blocked.Ranges.Chunk(AddressesPerRule).Select((ranges, index) => new FirewallRule(
            $"{FirewallRule.Prefix}Ban_{protocol.ToString().ToUpperInvariant()}_{index + 1:00}",
            protocol, allowedPorts, string.Join(',', ranges)));
    }
}
