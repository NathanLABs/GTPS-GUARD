using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Hosting;
using GtpsGuard.Monitoring;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Terminal;

/// <summary>Menampilkan trafik di judul jendela setiap detik, dan sebagai baris biasa setiap beberapa detik.</summary>
internal sealed class StatusDisplayService(
    Func<GuardConfig> readConfig, Func<MonitorSnapshot?> readSnapshot, Action<string> setTitle, Action<string> writeLine,
    TimeProvider time, ILogger<StatusDisplayService> logger) : SupervisedService(time, logger)
{
    private readonly TimeProvider _time = time;

    protected override async Task RunAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
        var secondsSinceLine = 0;

        while (await timer.WaitForNextTickAsync(stopping))
        {
            var config = readConfig();
            var status = StatusText.OneLine(config, readSnapshot());
            setTitle($"GTPS-GUARD | {status}");

            var pause = config.Monitor.StatusEverySeconds;
            if (pause == 0 || ++secondsSinceLine < pause)
                continue;

            secondsSinceLine = 0;
            writeLine(status);
        }
    }
}
