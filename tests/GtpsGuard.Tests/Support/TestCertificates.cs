using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GtpsGuard.Tests.Support;

internal static class TestCertificates
{
    public const string Password = "rahasia tes";

    public static byte[] CreatePfx(string[] names, int validDays = 90, string? password = Password)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var certificate = NewRequest(names, key).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddDays(validDays));
        return certificate.Export(X509ContentType.Pkcs12, password);
    }

    public static X509Certificate2 Create(params string[] names) =>
        X509CertificateLoader.LoadPkcs12(CreatePfx(names), Password);

    // sertifikat asli biasanya: server, perantara, akar
    public static (byte[] Pfx, X509Certificate2 Middle, X509Certificate2 Root) CreateChainedPfx(string name)
    {
        var from = DateTimeOffset.UtcNow.AddDays(-30);
        var until = DateTimeOffset.UtcNow.AddDays(90);
        using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var root = NewAuthority("GTPS-GUARD Tes Akar", rootKey).CreateSelfSigned(from, until);
        using var middleKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var middle = NewAuthority("GTPS-GUARD Tes Perantara", middleKey).Create(root, from, until, [1, 2, 3]);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var middleWithKey = middle.CopyWithPrivateKey(middleKey);
        using var own = NewRequest([name], key).Create(middleWithKey, from, until, [4, 5, 6]).CopyWithPrivateKey(key);
        return (new X509Certificate2Collection { own, middle }.Export(X509ContentType.Pkcs12, Password)!, middle, root);
    }

    private static CertificateRequest NewRequest(string[] names, ECDsa key)
    {
        var alternatives = new SubjectAlternativeNameBuilder();
        foreach (var name in names)
        {
            if (IPAddress.TryParse(name, out var address))
                alternatives.AddIpAddress(address);
            else
                alternatives.AddDnsName(name);
        }

        var request = new CertificateRequest($"CN={names[0]}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(alternatives.Build());
        return request;
    }

    private static CertificateRequest NewAuthority(string name, ECDsa key)
    {
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return request;
    }
}
