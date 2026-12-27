using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using GtpsGuard.Configuration;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.App.Web;

public class HttpsTests
{
    [Fact]
    public async Task Certificate_is_chosen_by_the_name_the_visitor_asks_for()
    {
        await using var proxy = new WebProxyFixture();
        var port = UseHttps(proxy, ("satu.pfx", ["login.contoh.id", "203.0.113.10"]), ("dua.pfx", ["*.gtps.id"]));
        await proxy.StartAsync();

        Assert.Equal("CN=login.contoh.id", await ReadCertificateAsync(port, "login.contoh.id"));
        Assert.Equal("CN=*.gtps.id", await ReadCertificateAsync(port, "www.GTPS.id"));
        Assert.Equal("CN=login.contoh.id", await ReadCertificateAsync(port, "www.growtopia1.com"));
        await using var visitor = await RawVisitor.ConnectAsync(port, secureName: "www.gtps.id");
        await visitor.GetAsync("/player/login");
        Assert.Equal(200, (await visitor.ReadAsync()).Status);
        Assert.Equal(["https"], Assert.Single(proxy.Game.Requests).ValuesOf("X-Forwarded-Proto"));
    }

    [Theory]
    [InlineData("*.gtps.id", "a.gtps.id", true)]
    [InlineData("*.gtps.id", "gtps.id", false)]
    [InlineData("*.gtps.id", "a.b.gtps.id", false)]
    [InlineData("gtps.id", "GTPS.ID", true)]
    [InlineData("gtps.id", "", false)]
    [InlineData("*.gtps.id", ".gtps.id", false)]
    public void Wildcard_covers_exactly_one_level(string name, string asked, bool isMatch)
    {
        Assert.Equal(isMatch, CertificateBook.IsMatch(name, asked));
    }

    [Fact]
    public async Task Refused_connection_is_closed_before_any_encryption_work()
    {
        await using var proxy = new WebProxyFixture();
        var port = UseHttps(proxy, ("a.pfx", ["a.id"]));
        await proxy.StartAsync();
        proxy.Lists = new AccessConfig { Blacklist = [Addresses.Range("127.9.0.0/16")] };
        proxy.Access.Refresh();
        proxy.IsProtecting = true;

        await using var visitor = await RawVisitor.ConnectAsync(port);

        Assert.True(await visitor.IsClosedWithinAsync(3));
    }

    [Fact]
    public async Task Visitor_that_never_finishes_the_handshake_is_dropped()
    {
        await using var proxy = new WebProxyFixture();
        var port = UseHttps(proxy, ("a.pfx", ["a.id"]));
        await proxy.StartAsync();
        await using var visitor = await RawVisitor.ConnectAsync(port);

        Assert.False(await visitor.IsClosedWithinAsync(2));
        Assert.True(await visitor.IsClosedWithinAsync(6));
    }

    [Theory]
    [InlineData("tidak-ada.pfx", "rahasia tes", "tidak ada")]
    [InlineData("a.pfx", "salah", "salah")]
    [InlineData("a.pfx", null, "belum diisi")]
    [InlineData("rusak.pfx", "rahasia tes", "tidak bisa dibaca")]
    [InlineData("tanpa-kunci.pfx", "rahasia tes", "private key")]
    public async Task Certificate_that_cannot_be_used_is_explained_and_tried_again(string file, string? password, string problem)
    {
        await using var proxy = new WebProxyFixture();
        UseHttps(proxy, ("a.pfx", ["a.id"]));
        File.WriteAllText(proxy.PathOf("rusak.pfx"), "bukan sertifikat");
        using (var certificate = TestCertificates.Create("a.id"))
        using (var publicPart = X509CertificateLoader.LoadCertificate(certificate.RawData))
            File.WriteAllBytes(proxy.PathOf("tanpa-kunci.pfx"), publicPart.Export(X509ContentType.Pkcs12, "rahasia tes"));
        proxy.Web = proxy.Web with { Certificates = [file] };
        proxy.CertificatePassword = password;

        await proxy.Service.StartAsync(TestContext.Current.CancellationToken);
        await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.Failed);

