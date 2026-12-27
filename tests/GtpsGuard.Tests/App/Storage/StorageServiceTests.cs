using GtpsGuard.Configuration;
using GtpsGuard.Protection;
using GtpsGuard.Tests.App.Web;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.App.Storage;

public class StorageServiceTests
{
    [Theory]
    [InlineData(StorageKind.Redis, false)]
    [InlineData(StorageKind.Redis, true)]
    [InlineData(StorageKind.Memcached, false)]
    [InlineData(StorageKind.Memcached, true)]
    public async Task Two_servers_share_their_bans(StorageKind kind, bool isSecure)
    {
        using var certificate = TestCertificates.Create("localhost");
        await using var remote = StorageGuard.StartServer(kind, "rahasia tes", certificate: isSecure ? certificate : null);
        await using var first = new StorageGuard(kind, remote.Port, "rahasia tes", isSecure);
        await using var second = new StorageGuard(kind, remote.Port, "rahasia tes", isSecure);
        await first.StartAsync();
        await second.StartAsync();

        first.Bans.Add(Addresses.Range("203.0.113.7"), "coba", TimeSpan.FromHours(1));
        await WebProxyFixture.UntilAsync(() => second.Bans.Active.Count == 1);
        second.Bans.Remove(Addresses.Range("203.0.113.7"));
        await WebProxyFixture.UntilAsync(() => first.Bans.Active.Count == 0);

        Assert.All(remote.Data, page => Assert.Equal(-1, page.Value.AsSpan().IndexOf("203.0.113"u8)));
        Assert.Contains("disamakan", first.Service.Status.Describe(DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData(StorageKind.Redis)]
    [InlineData(StorageKind.Memcached)]
    public async Task Selftest_writes_and_reads_something(StorageKind kind)
    {
        await using var remote = StorageGuard.StartServer(kind);
        await using var guard = new StorageGuard(kind, remote.Port);

        Assert.Equal(CheckOutcome.Passed, Assert.Single(await guard.Service.CheckAsync()).Outcome);
        Assert.StartsWith("gtpsguard:tes:", Assert.Single(remote.Data).Key);
    }

    [Fact]
    public async Task Last_changes_are_handed_over_when_the_program_stops()
    {
        await using var remote = new FakeRedis();
        await using var guard = new StorageGuard(StorageKind.Redis, remote.Port, syncSeconds: 60);
        await guard.StartAsync();

        guard.Bans.Add(Addresses.Range("203.0.113.7"), "coba");
        await guard.Service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Single(remote.Data);
    }

    [Fact]
    public async Task Storage_can_be_switched_with_a_reload()
    {
        await using var remote = new FakeRedis();
        await using var guard = new StorageGuard(StorageKind.Redis, remote.Port);
        await guard.StartAsync();

        guard.Settings = new StorageConfig();
        await WebProxyFixture.UntilAsync(() => guard.Service.Status.Kind == StorageKind.Memory);
        Assert.Empty(await guard.Service.CheckAsync());
    }

    public static bool HasRealServers => Environment.GetEnvironmentVariable("GTPSGUARD_TES_PENYIMPANAN") is not null;

    // server aslinya dinyalakan di GitHub Actions
    [Theory(Skip = "Perlu Redis dan Memcached asli, dijalankan di GitHub Actions", SkipUnless = nameof(HasRealServers))]
    [InlineData(StorageKind.Redis, 6390)]
    [InlineData(StorageKind.Memcached, 11311)]
    public async Task Real_server_understands_everything_we_say(StorageKind kind, int port)
    {
        await using var stranger = new StorageGuard(kind, port, "salah");
        await stranger.Service.StartAsync(TestContext.Current.CancellationToken);
        await WebProxyFixture.UntilAsync(() => stranger.Service.Status.Problem.Length > 0);
        Assert.Contains("password-nya salah", stranger.Service.Status.Problem);

        await using var first = new StorageGuard(kind, port, "rahasia-tes");
        await using var second = new StorageGuard(kind, port, "rahasia-tes");
        Assert.Equal(CheckOutcome.Passed, Assert.Single(await first.Service.CheckAsync()).Outcome);
        await first.StartAsync();
        await second.StartAsync();
        for (var i = 0; i < 3_000; i++)
            first.Bans.Add(Addresses.Range($"10.0.{i / 256}.{i % 256}"), "kebanyakan request web", TimeSpan.FromHours(1));

        await WebProxyFixture.UntilAsync(() => second.Bans.Active.Count == 3_000);
        second.Bans.Remove(Addresses.Range("10.0.0.0"));
        await WebProxyFixture.UntilAsync(() => first.Bans.Active.Count == 2_999);
    }
}
