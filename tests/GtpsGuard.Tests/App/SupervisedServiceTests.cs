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

        // 5 + 10 + 20 + 40 + 80
        Assert.InRange((_time.GetUtcNow() - start).TotalSeconds, 155, 400);
    }

    [Fact]
    public async Task Pause_is_short_again_after_a_long_healthy_run()
    {
        using var service = new Worker(_time, _logger, failures: int.MaxValue, workFor: run =>
            run == 4 ? TimeSpan.FromMinutes(10) : TimeSpan.Zero);

        await service.StartAsync(TestContext.Current.CancellationToken);
        await AdvanceUntil(() => _logger.Entries.Count == 4, TimeSpan.FromSeconds(30));
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Contains("20 detik", _logger.Entries[2].Message);
        Assert.Contains("dalam 5 detik", _logger.Entries[3].Message);
    }

    [Fact]
    public async Task Pause_never_exceeds_five_minutes()
    {
        using var service = new Worker(_time, _logger, failures: int.MaxValue);

        await service.StartAsync(TestContext.Current.CancellationToken);
        await AdvanceUntil(() => _logger.Entries.Count == 10, TimeSpan.FromSeconds(30));
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Contains("dalam 5 menit", _logger.Entries[9].Message);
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

    private async Task AdvanceUntil(Func<bool> condition, TimeSpan? step = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Kondisi tidak tercapai dalam 30 detik.");
            await Task.Delay(1, TestContext.Current.CancellationToken);
            if (!condition())
                _time.Advance(step ?? TimeSpan.FromSeconds(1));
        }
    }

    private sealed class Worker(TimeProvider time, ILogger logger, int failures, Func<int, TimeSpan>? workFor = null)
        : SupervisedService(time, logger)
    {
        private readonly TimeProvider _time = time;
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        protected override async Task RunAsync(CancellationToken stopping)
        {
            var run = Interlocked.Increment(ref _runs);
            if (run > failures)
                await Task.Delay(Timeout.Infinite, stopping);

            if (workFor?.Invoke(run) is { Ticks: > 0 } duration)
                await Task.Delay(duration, _time, stopping);

            throw new InvalidOperationException("sengaja gagal");
        }
    }
}
