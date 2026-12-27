namespace GtpsGuard.Control;

// jendela yang tersambung ke GTPS-GUARD yang sudah jalan
internal static class RemoteConsole
{
    private const int Success = 0;
    private const int Failure = 1;
    private const int NotReachable = 3;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    public static async Task<int> RunOnceAsync(string command) => await UseAsync(async ask =>
    {
        Console.WriteLine(await ask(command));
        return Success;
    }, "GTPS-GUARD tidak sedang jalan, jadi perintahnya tidak dikirim.");

    public static async Task<int> RunAsync() => await UseAsync(async ask =>
    {
        Console.WriteLine("GTPS-GUARD sudah berjalan di komputer ini, dan jendela ini tersambung ke sana.");
        Console.WriteLine("Ketik exit untuk menutup jendela ini saja. GTPS-GUARD tetap jalan.");
        Console.WriteLine();
        Console.WriteLine(await ask("status"));
        while (true)
        {
            if (!Console.IsInputRedirected)
                Console.Write("> ");
            if (Console.ReadLine() is not { } line || line.Trim().Equals("exit", StringComparison.OrdinalIgnoreCase))
                return Success;

            if (line.Trim().Length > 0)
                Console.WriteLine(await ask(line));
        }
    }, "GTPS-GUARD sudah berjalan di komputer ini, tapi jendela ini tidak bisa tersambung ke sana.");

    private static async Task<int> UseAsync(Func<Func<string, Task<string>>, Task<int>> work, string whenUnreachable)
    {
        try
        {
            await using var pipe = await ControlPipe.ConnectAsync(ControlPipe.Name, Patience, CancellationToken.None);
            return await work(async line =>
            {
                await ControlPipe.WriteAsync(pipe, line, CancellationToken.None);
                return await ControlPipe.ReadAsync(pipe, CancellationToken.None) ?? throw new IOException("diputus dari sana");
            });
        }
        catch (Exception error) when (error is TimeoutException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error is UnauthorizedAccessException
                ? $"{whenUnreachable} Jalankan jendela ini sebagai Administrator."
                : whenUnreachable);
            return NotReachable;
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            Console.Error.WriteLine("Sambungannya putus, sepertinya GTPS-GUARD berhenti.");
            return Failure;
        }
    }
}
