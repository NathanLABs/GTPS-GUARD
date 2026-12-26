using GtpsGuard.Hosting;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Filtering;

internal sealed record LoopPlan(string Filter, PortFlags Flags);

internal sealed record PacketLoop(Action Run, Func<TimeSpan>? ReadTimeAway = null);

internal abstract class PacketLoopService(
    IPacketDriver driver, Action kill, TimeProvider time, ILogger logger, TimeSpan? firstPause, TimeSpan? healthyAfter = null)
    : SupervisedService(time, logger)
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TimeToFinish = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time = time;
    private readonly TimeSpan _firstPause = firstPause ?? TimeSpan.FromSeconds(5);
    private readonly TimeSpan _healthyAfter = healthyAfter ?? LongestPause;

    // null = gak perlu jalan
    protected abstract LoopPlan? ReadPlan();

    protected abstract PacketLoop CreateLoop(LoopPlan plan, IPacketPort port);

    protected abstract void OnIdle();

    protected abstract void OnRunning(LoopPlan plan);

    protected abstract void OnFailed(Exception error);

    protected virtual void OnStuck()
    {
    }

    protected virtual void OnClosed()
    {
    }

    protected sealed override async Task RunAsync(CancellationToken stopping)
    {
        var pause = _firstPause;
        while (!stopping.IsCancellationRequested)
        {
            var plan = ReadPlan();
            if (plan is null)
            {
                OnIdle();
                await Wait(CheckEvery, stopping);
                continue;
            }

            var startedAt = _time.GetTimestamp();
            try
            {
                await RunLoopAsync(plan, stopping);
                pause = _firstPause;
            }
            catch (Exception error)
            {
                if (_time.GetElapsedTime(startedAt) > _healthyAfter)
                    pause = _firstPause;

                OnFailed(error);
                for (var waited = TimeSpan.Zero; waited < pause && IsWanted(plan, stopping); waited += CheckEvery)
                    await Wait(CheckEvery, stopping);

                pause = pause * 2 < LongestPause ? pause * 2 : LongestPause;
            }
        }
    }

    private async Task RunLoopAsync(LoopPlan plan, CancellationToken stopping)
    {
        var port = driver.Open(plan.Filter, plan.Flags);
        var running = Task.CompletedTask;
        var stuck = new TaskCompletionSource();

        // mulai baris ini paket game ketahan kalau gak ada yang baca, jadi semua jalan keluar harus nutup port
        try
        {
            if (!IsWanted(plan, stopping))
                return;

            var loop = CreateLoop(plan, port);
            using var watchdog = loop.ReadTimeAway is { } readTimeAway
                ? new Watchdog(port, readTimeAway, stuck.SetResult, kill, TimeToFinish)
                : null;
            running = Start(loop.Run);
            OnRunning(plan);

            while (IsWanted(plan, stopping) && !running.IsCompleted && !stuck.Task.IsCompleted)
                await Wait(CheckEvery, stopping);

            if (stuck.Task.IsCompleted)
            {
                OnStuck();
                throw new IOException("filter macet lebih dari 1 detik dan dilepas paksa, jadi paket sempat lewat tanpa disaring");
            }

            if (running.IsCompletedSuccessfully && IsWanted(plan, stopping))
                throw new IOException("sambungan ke driver terputus");
        }
        finally
        {
            try
            {
                port.StopReceiving();
                if (!stuck.Task.IsCompleted)
                    await Task.WhenAny(running, Task.Delay(TimeToFinish, CancellationToken.None));
            }
            finally
            {
                port.Dispose();
                OnClosed();
            }
        }

        if (running.IsCompleted)
            await running;
    }

    private bool IsWanted(LoopPlan plan, CancellationToken stopping) =>
        !stopping.IsCancellationRequested && ReadPlan() == plan;

    private static async Task Wait(TimeSpan duration, CancellationToken stopping) =>
        await Task.Delay(duration, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    private Task Start(Action run)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                run();
                done.SetResult();
            }
            catch (Exception error)
            {
                done.SetException(error);
            }
        })
        { IsBackground = true, Name = GetType().Name, Priority = ThreadPriority.Highest }.Start();
        return done.Task;
    }
}
