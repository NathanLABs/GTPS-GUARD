namespace GtpsGuard.Firewall;

public interface IFirewall
{
    // cuma yang berawalan GTPSGuard_
    IReadOnlyList<string> ListNames();

    void Write(FirewallRule rule);

    void Delete(string name);
}
