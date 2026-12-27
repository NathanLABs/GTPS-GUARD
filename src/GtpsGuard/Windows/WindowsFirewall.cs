using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using GtpsGuard.Firewall;
using GtpsGuard.Net;

namespace GtpsGuard.Windows;

internal sealed class WindowsFirewall : IFirewall
{
    private const string Description =
        "Dibuat otomatis oleh GTPS-GUARD dan dihapus lagi saat berhenti. Aman dihapus kalau GTPS-GUARD sudah tidak dipakai.";
    private const int MostCopies = 20;

    // EPT_S_NOT_REGISTERED
    private const int ServiceIsOff = unchecked((int)0x800706D9);

    private static readonly (int Flag, string Name)[] Profiles = [(1, "Domain"), (2, "Private"), (4, "Public")];

    public FirewallState ReadState() => Use((policy, rules) =>
    {
        var inUse = policy.CurrentProfileTypes;
        return new FirewallState(
            rules.Count,
            Profiles.Where(p => (inUse & p.Flag) != 0).ToDictionary(p => p.Name, p => policy.GetFirewallEnabled(p.Flag)),
            IsManagedByPolicy: policy.LocalPolicyModifyState != 0);
    });

    public IReadOnlyList<string> ListNames() => Use((_, rules) =>
    {
        var names = new List<string>();
        var enumerator = (IEnumVARIANT)rules.Enumerator;
        try
        {
            var item = new object[1];
            while (enumerator.Next(1, item, 0) == 0)
            {
                var name = ((FirewallCom.INetFwRule)item[0]).Name;
                Marshal.FinalReleaseComObject(item[0]);
                if (name?.StartsWith(FirewallRule.Prefix, StringComparison.Ordinal) == true)
                    names.Add(name);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(enumerator);
        }

        return names;
    });

    public void Write(FirewallRule rule)
    {
        var prepared = Prepare(rule);
        try
        {
            Use((_, rules) =>
            {
                if (Find(rules, rule.Name) is not { } existing)
                {
                    rules.Add(prepared);
                    return true;
                }

                existing.LocalPorts = rule.LocalPorts;
                existing.RemoteAddresses = rule.RemoteAddresses;
                if (rule.AllowedProgram.Length > 0)
                    existing.ApplicationName = rule.AllowedProgram;
                Marshal.FinalReleaseComObject(existing);
                return true;
            });
        }
        finally
        {
            Marshal.FinalReleaseComObject(prepared);
        }
    }

    public void Delete(string name)
    {
        if (!name.StartsWith(FirewallRule.Prefix, StringComparison.Ordinal))
            throw new ArgumentException($"\"{name}\" bukan aturan buatan GTPS-GUARD", nameof(name));

        Use((_, rules) =>
        {
            DeleteAll(rules, name);
            return true;
        });
    }

    // diisi lalu dibaca lagi, soalnya windows suka mengartikan sendiri
    internal static FirewallCom.INetFwRule Prepare(FirewallRule wanted)
    {
        var rule = FirewallCom.CreateRule();
        var action = wanted.AllowedProgram.Length > 0 ? FirewallCom.Allow : FirewallCom.Block;
        rule.Name = wanted.Name;
        rule.Description = Description;
        rule.Protocol = (int)wanted.Protocol;
        rule.LocalPorts = wanted.LocalPorts;
        rule.RemoteAddresses = wanted.RemoteAddresses;
        if (action == FirewallCom.Allow)
            rule.ApplicationName = wanted.AllowedProgram;
        rule.Direction = FirewallCom.Inbound;
        rule.Action = action;
        rule.Profiles = FirewallCom.AllProfiles;
        rule.Enabled = true;

        var isAsWanted = rule.Protocol == (int)wanted.Protocol
            && rule.LocalPorts == wanted.LocalPorts
            && rule.Direction == FirewallCom.Inbound
            && rule.Action == action
            && string.Equals(rule.ApplicationName ?? "", wanted.AllowedProgram, StringComparison.OrdinalIgnoreCase)
            && rule.Enabled
            && AreSameAddresses(rule.RemoteAddresses, wanted.RemoteAddresses);

        return isAsWanted
            ? rule
            : throw new InvalidOperationException($"Windows membaca {wanted.Name} berbeda dari yang diminta, jadi tidak dipasang");
    }

    private static void DeleteAll(FirewallCom.INetFwRules rules, string name)
    {
        for (var i = 0; i < MostCopies && Find(rules, name) is { } rule; i++)
        {
            Marshal.FinalReleaseComObject(rule);
            rules.Remove(name);
        }
    }

    private static FirewallCom.INetFwRule? Find(FirewallCom.INetFwRules rules, string name)
    {
        try
        {
            return rules.Item(name);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private static bool AreSameAddresses(string read, string wanted) =>
        read == FirewallRule.Everyone || wanted == FirewallRule.Everyone
            ? read == wanted
            : ReadAddresses(read).Ranges.SequenceEqual(ReadAddresses(wanted).Ranges);

    private static AddressSet ReadAddresses(string text) => AddressSet.From(text.Split(',').Select(ReadRange));

    // windows nulisnya 203.0.113.7/255.255.255.255 atau 2001:db8::5-2001:db8::5
    private static AddressRange ReadRange(string text)
    {
        var ends = text.Split('-');
        if (ends.Length == 2 && ClientAddress.TryParse(ends[0], out var first) && ClientAddress.TryParse(ends[1], out var last))
            return new AddressRange(first, last);

        if (text.Split('/') is [var network, var mask] && mask.Contains('.') && IPAddress.TryParse(mask, out var bits))
            text = $"{network}/{(int)UInt128.PopCount(ClientAddress.From(bits).Value & uint.MaxValue)}";

        return AddressRange.TryParse(text, out var range, out var problem) ? range : throw new FormatException(problem);
    }

    // objeknya dibuat baru terus, biar tetap jalan walau layanan firewall sempat restart
    private static T Use<T>(Func<FirewallCom.INetFwPolicy2, FirewallCom.INetFwRules, T> work)
    {
        var policy = FirewallCom.CreatePolicy();
        try
        {
            var rules = policy.Rules;
            try
            {
                return work(policy, rules);
            }
            finally
            {
                Marshal.FinalReleaseComObject(rules);
            }
        }
        catch (COMException error) when (error.HResult == ServiceIsOff)
        {
            throw new IOException("layanan Windows Defender Firewall sedang mati", error);
        }
        finally
        {
            Marshal.FinalReleaseComObject(policy);
        }
    }
}
