using System.Runtime.InteropServices;
using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Logging;
using GtpsGuard.Monitoring;
using GtpsGuard.Terminal;
using GtpsGuard.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GtpsGuard;

/// <summary>Merangkai semua bagian dan menjaganya sejak mulai sampai log terakhir tersimpan.</summary>
internal sealed class GuardApplication(ConfigStore config, ConsoleSession console)
{
    // Saat jendela ditutup, Windows memberi waktu sekitar 5 detik sebelum mematikan proses.
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly TimeProvider _time = TimeProvider.System;
    private readonly long _startedAt = TimeProvider.System.GetTimestamp();

    public async Task RunAsync(ConfigStartup startup)
    {
        using var screen = new BackgroundLineWriter(
            new ConsoleOutput(), _time, lost => $"({lost} baris tidak ditampilkan)");
        using var file = new BackgroundLineWriter(
            new RollingLogFile(ReadLogOptions, _time), _time,
            lost => LogLine.ForFile(NewEntry(LogLevel.Warning, $"{lost} baris log tidak tersimpan")));
        file.OutputFailed += error => screen.Post(
            LogLine.ForConsole(NewEntry(
                LogLevel.Error, $"Log tidak bisa ditulis ke {ReadLogOptions().Folder}, akan dicoba lagi", error)),
            important: true);

        using var host = BuildHost(file, screen);
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var logger = host.Services.GetRequiredService<ILogger<GuardApplication>>();
        var finished = new ManualResetEventSlim();

        void HoldUntilFinished(PosixSignalContext signal)
        {
            signal.Cancel = true;
            lifetime.StopApplication();
            finished.Wait(CloseTimeout);
        }

        using var windowClosed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, HoldUntilFinished);
        using var windowsShutdown = PosixSignalRegistration.Create(PosixSignal.SIGTERM, HoldUntilFinished);

        try
        {
            Announce(startup, logger);
            await host.RunAsync();
            logger.LogInformation("GTPS-GUARD berhenti");
        }
        catch (Exception error)
        {
            logger.LogCritical(error, "GTPS-GUARD berhenti karena error");
            throw;
        }
        finally
        {
            file.Dispose();
            screen.Dispose();
            finished.Set();
        }
    }

    private void Announce(ConfigStartup startup, ILogger logger)
    {
        logger.LogInformation(
            "GTPS-GUARD {Version} mulai di {Windows} dengan {Runtime}",
            AppVersion.Text, RuntimeInformation.OSDescription, RuntimeInformation.FrameworkDescription);

        switch (startup.Source)
        {
            case ConfigSource.NewDefault:
                logger.LogInformation("File pengaturan baru dibuat di {Path}", config.FilePath);
                break;

            case ConfigSource.LastGoodCopy:
                logger.LogWarning(
                    "{Path} tidak bisa dipakai, jadi salinan terakhir yang benar dipakai. Perbaiki lalu ketik reload",
                    config.FilePath);
                break;
        }

        foreach (var problem in startup.Problems)
            logger.LogWarning("Pengaturan perlu diperiksa: {Problem}", problem);

        if (startup.Source != ConfigSource.File && File.Exists(config.FilePath + ".txt"))
        {
            logger.LogWarning(
                "Ada file {Name}.txt. Windows menyembunyikan akhiran .txt, jadi ganti namanya menjadi {Name}",
                Path.GetFileName(config.FilePath), Path.GetFileName(config.FilePath));
        }

        logger.LogInformation(
            "Mode {Mode}. Ketik help untuk melihat daftar perintah", StatusText.Mode(config.Current.Mode));
    }

    private IHost BuildHost(BackgroundLineWriter file, BackgroundLineWriter screen)
    {
        // Builder kosong: tidak ikut membaca appsettings.json atau environment variable milik aplikasi lain.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());

        builder.Logging
            .SetMinimumLevel(LogLevel.Trace)
            .AddFilter("Microsoft", LogLevel.Warning)
            .AddProvider(new LineLoggerProvider(file, LogLine.ForFile, () => config.Current.Logging.Level, _time))
            .AddProvider(new LineLoggerProvider(screen, LogLine.ForConsole, () => config.Current.Logging.Level, _time));

        builder.Services
            .Configure<HostOptions>(options => options.ShutdownTimeout = ShutdownTimeout)
            .AddSingleton(_time)
            .AddSingleton<Func<GuardConfig>>(() => config.Current)
            .AddSingleton<ITrafficSource, WindowsTrafficSource>()
            .AddSingleton<TrafficMonitor>()
            .AddHostedService<MonitorService>()
            .AddHostedService(services => new StatusDisplayService(
                () => config.Current,
                () => services.GetRequiredService<TrafficMonitor>().Latest,
                console.SetTitle,
                line => screen.Post(line),
                _time,
                services.GetRequiredService<ILogger<StatusDisplayService>>()));

        builder.Services
            .AddSingleton<IGuardCommand>(services => new StatusCommand(
                () => ReadStatus(services.GetRequiredService<TrafficMonitor>())))
            .AddSingleton<IGuardCommand>(new ModeCommand(config))
            .AddSingleton<IGuardCommand>(services => new ReloadCommand(
                config, services.GetRequiredService<ILogger<ReloadCommand>>()))
            .AddSingleton<IGuardCommand>(services => new ExitCommand(
                services.GetRequiredService<IHostApplicationLifetime>().StopApplication))
            .AddSingleton<CommandDispatcher>()
            .AddHostedService(services => new ConsoleInputService(
                services.GetRequiredService<CommandDispatcher>(),
                line => screen.Post(line, important: true),
                services.GetRequiredService<ILogger<ConsoleInputService>>()));

        return builder.Build();
    }

    private GuardStatus ReadStatus(TrafficMonitor monitor) => new(
        config.Current, monitor.Latest, OpenUdpPorts.Read(), _time.GetElapsedTime(_startedAt),
        config.FilePath, ReadLogOptions().Folder);

    private LogFileOptions ReadLogOptions() =>
        LogFileOptions.From(config.Current.Logging, Path.GetDirectoryName(config.FilePath)!);

    private LogEntry NewEntry(LogLevel level, string message, Exception? error = null) =>
        new(_time.GetLocalNow(), level, "Log", message, error);
}
