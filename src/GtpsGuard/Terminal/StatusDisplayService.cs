using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Hosting;
using GtpsGuard.Monitoring;
using GtpsGuard.Protection;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Terminal;

internal sealed class StatusDisplayService(
    Func<GuardConfig> readConfig, Func<ProtectionSnapshot> readProtection, Func<MonitorSnapshot?> readTraffic,
    Action<string> setTitle, Action<string> writeLine, TimeProvider time, ILogger<StatusDisplayService> logger)
    : SupervisedService(time, logger)
{
    private readonly TimeProvider _time = time;

    protected override async Task RunAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
        var secondsSinceLine = 0;

        while (await timer.WaitForNextTickAsync(stopping))
        {
            var status = StatusText.OneLine(readProtection(), readTraffic());
            setTitle($"GTPS-GUARD | {status}");

            var pause = readConfig().Monitor.StatusEverySeconds;
            if (pause == 0 || ++secondsSinceLine < pause)
                continue;

            secondsSinceLine = 0;
            writeLine(status);
        }
    }
}
