using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GtpsGuard.Web;

internal static class PemCertificate
{
    public static byte[] ToPfx(string certificatePath, string keyPath, string password)
    {
        foreach (var path in (string[])[certificatePath, keyPath])
        {
            if (!File.Exists(path))
                throw new CertificateProblem($"{path} tidak ada", "Periksa lagi nama filenya");
        }

        if (File.ReadAllText(keyPath).Contains("ENCRYPTED", StringComparison.Ordinal))
            throw new CertificateProblem($"{Path.GetFileName(keyPath)} masih dikunci password", "Pakai file kunci yang tidak berpassword");

        try
        {
            using var own = X509Certificate2.CreateFromPemFile(certificatePath, keyPath);
            var chain = new X509Certificate2Collection();
            chain.ImportFromPemFile(certificatePath);

            // yang pertama itu sertifikat servernya, sisanya perantara
            chain[0] = own;
            return chain.Export(X509ContentType.Pkcs12, password)!;
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException)
        {
            throw new CertificateProblem(
                "sertifikat dan kuncinya tidak cocok atau isinya rusak", "Pastikan dua-duanya file teks yang diawali -----BEGIN dan memang sepasang");
        }
    }
}
