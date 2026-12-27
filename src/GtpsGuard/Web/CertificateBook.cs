using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GtpsGuard.Web;

internal sealed class CertificateProblem(string message, string solution) : Exception(message)
{
    public string Solution => solution;
}

internal sealed record CertificateInfo(string File, IReadOnlyList<string> Names, DateTimeOffset ExpiresAt);

internal sealed class CertificateBook
{
    private const int WrongPassword = unchecked((int)0x80070056);

    private readonly IReadOnlyList<Entry> _entries;

    private CertificateBook(IReadOnlyList<Entry> entries) => _entries = entries;

    public IReadOnlyList<CertificateInfo> All => [.. _entries.Select(e => e.Info)];

    public bool HasChanged => _entries.Any(e => File.Exists(e.Path) && File.GetLastWriteTimeUtc(e.Path) != e.WrittenAt);

    public static CertificateBook Load(IReadOnlyList<string> files, string folder, string? password) =>
        new([.. files.Select(file => Read(file, Path.GetFullPath(file, folder), password))]);

    // namanya dari pengunjung (SNI). kalau gak ada yang cocok pakai yang pertama
    public SslServerAuthenticationOptions Find(string? serverName) =>
        (_entries.FirstOrDefault(e => e.Info.Names.Any(name => IsMatch(name, serverName ?? ""))) ?? _entries[0]).Options;

    internal static bool IsMatch(string name, string serverName) =>
        name.Equals(serverName, StringComparison.OrdinalIgnoreCase)
        || (name.StartsWith("*.", StringComparison.Ordinal)
            && serverName.IndexOf('.') is var dot and > 0
            && name.AsSpan(1).Equals(serverName.AsSpan(dot), StringComparison.OrdinalIgnoreCase));

    private static Entry Read(string name, string path, string? password)
    {
        if (!File.Exists(path))
            throw new CertificateProblem($"file sertifikat {path} tidak ada", "Salin file .pfx ke sana, atau betulkan web.certificates");

        X509Certificate2Collection all;
        var writtenAt = File.GetLastWriteTimeUtc(path);
        try
        {
            all = X509CertificateLoader.LoadPkcs12CollectionFromFile(path, password);
        }
        catch (CryptographicException error) when (error.HResult == WrongPassword)
        {
            throw new CertificateProblem(
                password is null ? $"password untuk {name} belum diisi" : $"password untuk {name} salah",
                "Jalankan GTPS-GUARD.exe --secret cert-password, lalu masukkan password file .pfx itu");
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new CertificateProblem($"{name} tidak bisa dibaca: {Wording.Reason(error)}", "Pastikan itu file .pfx yang utuh");
        }

        var own = all.FirstOrDefault(c => c.HasPrivateKey)
            ?? throw new CertificateProblem($"{name} tidak berisi private key", "Buat ulang file .pfx-nya bersama private key");
        var others = new X509Certificate2Collection(all.Where(c => c != own).ToArray());
        var options = new SslServerAuthenticationOptions
        {
            // HP android minta rantainya lengkap, jadi sertifikat perantaranya ikut dikirim
            ServerCertificateContext = SslStreamCertificateContext.Create(own, others, offline: true),
            EnabledSslProtocols = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)
                ? SslProtocols.Tls12 | SslProtocols.Tls13
                : SslProtocols.Tls12
        };

        return new Entry(path, writtenAt, new CertificateInfo(name, ReadNames(own), own.NotAfter), options);
    }

    private static IReadOnlyList<string> ReadNames(X509Certificate2 certificate)
    {
        var alternatives = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().ToList();
        List<string> names =
        [
            .. alternatives.SelectMany(a => a.EnumerateDnsNames()),
            .. alternatives.SelectMany(a => a.EnumerateIPAddresses()).Select(ip => ip.ToString())
        ];
        return names.Count > 0 ? names : [certificate.GetNameInfo(X509NameType.DnsName, forIssuer: false)];
    }

    private sealed record Entry(string Path, DateTime WrittenAt, CertificateInfo Info, SslServerAuthenticationOptions Options);
}
