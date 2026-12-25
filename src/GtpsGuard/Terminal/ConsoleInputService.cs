using GtpsGuard.Commands;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Terminal;

internal sealed class ConsoleInputService(
    CommandDispatcher dispatcher, Func<string?> readLine, bool isKeyboard, Action<string> writeLine,
    ILogger<ConsoleInputService> logger) : IHostedService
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
            while (true)
            {
                if (readLine() is { } line)
                {
                    var answer = dispatcher.Execute(line);
                    if (answer.Length > 0)
                        writeLine(answer);
                }
                else if (isKeyboard)
                {
                    // kepencet Ctrl+Z
                    Thread.Sleep(200);
                }
                else
                {
                    return;
                }
            }
        }
        catch (Exception error)
        {
            logger.LogError(error, "Perintah dari console tidak bisa dibaca lagi");
        }
    }
}
