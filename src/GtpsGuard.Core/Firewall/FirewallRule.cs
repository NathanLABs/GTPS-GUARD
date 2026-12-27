namespace GtpsGuard.Firewall;

public enum FirewallProtocol
{
    Tcp = 6,
    Udp = 17
}

public sealed record FirewallRule
{
    public const string Prefix = "GTPSGuard_";
    public const string Everyone = "*";

    public FirewallRule(string name, FirewallProtocol protocol, string localPorts, string remoteAddresses)
        : this(name, protocol, localPorts)
    {
        // buat windows, kosong itu artinya semua
        if (remoteAddresses.Length == 0 || remoteAddresses.Contains('*'))
            throw new ArgumentException("Alamat harus disebut satu per satu", nameof(remoteAddresses));

        RemoteAddresses = remoteAddresses;
    }

    private FirewallRule(string name, FirewallProtocol protocol, string localPorts)
    {
        if (!name.StartsWith(Prefix, StringComparison.Ordinal))
            throw new ArgumentException($"Nama aturan harus diawali {Prefix}", nameof(name));

        if (localPorts.Length == 0 || localPorts.Contains('*'))
            throw new ArgumentException("Port harus disebut satu per satu", nameof(localPorts));

        Name = name;
        Protocol = protocol;
        LocalPorts = localPorts;
    }

    public string Name { get; }

    public FirewallProtocol Protocol { get; }

    public string LocalPorts { get; }

    public string RemoteAddresses { get; private init; } = Everyone;

    // kosong = aturan blokir, isi = izin buat program itu
    public string AllowedProgram { get; private init; } = "";

    // koneksi dari 127.0.0.1 gak pernah lewat firewall, jadi proxy tetap bisa masuk
    public static FirewallRule CloseToOutsiders(string name, int port) => new(name, FirewallProtocol.Tcp, $"{port}");

    public static FirewallRule Allow(string name, string program, string localPorts) =>
        new(name, FirewallProtocol.Tcp, localPorts)
        {
            AllowedProgram = Path.IsPathFullyQualified(program)
                ? program
                : throw new ArgumentException("Programnya harus disebut lengkap", nameof(program))
        };
}
