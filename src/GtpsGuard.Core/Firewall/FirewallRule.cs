namespace GtpsGuard.Firewall;

public enum FirewallProtocol
{
    Tcp = 6,
    Udp = 17
}

public sealed record FirewallRule
{
    public const string Prefix = "GTPSGuard_";

    public FirewallRule(string name, FirewallProtocol protocol, string localPorts, string remoteAddresses)
    {
        if (!name.StartsWith(Prefix, StringComparison.Ordinal))
            throw new ArgumentException($"Nama aturan harus diawali {Prefix}", nameof(name));

        // buat windows, kosong itu artinya semua
        if (localPorts.Length == 0 || localPorts.Contains('*'))
            throw new ArgumentException("Port harus disebut satu per satu", nameof(localPorts));

        if (remoteAddresses.Length == 0 || remoteAddresses.Contains('*'))
            throw new ArgumentException("Alamat harus disebut satu per satu", nameof(remoteAddresses));

        Name = name;
        Protocol = protocol;
        LocalPorts = localPorts;
        RemoteAddresses = remoteAddresses;
    }

    public string Name { get; }

    public FirewallProtocol Protocol { get; }

    public string LocalPorts { get; }

    public string RemoteAddresses { get; }
}
