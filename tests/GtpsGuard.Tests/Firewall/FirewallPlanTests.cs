using GtpsGuard.Firewall;
using GtpsGuard.Net;

namespace GtpsGuard.Tests.Firewall;

public class FirewallPlanTests
{
    private static readonly HashSet<int> RdpPorts = [3389, 50123];

    [Fact]
    public void Nobody_blocked_means_no_rules_at_all()
    {
        Assert.Empty(FirewallPlan.Create(AddressSet.Empty, [17091], [80, 443], RdpPorts));
    }

    [Fact]
    public void Blocked_address_is_kept_out_of_the_game_and_the_web_only()
    {
        var rules = FirewallPlan.Create(Set("203.0.113.7"), [17091, 17092], [80, 443], RdpPorts);

        Assert.Equal(
            [
                new FirewallRule("GTPSGuard_Ban_UDP_01", FirewallProtocol.Udp, "17091,17092", "203.0.113.7"),
                new FirewallRule("GTPSGuard_Ban_TCP_01", FirewallProtocol.Tcp, "80,443", "203.0.113.7")
            ],
            rules);
    }

    [Fact]
    public void Networks_and_ranges_are_written_the_way_windows_reads_them()
    {
        var blocked = Set("203.0.113.0/24", "2001:db8::/32", "192.0.2.0/29").Except(Set("192.0.2.0"));

        var rule = FirewallPlan.Create(blocked, [17091], [], RdpPorts)[0];

        Assert.Equal("192.0.2.1-192.0.2.7,203.0.113.0/24,2001:db8::/32", rule.RemoteAddresses);
    }

    [Fact]
    public void Long_list_is_split_over_a_few_rules_without_losing_anyone()
    {
        var blocked = AddressSet.From(Enumerable.Range(0, 2_500).Select(i =>
        {
            var address = new ClientAddress(Address("10.0.0.0").Value + (UInt128)(i * 2));
            return new AddressRange(address, address);
        }));

        var rules = FirewallPlan.Create(blocked, [17091], [443], RdpPorts);

        Assert.Equal(6, rules.Count);
        Assert.Equal(rules.Count, rules.Select(r => r.Name).Distinct().Count());
        Assert.All(rules, rule => Assert.InRange(rule.RemoteAddresses.Split(',').Length, 1, 1_000));
        Assert.Equal(
            blocked.Ranges.Select(r => r.ToString()),
            rules.Where(r => r.Protocol == FirewallProtocol.Udp).SelectMany(r => r.RemoteAddresses.Split(',')));
    }

    [Fact]
    public void Remote_desktop_port_never_ends_up_in_a_rule()
    {
        var rules = FirewallPlan.Create(Set("203.0.113.7"), [17091, 50123], [3389], RdpPorts);

        Assert.Equal("17091", Assert.Single(rules).LocalPorts);
    }

    [Fact]
    public void Ban_for_the_web_only_does_not_reach_the_game()
    {
        var rules = FirewallPlan.Create(Set("203.0.113.7"), [17091], [443], RdpPorts, Set("203.0.113.7", "198.51.100.1"));

        Assert.Equal("203.0.113.7", rules.Single(r => r.Protocol == FirewallProtocol.Udp).RemoteAddresses);
        Assert.Equal("198.51.100.1,203.0.113.7", rules.Single(r => r.Protocol == FirewallProtocol.Tcp).RemoteAddresses);
    }

    [Fact]
    public void Only_our_own_program_gets_the_web_ports_and_never_a_remote_desktop_port()
    {
        var rule = Assert.Single(FirewallPlan.AllowWeb(@"C:\GTPS-GUARD\GTPS-GUARD.exe", [80, 3389, 443], RdpPorts));

        Assert.Equal((@"C:\GTPS-GUARD\GTPS-GUARD.exe", "80,443"), (rule.AllowedProgram, rule.LocalPorts));
        Assert.Empty(FirewallPlan.AllowWeb(@"C:\GTPS-GUARD\GTPS-GUARD.exe", [3389], RdpPorts));
        Assert.Throws<ArgumentException>(() => FirewallPlan.AllowWeb("GTPS-GUARD.exe", [80], RdpPorts));
    }

    [Fact]
    public void Real_web_server_is_closed_unless_it_shares_a_port_with_the_proxy_or_remote_desktop()
    {
        Assert.Equal("8444", Assert.Single(FirewallPlan.CloseUpstream(8444, [80, 443], RdpPorts)).LocalPorts);
        Assert.Empty(FirewallPlan.CloseUpstream(443, [80, 443], RdpPorts));
        Assert.Empty(FirewallPlan.CloseUpstream(50123, [80, 443], RdpPorts));
    }

    [Theory]
    [InlineData("Ban_UDP_01", "17091", "203.0.113.7")]
    [InlineData("GTPSGuard_Ban_UDP_01", "", "203.0.113.7")]
    [InlineData("GTPSGuard_Ban_UDP_01", "17091", "")]
    [InlineData("GTPSGuard_Ban_UDP_01", "*", "203.0.113.7")]
    [InlineData("GTPSGuard_Ban_UDP_01", "17091", "*")]
    public void Rule_that_would_block_too_much_cannot_be_made(string name, string ports, string addresses)
    {
        Assert.Throws<ArgumentException>(() => new FirewallRule(name, FirewallProtocol.Udp, ports, addresses));
    }

    private static AddressSet Set(params string[] ranges) => AddressSet.From(ranges.Select(text =>
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return range;
    }));

    private static ClientAddress Address(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));
        return address;
    }
}
