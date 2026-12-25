using GtpsGuard.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Terminal;

/// <summary>Membaca perintah yang diketik. Memakai thread sendiri karena ReadLine tidak bisa dibatalkan.</summary>
internal sealed class ConsoleInputService(
    CommandDispatcher dispatcher, Action<string> writeLine, ILogger<ConsoleInputService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        new Thread(ReadCommands) { IsBackground = true, Name = "Perintah console" }.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void ReadCommands()
    {
        try
        {
            // Null berarti tidak ada keyboard atau isi input sudah habis. Aplikasi tetap berjalan tanpa perintah.
            while (Console.In.ReadLine() is { } line)
            {
                var answer = dispatcher.Execute(line);
                if (answer.Length > 0)
                    writeLine(answer);
            }
        }
        catch (Exception error)
        {
            logger.LogError(error, "Perintah dari console tidak bisa dibaca lagi");
        }
    }
}
