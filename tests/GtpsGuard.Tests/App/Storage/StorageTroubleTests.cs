using GtpsGuard.Configuration;
using GtpsGuard.Protection;
using GtpsGuard.Tests.App.Web;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.App.Storage;

public class StorageTroubleTests
{
    [Theory]
    [InlineData(StorageKind.Redis)]
    [InlineData(StorageKind.Memcached)]
    public async Task Bans_keep_working_while_the_storage_is_down_and_arrive_when_it_is_back(StorageKind kind)
    {
        var port = WebProxyFixture.FindFreePort();
        await using var guard = new StorageGuard(kind, port);
        guard.Bans.Add(Addresses.Range("203.0.113.7"), "coba", TimeSpan.FromHours(1));
        await guard.Service.StartAsync(TestContext.Current.CancellationToken);
        await WebProxyFixture.UntilAsync(() => guard.Service.Status.Problem.Length > 0);

        Assert.Equal("tidak bisa dihubungi", guard.Service.Status.Problem);
        Assert.Single(guard.Bans.Active);
        await Task.Delay(1_500, TestContext.Current.CancellationToken);
        Assert.Single(guard.Logger.MessagesAt(LogLevel.Warning));

        await using (var remote = StorageGuard.StartServer(kind, port: port))
        {
            await WebProxyFixture.UntilAsync(() => guard.Service.Status is { Problem: "", SyncedAt: not null });
            Assert.NotEmpty(remote.Data);
        }

        await WebProxyFixture.UntilAsync(() => guard.Service.Status.Problem.Length > 0);
        Assert.Single(guard.Bans.Active);
        Assert.Equal(2, guard.Logger.MessagesAt(LogLevel.Warning).Count());
    }

    [Theory]
    [InlineData(StorageKind.Redis, "salah")]
    [InlineData(StorageKind.Redis, null)]
    [InlineData(StorageKind.Memcached, "salah")]
    public async Task Wrong_password_is_named_as_the_problem(StorageKind kind, string? password)
    {
        await using var remote = StorageGuard.StartServer(kind, "rahasia tes");
        await using var guard = new StorageGuard(kind, remote.Port, password);
        await guard.Service.StartAsync(TestContext.Current.CancellationToken);

        await WebProxyFixture.UntilAsync(() => guard.Service.Status.Problem.Length > 0);

        Assert.Contains("password-nya salah", guard.Service.Status.Problem);
        var check = Assert.Single(await guard.Service.CheckAsync());
        Assert.Equal((CheckOutcome.Warning, false), (check.Outcome, check.IsRequired));
        Assert.Contains("--secret storage-password", check.Solution);
    }

    [Theory]
    [InlineData("HTTP/1.1 400 Bad Request\r\n", "tidak dikenal")]
    [InlineData("SERVER_ERROR object too large for cache\r\n", "-I")]
    [InlineData("VALUE a 0 999999999\r\n", "tidak dikenal")]
    [InlineData("", "tidak menjawab")]
    public async Task Strange_memcached_answer_is_explained(string answer, string expected)
    {
        await using var remote = new FakeMemcached { StrangeAnswer = answer };
        await using var guard = new StorageGuard(StorageKind.Memcached, remote.Port);

        await guard.Service.StartAsync(TestContext.Current.CancellationToken);
        await WebProxyFixture.UntilAsync(() => guard.Service.Status.Problem.Length > 0);

        Assert.Contains(expected, guard.Service.Status.Problem);
    }
}
