using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.App.Web;

public sealed class PemCertificateTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Certificate_key_and_the_ones_in_between_end_up_in_the_pfx(bool isRsa)
    {
        using var rsa = RSA.Create(2048);
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = isRsa
            ? new CertificateRequest("CN=login.contoh.id", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : new CertificateRequest("CN=login.contoh.id", ec, HashAlgorithmName.SHA256);
        using var own = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(90));
        using var between = TestCertificates.Create("perantara");
        Write("server.crt", $"{own.ExportCertificatePem()}\n{between.ExportCertificatePem()}\n");
        Write("server.key", isRsa ? rsa.ExportRSAPrivateKeyPem() : ec.ExportPkcs8PrivateKeyPem());

        var pfx = Convert("server.crt", "server.key");

        var all = X509CertificateLoader.LoadPkcs12Collection(pfx, "x");
        Assert.Equal(2, all.Count);
        Assert.Equal("CN=login.contoh.id", Assert.Single(all, c => c.HasPrivateKey).Subject);
    }

    [Fact]
    public void Files_that_do_not_belong_together_are_refused()
    {
        using var certificate = TestCertificates.Create("a.id");
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Write("a.crt", certificate.ExportCertificatePem());
        Write("a.key", other.ExportPkcs8PrivateKeyPem());
        Write("kosong.key", "bukan kunci");
        Write("kunci.key", other.ExportEncryptedPkcs8PrivateKeyPem("x", new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1_000)));

        Assert.Contains("tidak cocok", Assert.Throws<CertificateProblem>(() => Convert("a.crt", "a.key")).Message);
        Assert.Contains("tidak cocok", Assert.Throws<CertificateProblem>(() => Convert("a.crt", "kosong.key")).Message);
        Assert.Contains("dikunci password", Assert.Throws<CertificateProblem>(() => Convert("a.crt", "kunci.key")).Message);
        Assert.Contains("tidak ada", Assert.Throws<CertificateProblem>(() => Convert("a.crt", "hilang.key")).Message);
    }

    private void Write(string name, string text) => File.WriteAllText(_folder.PathOf(name), text);

    private byte[] Convert(string certificate, string key) => PemCertificate.ToPfx(_folder.PathOf(certificate), _folder.PathOf(key), "x");
}
