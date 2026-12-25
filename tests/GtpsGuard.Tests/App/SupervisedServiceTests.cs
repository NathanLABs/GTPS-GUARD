using GtpsGuard.Hosting;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.App;

public class SupervisedServiceTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly ListLogger<SupervisedServiceTests> _logger = new();

    [Fact]
    public async Task Failing_work_is_logged_and_started_again()
    {
        using var service = new Worker(_time, _logger, failures: 2);

        await service.StartAsync(TestContext.Current.CancellationToken);
        await AdvanceUntil(() => service.Runs == 3);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, _logger.MessagesAt(LogLevel.Error).Count());
        Assert.True(service.ExecuteTask?.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Pause_grows_while_the_work_keeps_failing()
    {
        using var service = new Worker(_time, _logger, failures: int.MaxValue);
        var start = _time.GetUtcNow();

        await service.StartAsync(TestContext.Current.CancellationToken);
        await AdvanceUntil(() => service.Runs == 6);
        await service.StopAsync(TestContext.Current.CancellationToken);

        // 5 + 10 + 20 + 40 + 80 detik
        Assert.InRange((_time.GetUtcNow() - start).TotalSeconds, 155, 400);
    }

    [Fact]
    public async Task Stopping_during_the_pause_ends_quietly()
    {
        using var service = new Worker(_time, _logger, failures: int.MaxValue);

        await service.StartAsync(TestContext.Current.CancellationToken);
        await AdvanceUntil(() => service.Runs >= 1);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.True(service.ExecuteTask?.IsCompletedSuccessfully);
    }

    private async Task AdvanceUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Kondisi tidak tercapai dalam 5 detik.");
            await Task.Delay(1, TestContext.Current.CancellationToken);
            if (!condition())
                _time.Advance(TimeSpan.FromSeconds(1));
        }
    }

    private sealed class Worker(TimeProvider time, ILogger logger, int failures) : SupervisedService(time, logger)
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        protected override Task RunAsync(CancellationToken stopping) =>
            Interlocked.Increment(ref _runs) <= failures
                ? throw new InvalidOperationException("sengaja gagal")
                : Task.Delay(Timeout.Infinite, stopping);
    }
}
