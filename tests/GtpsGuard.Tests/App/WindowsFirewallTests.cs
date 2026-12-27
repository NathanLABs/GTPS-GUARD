using System.Runtime.InteropServices;
using GtpsGuard.Firewall;
using GtpsGuard.Tests.Support;
using GtpsGuard.Windows;

namespace GtpsGuard.Tests.App;

// pakai alamat dan port contoh, aturannya dihapus lagi di akhir
public sealed class WindowsFirewallTests : IDisposable
{
    private const string Addresses =
        "192.0.2.1-192.0.2.7,198.51.100.0/24,203.0.113.7,2001:db8::/32,2001:db9::5,2001:dba::1-2001:dba::9";

    private readonly WindowsFirewall _firewall = new();

    public void Dispose()
    {
        if (Machine.IsAdministrator)
            RemoveTestRules();
    }

    [Fact]
    public void Existing_rules_can_be_listed_without_administrator_rights()
    {
        Assert.All(_firewall.ListNames(), name => Assert.StartsWith("GTPSGuard_", name));
    }

    [Fact]
    public void State_of_the_firewall_can_be_read()
    {
        var state = _firewall.ReadState();

        Assert.True(state.RuleCount > 50, $"cuma {state.RuleCount} aturan yang terbaca");
        Assert.InRange(state.ProfilesInUse.Count, 1, 3);
    }

    [Fact]
    public void Windows_understands_every_way_an_address_is_written()
    {
        WindowsFirewall.Prepare(Rule(1, "17091,17092", Addresses));
        WindowsFirewall.Prepare(new FirewallRule("GTPSGuard_Tes_TCP", FirewallProtocol.Tcp, "80", "203.0.113.7"));
        WindowsFirewall.Prepare(FirewallRule.CloseToOutsiders("GTPSGuard_Tes_Tutup", 8444));
        WindowsFirewall.Prepare(FirewallRule.Allow("GTPSGuard_Tes_Izin", Environment.ProcessPath!, "80,443"));
    }

    [Theory]
    [InlineData("17091", "0.0.0.0/0")]
    [InlineData("17091", "salah")]
    [InlineData("70000", "203.0.113.7")]
    [InlineData("17091", "203.0.113.9/24")]
    public void Rule_that_windows_reads_differently_is_never_added(string ports, string addresses)
    {
        Assert.ThrowsAny<Exception>(() => WindowsFirewall.Prepare(Rule(1, ports, addresses)));
    }

    [Fact(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public void Written_rule_blocks_exactly_what_was_asked()
    {
        _firewall.Write(Rule(1, "17091", Addresses));

        dynamic rule = FindRule("GTPSGuard_Tes_1");
        Assert.Equal(17, rule.Protocol);
        Assert.Equal("17091", rule.LocalPorts);
        Assert.Equal(1, rule.Direction);
        Assert.Equal(0, rule.Action);
        Assert.True(rule.Enabled);
        Assert.Equal(6, ((string)rule.RemoteAddresses).Split(',').Length);
    }

    [Fact(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public void Web_rules_open_one_program_and_close_one_port()
    {
        _firewall.Write(FirewallRule.Allow("GTPSGuard_Tes_1", Environment.ProcessPath!, "80"));
        _firewall.Write(FirewallRule.Allow("GTPSGuard_Tes_1", Environment.ProcessPath!, "80,443"));
        _firewall.Write(FirewallRule.CloseToOutsiders("GTPSGuard_Tes_2", 8444));

        dynamic open = FindRule("GTPSGuard_Tes_1");
        Assert.Equal((1, "80,443"), ((int)open.Action, (string)open.LocalPorts));
        Assert.Equal(Environment.ProcessPath, (string)open.ApplicationName, ignoreCase: true);
        dynamic closed = FindRule("GTPSGuard_Tes_2");
        Assert.Equal((0, 6, "8444", "*"), ((int)closed.Action, (int)closed.Protocol, (string)closed.LocalPorts, (string)closed.RemoteAddresses));
    }

    [Fact(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public void Writing_the_same_name_again_changes_the_rule_instead_of_adding_a_second_one()
    {
        _firewall.Write(Rule(1, "17091", "203.0.113.7"));
        _firewall.Write(Rule(1, "17092", "203.0.113.8,203.0.113.10"));

        Assert.Equal(["GTPSGuard_Tes_1"], TestRules());
        dynamic rule = FindRule("GTPSGuard_Tes_1");
        Assert.Equal("17092", rule.LocalPorts);
        Assert.DoesNotContain("203.0.113.7", (string)rule.RemoteAddresses);
    }

    [Fact(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public void Deleting_leaves_every_other_rule_alone()
    {
        var before = _firewall.ReadState().RuleCount;
        _firewall.Write(Rule(1, "17091", "203.0.113.7"));
        _firewall.Write(Rule(2, "17091", "203.0.113.8"));

        _firewall.Delete("GTPSGuard_Tes_1");

        Assert.Equal(["GTPSGuard_Tes_2"], TestRules());
        _firewall.Delete("GTPSGuard_Tes_2");
        _firewall.Delete("GTPSGuard_Tes_2");
        Assert.Equal(before, _firewall.ReadState().RuleCount);
    }

    [Fact(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public void Every_copy_of_a_name_is_deleted()
    {
        AddWithoutChecking("GTPSGuard_Tes_1");
        AddWithoutChecking("GTPSGuard_Tes_1");

        _firewall.Delete("GTPSGuard_Tes_1");

        Assert.Empty(TestRules());
    }

    [Fact(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public void A_full_rule_of_a_thousand_addresses_is_accepted()
    {
        var addresses = string.Join(',', Enumerable.Range(0, 1_000).Select(i => $"10.0.{i / 100}.{i % 100 * 2}"));

        _firewall.Write(Rule(1, "17091", addresses));

        Assert.Equal(1_000, ((string)((dynamic)FindRule("GTPSGuard_Tes_1")).RemoteAddresses).Split(',').Length);
    }

    [Fact]
    public void Foreign_rule_names_are_refused()
    {
        Assert.Throws<ArgumentException>(() => _firewall.Delete("Core Networking - DNS (UDP-Out)"));
    }

    private static FirewallRule Rule(int number, string ports, string addresses) =>
        new($"GTPSGuard_Tes_{number}", FirewallProtocol.Udp, ports, addresses);

    private IEnumerable<string> TestRules() => _firewall.ListNames().Where(name => name.StartsWith("GTPSGuard_Tes_"));

    private void RemoveTestRules()
    {
        foreach (var name in TestRules().Distinct().ToList())
            _firewall.Delete(name);
    }

    private static object FindRule(string name) => Policy().Rules.Item(name);

    private static void AddWithoutChecking(string name)
    {
        dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule")!)!;
        rule.Name = name;
        rule.Protocol = 17;
        rule.LocalPorts = "17091";
        rule.RemoteAddresses = "203.0.113.7";
        Policy().Rules.Add(rule);
    }

    private static dynamic Policy() => Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")!)!;
}
