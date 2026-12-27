using System.Collections.Concurrent;
using System.IO.Pipes;
using GtpsGuard.Commands;
using GtpsGuard.Hosting;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Control;

internal sealed class ControlService(
    CommandDispatcher dispatcher, TimeProvider time, ILogger<ControlService> logger, string pipeName = ControlPipe.Name)
    : SupervisedService(time, logger)
{
    private const int MostClients = 4;

    private static readonly TimeSpan Goodbye = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<Task, bool> _windows = new();
    private bool _isFirst = true;

    protected override async Task RunAsync(CancellationToken stopping)
    {
        using var seats = new SemaphoreSlim(MostClients);
        try
        {
            await AcceptAsync(seats, stopping);
        }
        finally
        {
            // yang ngetik exit masih nunggu jawabannya
            await Task.WhenAll(_windows.Keys).WaitAsync(Goodbye, CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task AcceptAsync(SemaphoreSlim seats, CancellationToken stopping)
    {
        while (true)
        {
            await seats.WaitAsync(stopping);
            var pipe = ControlPipe.Listen(pipeName, _isFirst);
            _isFirst = false;
            try
            {
                await pipe.WaitForConnectionAsync(stopping);
            }
            catch (IOException)
            {
                // jendelanya keburu ditutup, yang lain jangan ikut kena
                await pipe.DisposeAsync();
                seats.Release();
                continue;
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }

            var window = ServeAsync(pipe, seats, stopping);
            _windows[window] = true;
            _ = window.ContinueWith(done => _windows.TryRemove(done, out _), TaskScheduler.Default);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, SemaphoreSlim seats, CancellationToken stopping)
    {
        try
        {
            while (await ControlPipe.ReadAsync(pipe, stopping) is { } line)
            {
                logger.LogInformation("Perintah dari jendela lain: {Line}", line.ReplaceLineEndings(" "));
                await ControlPipe.WriteAsync(pipe, dispatcher.Execute(line), CancellationToken.None);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
        {
            // jendelanya ditutup
        }
        finally
        {
            await pipe.DisposeAsync();
            try
            {
                seats.Release();
            }
            catch (ObjectDisposedException)
            {
                // layanannya sudah berhenti duluan
            }
        }
    }
}
