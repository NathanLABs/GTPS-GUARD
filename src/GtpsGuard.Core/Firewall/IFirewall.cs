namespace GtpsGuard.Firewall;

public sealed record FirewallState(
    int RuleCount, IReadOnlyDictionary<string, bool> ProfilesInUse, bool IsManagedByPolicy)
{
    public bool IsEffective => !IsManagedByPolicy && ProfilesInUse.Values.All(isOn => isOn);
}

public interface IFirewall
{
    FirewallState ReadState();

    // cuma yang berawalan GTPSGuard_
    IReadOnlyList<string> ListNames();

    void Write(FirewallRule rule);

    void Delete(string name);
}
