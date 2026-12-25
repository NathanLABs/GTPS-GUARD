using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Hosting;

/// <summary>
/// Layanan latar yang memulai ulang dirinya bila error. Tanpa ini, satu error kecil akan menghentikan
/// seluruh aplikasi, dan Windows menganggapnya berhenti normal sehingga tidak dinyalakan lagi.
/// </summary>
internal abstract class SupervisedService(TimeProvider time, ILogger logger) : BackgroundService
{
    private static readonly TimeSpan ShortestPause = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(5);

    protected abstract Task RunAsync(CancellationToken stopping);

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pause = ShortestPause;
        while (!stoppingToken.IsCancellationRequested)
        {
            var startedAt = time.GetTimestamp();
            try
            {
                await RunAsync(stoppingToken);
                return;
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                // Sempat berjalan lama berarti ini masalah baru, bukan kelanjutan yang tadi.
                if (time.GetElapsedTime(startedAt) > LongestPause)
                    pause = ShortestPause;

                logger.LogError(
                    error, "{Service} bermasalah dan dicoba lagi dalam {Pause}", GetType().Name, Wording.Duration(pause));
            }

            await Task.Delay(pause, time, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            pause = pause * 2 < LongestPause ? pause * 2 : LongestPause;
        }
    }
}
