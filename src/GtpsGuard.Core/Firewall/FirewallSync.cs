using Microsoft.Extensions.Logging;

namespace GtpsGuard.Firewall;

public sealed class FirewallSync(IFirewall firewall, ILogger<FirewallSync> logger)
{
    // null = masih ada di windows tapi isinya gak yakin
    private readonly Dictionary<string, FirewallRule?> _written = [];

    public int Count => _written.Count;

    // false = ada yang gagal, panggil lagi nanti
    public bool Apply(IReadOnlyList<FirewallRule> wanted)
    {
        var isComplete = true;
        foreach (var rule in wanted.Where(rule => _written.GetValueOrDefault(rule.Name) != rule))
        {
            _written[rule.Name] = null;
            if (Try(rule.Name, () => firewall.Write(rule)))
                _written[rule.Name] = rule;
            else
                isComplete = false;
        }

        foreach (var name in _written.Keys.Except(wanted.Select(rule => rule.Name)).ToList())
            isComplete &= Delete(name);
        return isComplete;
    }

    public int RemoveAll()
    {
        foreach (var name in firewall.ListNames())
            _written.TryAdd(name, null);

        return _written.Keys.ToList().Count(Delete);
    }

    private bool Delete(string name)
    {
        var isDeleted = Try(name, () => firewall.Delete(name));
        if (isDeleted)
            _written.Remove(name);
        return isDeleted;
    }

    private bool Try(string name, Action change)
    {
        try
        {
            change();
            return true;
        }
        catch (Exception error)
        {
            logger.LogError(error, "Aturan firewall {Rule} tidak bisa diubah", name);
            return false;
        }
    }
}
