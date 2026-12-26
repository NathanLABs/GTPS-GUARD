using GtpsGuard.Firewall;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.Firewall;

public class FirewallSyncTests
{
    private readonly FakeFirewall _firewall = new();
    private readonly ListLogger<FirewallSync> _logger = new();
    private readonly FirewallSync _sync;

    public FirewallSyncTests() => _sync = new FirewallSync(_firewall, _logger);

    [Fact]
    public void Only_changed_rules_are_written()
    {
        _sync.Apply([Rule(1, "192.0.2.1"), Rule(2, "192.0.2.2")]);
        _firewall.Calls.Clear();

        _sync.Apply([Rule(1, "192.0.2.1"), Rule(2, "192.0.2.9")]);

        Assert.Equal(["tulis GTPSGuard_Ban_UDP_02"], _firewall.Calls);
        Assert.Equal("192.0.2.9", _firewall.Rules["GTPSGuard_Ban_UDP_02"].RemoteAddresses);
    }

    [Fact]
    public void Rules_nobody_needs_any_more_are_deleted()
    {
        _sync.Apply([Rule(1, "192.0.2.1"), Rule(2, "192.0.2.2")]);

        _sync.Apply([Rule(1, "192.0.2.1")]);
        Assert.Equal(["GTPSGuard_Ban_UDP_01"], _firewall.Rules.Keys);

        _sync.Apply([]);
        Assert.Empty(_firewall.Rules);
    }

    [Fact]
    public void Leftovers_of_a_crashed_run_are_removed()
    {
        _firewall.Rules["GTPSGuard_Ban_UDP_01"] = Rule(1, "192.0.2.1");
        _firewall.Rules["GTPSGuard_Ban_TCP_07"] = new FirewallRule("GTPSGuard_Ban_TCP_07", FirewallProtocol.Tcp, "80", "192.0.2.1");

        Assert.Equal(2, _sync.RemoveAll());

        Assert.Empty(_firewall.Rules);
        Assert.Equal(0, _sync.RemoveAll());
    }

    [Fact]
    public void Rules_are_written_again_after_everything_was_removed()
    {
        _sync.Apply([Rule(1, "192.0.2.1")]);
        _sync.RemoveAll();

        _sync.Apply([Rule(1, "192.0.2.1")]);

        Assert.Single(_firewall.Rules);
    }

    [Fact]
    public void One_refused_rule_does_not_hold_up_the_others_and_is_tried_again()
    {
        _firewall.Refuse = "GTPSGuard_Ban_UDP_01";
        _sync.Apply([Rule(1, "192.0.2.1"), Rule(2, "192.0.2.2")]);

        Assert.Equal(["GTPSGuard_Ban_UDP_02"], _firewall.Rules.Keys);
        Assert.Contains("GTPSGuard_Ban_UDP_01", Assert.Single(_logger.MessagesAt(LogLevel.Error)));

        _firewall.Refuse = null;
        _sync.Apply([Rule(1, "192.0.2.1"), Rule(2, "192.0.2.2")]);

        Assert.Equal(2, _firewall.Rules.Count);
    }

    [Fact]
    public void Rule_that_cannot_be_deleted_is_not_forgotten()
    {
        _sync.Apply([Rule(1, "192.0.2.1"), Rule(2, "192.0.2.2")]);
        _firewall.Refuse = "GTPSGuard_Ban_UDP_01";

        Assert.Equal(1, _sync.RemoveAll());
        Assert.Equal(["GTPSGuard_Ban_UDP_01"], _firewall.Rules.Keys);

        _firewall.Refuse = null;
        _sync.Apply([]);

        Assert.Empty(_firewall.Rules);
    }

    private static FirewallRule Rule(int number, string addresses) =>
        new($"GTPSGuard_Ban_UDP_{number:00}", FirewallProtocol.Udp, "17091", addresses);

    private sealed class FakeFirewall : IFirewall
    {
        public Dictionary<string, FirewallRule> Rules { get; } = [];

        public List<string> Calls { get; } = [];

        public string? Refuse { get; set; }

        public IReadOnlyList<string> ListNames() => [.. Rules.Keys];

        public void Write(FirewallRule rule)
        {
            Calls.Add($"tulis {rule.Name}");
            Check(rule.Name);
            Rules[rule.Name] = rule;
        }

        public void Delete(string name)
        {
            Calls.Add($"hapus {name}");
            Check(name);
            Rules.Remove(name);
        }

        private void Check(string name)
        {
            if (name == Refuse)
                throw new UnauthorizedAccessException("ditolak");
        }
    }
}
