using System.Collections.Concurrent;
using GtpsGuard.Configuration;
using GtpsGuard.Monitoring;
using GtpsGuard.Terminal;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.App;

public class StatusDisplayServiceTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly ConcurrentQueue<string> _titles = [];
    private readonly ConcurrentQueue<string> _lines = [];

    [Theory]
    [InlineData(5, 4)]
    [InlineData(0, 0)]
    public async Task Title_follows_every_second_and_the_line_follows_the_configured_pause(int everySeconds, int expectedLines)
    {
        var config = new GuardConfig { Monitor = new MonitorConfig { StatusEverySeconds = everySeconds } };
        var snapshot = new MonitorSnapshot(new TrafficRates(1_234, 5.6, 7), IsUnderAttack: false);
        using var service = new StatusDisplayService(
            () => config, () => snapshot, _titles.Enqueue, _lines.Enqueue, _time, new ListLogger<StatusDisplayService>());

        await service.StartAsync(TestContext.Current.CancellationToken);
        for (var second = 1; second <= 20; second++)
        {
            await WaitUntil(() => _titles.Count == second - 1);
            await AdvanceUntil(() => _titles.Count == second);
        }

        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.All(_titles, title => Assert.Equal(
            "GTPS-GUARD | MONITOR | UDP 1.234 paket/dtk | masuk 5,6 Mbps | TCP 7 | tidak ada serangan", title));
        Assert.Equal(expectedLines, _lines.Count);
    }

    // Timer baru terdaftar sesaat setelah layanan mulai, jadi waktu dimajukan sedikit demi sedikit.
    private Task AdvanceUntil(Func<bool> condition) => WaitUntil(condition, () => _time.Advance(TimeSpan.FromMilliseconds(250)));

    private static async Task WaitUntil(Func<bool> condition, Action? step = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Kondisi tidak tercapai dalam 5 detik.");
            step?.Invoke();
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }
}
