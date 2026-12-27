using System.Security.Cryptography;
using GtpsGuard.Configuration;
using GtpsGuard.Control;
using GtpsGuard.Firewall;
using GtpsGuard.Hosting;
using GtpsGuard.Protection;
using GtpsGuard.Terminal;
using GtpsGuard.Web;
using GtpsGuard.Windows;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.Abstractions;

namespace GtpsGuard;

internal static class Program
{
    private const int Success = 0;
    private const int Failure = 1;
    private const int InvalidSettings = 2;
    private const int AlreadyRunning = 3;

    private static async Task<int> Main(string[] args)
    {
        CrashDialogs.Disable();
        using var console = new ConsoleSession();

        var isService = WindowsServiceHelpers.IsWindowsService();
        var options = StartupOptions.Parse(args, AppContext.BaseDirectory);
        using var failure = isService ? new ServiceFailureNote(options.ConfigPath) : null;
        var exitCode = await RunAsync(options, console, isService);
        failure?.Finish(exitCode);
        if (exitCode != Success)
            console.WaitIfWindowWouldClose();

        return exitCode;
    }

    private static async Task<int> RunAsync(StartupOptions options, ConsoleSession console, bool isService)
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

            // boleh sambil GTPS-GUARD jalan, soalnya cuma nulis satu file
            case StartupAction.SetSecret:
                return SetSecret(options, console);

            case StartupAction.ImportPem:
                return ImportPem(options);

            case StartupAction.HashPassword:
                return MakePasswordHash(console);

            case StartupAction.SendCommand:
                return await RemoteConsole.RunOnceAsync(options.Command);
        }

        using var instance = SingleInstance.TryAcquire(@"Global\GTPS-GUARD");
        if (instance is null)
        {
            if (options.Action == StartupAction.Run && !isService)
                return await RemoteConsole.RunAsync();

            Console.Error.WriteLine("GTPS-GUARD sudah berjalan di komputer ini, jadi yang ini tidak dijalankan.");
            return AlreadyRunning;
        }

        if (options.Action == StartupAction.CleanUp)
            return CleanUp();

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

        var state = StateStore.Open(Path.ChangeExtension(options.ConfigPath, ".state.json"), out var stateProblems);
        try
        {
            await new GuardApplication(config, state, console, isService)
                .RunAsync(startup with { Problems = [.. startup.Problems, .. stateProblems] });
            return Success;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"GTPS-GUARD berhenti karena error: {error.Message}");
            return Failure;
        }
    }

    private static int SetSecret(StartupOptions options, ConsoleSession console)
    {
        var description = SecretStore.Known[options.SecretName];
        Console.Write($"Ketik {description}, lalu Enter. Tulisannya tidak akan kelihatan. Kosongkan untuk menghapus: ");
        var value = console.ReadHidden();
        Console.WriteLine();
        if (options.SecretName == SecretStore.StorageKey && value.Length is > 0 and < 12)
        {
            Console.Error.WriteLine("Kalimatnya minimal 12 huruf.");
            return Failure;
        }

        try
        {
            new SecretStore(SecretStore.PathFor(options.ConfigPath)).Write(options.SecretName, value);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Tidak bisa disimpan: {Wording.Reason(error)}. Jalankan lagi sebagai Administrator.");
            return Failure;
        }

        Console.WriteLine(value.Length == 0 ? $"{options.SecretName} sudah dihapus." : $"{options.SecretName} sudah disimpan.");
        if (Environment.GetEnvironmentVariable(SecretStore.VariableFor(options.SecretName)) is { Length: > 0 })
            Console.WriteLine($"Tapi environment variable {SecretStore.VariableFor(options.SecretName)} masih ada, dan itu yang dipakai.");
        return Success;
    }

    private static int MakePasswordHash(ConsoleSession console)
    {
        Console.Write("Ketik password untuk halaman itu, lalu Enter. Tulisannya tidak akan kelihatan: ");
        var password = console.ReadHidden();
        Console.WriteLine();
        if (password.Length < 8)
        {
            Console.Error.WriteLine("Password minimal 8 huruf.");
            return Failure;
        }

        Console.WriteLine("Tempel ini di web.protectedAreas, di belakang nama penggunanya:");
        Console.WriteLine($"\"{PasswordHash.Create(password)}\"");
        return Success;
    }

    private static int ImportPem(StartupOptions options)
    {
        var name = Path.GetFileNameWithoutExtension(options.PemCertificate) + ".pfx";
        var target = Path.Combine(Path.GetDirectoryName(options.ConfigPath)!, name);
        try
        {
            // password yang sudah ada dipakai lagi, siapa tahu masih ada .pfx lain
            var secrets = new SecretStore(SecretStore.PathFor(options.ConfigPath));
            var password = secrets.Read(SecretStore.CertificatePassword) ?? RandomNumberGenerator.GetHexString(32);
            var pfx = PemCertificate.ToPfx(options.PemCertificate, options.PemKey, password);
            secrets.Write(SecretStore.CertificatePassword, password);
            File.WriteAllBytes(target, pfx);
        }
        catch (CertificateProblem error)
        {
            Console.Error.WriteLine($"Tidak bisa diubah: {error.Message}. {error.Solution}.");
            return Failure;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Tidak bisa disimpan: {Wording.Reason(error)}. Jalankan lagi sebagai Administrator.");
            return Failure;
        }

        Console.WriteLine($"{target} sudah dibuat dan password-nya sudah disimpan.");
        Console.WriteLine($"Isi web.certificates di file pengaturan dengan [\"{name}\"], lalu ketik reload.");
        return Success;
    }

    private static int CleanUp()
    {
        var rules = new FirewallSync(new WindowsFirewall(), NullLogger.Instance);
        try
        {
            var removed = rules.RemoveAll();
            if (rules.Count == 0)
            {
                Console.WriteLine(removed == 0
                    ? "Tidak ada aturan firewall buatan GTPS-GUARD."
                    : $"{removed} aturan firewall buatan GTPS-GUARD sudah dihapus.");
                return Success;
            }

            Console.Error.WriteLine($"{rules.Count} aturan firewall belum bisa dihapus. Jalankan lagi sebagai Administrator.");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Aturan firewall tidak bisa dibaca: {Wording.Reason(error)}.");
        }

        return Failure;
    }
}
