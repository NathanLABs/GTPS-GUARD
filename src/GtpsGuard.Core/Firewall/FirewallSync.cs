using Microsoft.Extensions.Logging;

namespace GtpsGuard.Firewall;

public sealed class FirewallSync(IFirewall firewall, ILogger logger)
{
    // null = masih ada di windows tapi isinya gak yakin
    private readonly Dictionary<string, FirewallRule?> _written = [];
    private readonly Dictionary<string, string> _failures = [];

    public int Count => _written.Count;

    // aturan izin buat port web gak ikut dihitung
    public int Blocking => _written.Keys.Count(name => name != FirewallPlan.AllowWebName);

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

    // true = ada aturan yang dihapus orang lain, perlu ditulis lagi
    public bool ForgetMissing()
    {
        var missing = _written.Keys.Except(firewall.ListNames()).ToList();
        foreach (var name in missing)
            _written.Remove(name);
        return missing.Count > 0;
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
            _failures.Remove(name);
            return true;
        }
        catch (Exception error)
        {
            // dicoba lagi tiap beberapa detik, jadi yang sama cukup dicatat sekali
            var reason = Wording.Reason(error);
            if (_failures.GetValueOrDefault(name) != reason)
                logger.LogError(error, "Aturan firewall {Rule} tidak bisa diubah: {Reason}", name, reason);

            _failures[name] = reason;
            return false;
        }
    }
}
