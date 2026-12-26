using GtpsGuard.Configuration;
using GtpsGuard.Terminal;
using GtpsGuard.Windows;

namespace GtpsGuard;

internal static class Program
{
    private const int Success = 0;
    private const int Failure = 1;
    private const int InvalidSettings = 2;
    private const int AlreadyRunning = 3;

    private static async Task<int> Main(string[] args)
    {
        using var console = new ConsoleSession();

        var exitCode = await RunAsync(StartupOptions.Parse(args, AppContext.BaseDirectory), console);
        if (exitCode != Success)
            console.WaitIfWindowWouldClose();

        return exitCode;
    }

    private static async Task<int> RunAsync(StartupOptions options, ConsoleSession console)
    {
        switch (options.Action)
        {
            case StartupAction.ShowHelp:
                Console.WriteLine(StartupOptions.Usage);
                return Success;

            case StartupAction.ShowVersion:
                Console.WriteLine($"GTPS-GUARD {AppVersion.Text}");
                return Success;

            case StartupAction.Reject:
                Console.Error.WriteLine(options.Message);
                Console.Error.WriteLine();
                Console.Error.WriteLine(StartupOptions.Usage);
                return InvalidSettings;
        }

        using var instance = SingleInstance.TryAcquire(@"Global\GTPS-GUARD");
        if (instance is null)
        {
            Console.Error.WriteLine("GTPS-GUARD sudah berjalan di komputer ini, jadi yang ini tidak dijalankan.");
            return AlreadyRunning;
        }

        var startup = ConfigStore.Open(options.ConfigPath, RdpPorts.Read);
        if (startup.Store is not { } config)
        {
            Console.Error.WriteLine(startup.Source == ConfigSource.NewDefault
                ? $"{options.ConfigPath} tidak bisa dibuat. Periksa apakah drive dan foldernya ada. Kalau ada, pakai folder lain seperti C:\\GTPS-GUARD atau jalankan sebagai Administrator."
                : $"GTPS-GUARD tidak dijalankan karena {options.ConfigPath} belum benar. Yang perlu diperbaiki:");
            foreach (var problem in startup.Problems)
                Console.Error.WriteLine($"  - {problem}");
            return InvalidSettings;
        }

        try
        {
            await new GuardApplication(config, console).RunAsync(startup);
            return Success;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"GTPS-GUARD berhenti karena error: {error.Message}");
            return Failure;
        }
    }
}
