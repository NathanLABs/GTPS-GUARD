using GtpsGuard.Hosting;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Monitoring;

internal sealed class MonitorService(TrafficMonitor monitor, TimeProvider time, ILogger<MonitorService> logger)
    : SupervisedService(time, logger)
{
    private readonly TimeProvider _time = time;

    protected override async Task RunAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
        do
        {
            monitor.Tick();
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }
}