        Assert.Contains(problem, proxy.Host.Status.Problem);
        Assert.NotEmpty(proxy.Host.Status.Solution);
        proxy.Web = proxy.Web with { Certificates = ["a.pfx"] };
        proxy.CertificatePassword = TestCertificates.Password;
        await WebProxyFixture.UntilAsync(() => proxy.Host.Status.State == WebState.Running);
    }

    [Fact]
    public async Task Renewed_certificate_is_loaded_and_a_broken_one_is_ignored()
    {
        var folder = Directory.CreateTempSubdirectory("gtpsguard-");
        var path = Path.Combine(folder.FullName, "a.pfx");
        File.WriteAllBytes(path, TestCertificates.CreatePfx(["lama.id"]));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        var book = CertificateBook.Load(["a.pfx"], folder.FullName, TestCertificates.Password);
        Assert.False(book.HasChanged);

        File.WriteAllBytes(path, TestCertificates.CreatePfx(["baru.id"]));
        Assert.True(book.HasChanged);
        Assert.Equal("baru.id", CertificateBook.Load(["a.pfx"], folder.FullName, TestCertificates.Password).All.Single().Names.Single());

        File.Delete(path);
        Assert.False(book.HasChanged);
        await Task.CompletedTask;
        folder.Delete(recursive: true);
    }

    // di komputer biasa .NET menitipkan perantaranya ke penyimpanan sertifikat Windows, jadi cukup di GitHub
    [Fact(Skip = Machine.NeedsAdministrator, SkipUnless = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public async Task Certificate_in_between_is_sent_along()
    {
        await using var proxy = new WebProxyFixture();
        var port = UseHttps(proxy, ("a.pfx", ["a.id"]));
        var (pfx, middle, root) = TestCertificates.CreateChainedPfx("a.id");
        File.WriteAllBytes(proxy.PathOf("a.pfx"), pfx);
        try
        {
            await proxy.StartAsync();

            var isTrusted = false;
            await using var stream = await ConnectAsync(port);
            using var secure = new SslStream(stream);
            await secure.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "a.id",
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { root },
                    RevocationMode = X509RevocationMode.NoCheck
                },
                RemoteCertificateValidationCallback = (_, _, _, errors) => isTrusted = errors == SslPolicyErrors.None
            }, TestContext.Current.CancellationToken);
            Assert.True(isTrusted);
        }
        finally
        {
            foreach (var location in (StoreLocation[])[StoreLocation.LocalMachine, StoreLocation.CurrentUser])
            {
                using var store = new X509Store(StoreName.CertificateAuthority, location);
                store.Open(OpenFlags.ReadWrite);
                store.Remove(middle);
                store.Remove(root);
            }
        }
    }

    [Fact]
    public async Task Old_encryption_is_refused()
    {
        await using var proxy = new WebProxyFixture();
        var port = UseHttps(proxy, ("a.pfx", ["a.id"]));
        await proxy.StartAsync();
        await using var stream = await ConnectAsync(port);
        using var secure = new SslStream(stream, leaveInnerStreamOpen: false, (_, _, _, _) => true);

#pragma warning disable SYSLIB0039, CA5397
        await Assert.ThrowsAnyAsync<Exception>(() => secure.AuthenticateAsClientAsync("a.id", null, SslProtocols.Tls11, false));
#pragma warning restore SYSLIB0039, CA5397
    }

    private static int UseHttps(WebProxyFixture proxy, params (string File, string[] Names)[] certificates)
    {
        foreach (var (file, names) in certificates)
            File.WriteAllBytes(proxy.PathOf(file), TestCertificates.CreatePfx(names));

        var port = WebProxyFixture.FindFreePort();
        proxy.Web = proxy.Web with { HttpsPorts = [port], Certificates = [.. certificates.Select(c => c.File)] };
        return port;
    }

    private static async Task<string> ReadCertificateAsync(int port, string name)
    {
        await using var stream = await ConnectAsync(port);
        using var secure = new SslStream(stream, leaveInnerStreamOpen: false, (_, _, _, _) => true);
        await secure.AuthenticateAsClientAsync(name);
        return secure.RemoteCertificate!.Subject;
    }

    private static async Task<NetworkStream> ConnectAsync(int port)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
        return client.GetStream();
    }
}
