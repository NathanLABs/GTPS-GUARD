using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using GtpsGuard.Bans;
using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Control;
using GtpsGuard.Discord;
using GtpsGuard.Filtering;
using GtpsGuard.Firewall;
using GtpsGuard.Logging;
using GtpsGuard.Monitoring;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using GtpsGuard.Reports;
using GtpsGuard.Storage;
using GtpsGuard.Terminal;
using GtpsGuard.Web;
using GtpsGuard.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;

namespace GtpsGuard;

internal sealed class GuardApplication(ConfigStore config, StateStore state, ConsoleSession console, bool isService)
{
    public const string ServiceName = "GTPS-GUARD";

    // windows cuma ngasih ~5 detik pas jendela ditutup
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);

    private readonly TimeProvider _time = TimeProvider.System;
    private readonly long _startedAt = TimeProvider.System.GetTimestamp();

    public async Task RunAsync(ConfigStartup startup)
    {
        using var screen = new BackgroundLineWriter(
            new ConsoleOutput(), _time, lost => $"({lost} baris tidak ditampilkan)");
        using var file = new BackgroundLineWriter(
            new RollingLogFile(() => config.LogFile, _time), _time,
            lost => LogLine.ForFile(NewEntry(LogLevel.Warning, $"Ada log yang hilang, paling banyak {lost} baris")));
        file.OutputFailed += error => screen.Post(
            LogLine.ForConsole(NewEntry(
                LogLevel.Error, $"Log tidak bisa ditulis ke {config.LogFile.Folder}, akan dicoba lagi", error)),
            important: true);

        using var puzzles = new BackgroundLineWriter(
            new RollingLogFile(() => config.LogFile, _time, "puzzle"), _time, lost => $"({lost} baris tidak dicatat)");

        using var host = BuildHost(file, screen, puzzles);
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var logger = host.Services.GetRequiredService<ILogger<GuardApplication>>();
        var finished = new ManualResetEventSlim();

        void HoldUntilFinished(PosixSignalContext signal)
        {
            signal.Cancel = true;
            lifetime.StopApplication();
            finished.Wait(CloseTimeout);
        }

        // layanan dapat kabar berhentinya dari Windows lewat jalur lain
        using var windowClosed = isService ? null : PosixSignalRegistration.Create(PosixSignal.SIGHUP, HoldUntilFinished);
        using var windowsShutdown = isService ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM, HoldUntilFinished);

        try
        {
            Announce(startup, host.Services.GetRequiredService<ModeController>(), logger);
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
            puzzles.Dispose();
            screen.Dispose();
            finished.Set();
        }
    }

    private void Announce(ConfigStartup startup, ModeController modes, ILogger logger)
    {
        logger.LogInformation(
            "GTPS-GUARD {Version} mulai di {Windows} dengan {Runtime}",
            AppVersion.Text, RuntimeInformation.OSDescription, RuntimeInformation.FrameworkDescription);

        switch (startup.Source)
        {
            case ConfigSource.NewDefault:
                logger.LogInformation("File pengaturan baru dibuat di {Path}", config.FilePath);
                break;

            case ConfigSource.Restored:
                logger.LogWarning(
                    "{Path} tidak ada, jadi dikembalikan dari {Copy}", config.FilePath, config.LastGoodName);
                break;

            case ConfigSource.LastGoodCopy:
                logger.LogWarning(
                    "{Path} tidak bisa dipakai, jadi salinan terakhir yang benar dipakai. Perbaiki lalu ketik reload",
                    config.FilePath);
                break;
        }

        foreach (var problem in startup.Problems)
            logger.LogWarning("Pengaturan perlu diperiksa: {Problem}", problem);

        var mode = modes.Current;
        logger.LogInformation("Mode {Mode}. Ketik help untuk melihat daftar perintah", StatusText.Mode(mode));

        if (mode != config.Current.Mode && !state.IsDamaged)
            logger.LogInformation("Itu mode yang terakhir dipakai. Di {Path} tertulis mode yang lain", config.FilePath);

        if (modes.ConfirmTimeLeft is { } left)
        {
            logger.LogWarning(
                "Mode protect belum dikonfirmasi. Ketik confirm dalam {Left}, kalau tidak mode kembali ke monitor",
                Wording.TimeLeft(left));
        }
    }

    private IHost BuildHost(BackgroundLineWriter file, BackgroundLineWriter screen, BackgroundLineWriter puzzles)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());

        // AspNetCore dan Yarp nyatet tiap request, pas diserang bisa jutaan baris
        builder.Logging
            .SetMinimumLevel(LogLevel.Trace)
            .AddFilter("Microsoft", LogLevel.Warning)
            .AddFilter("Microsoft.AspNetCore", LogLevel.None)
            .AddFilter("Yarp", LogLevel.None)
            .AddFilter<EventLogLoggerProvider>("", LogLevel.Critical)
            .AddProvider(new LineLoggerProvider(file, LogLine.ForFile, () => config.Current.Logging.Level, _time))
            .AddProvider(new LineLoggerProvider(screen, LogLine.ForConsole, () => config.Current.Logging.Level, _time));

        builder.Services
            .Configure<HostOptions>(options =>
            {
                options.ShutdownTimeout = ShutdownTimeout;
                options.ServicesStopConcurrently = true;
            })
            .AddSingleton(_time)
            .AddSingleton(config)
            .AddSingleton(state)
            .AddSingleton<Func<GuardConfig>>(() => config.Current);

        if (isService)
            builder.Services.AddWindowsService(options => options.ServiceName = ServiceName);

        AddProtection(builder.Services);
        AddWeb(builder.Services, puzzles);
        AddMonitoring(builder.Services, screen);
        AddCommands(builder.Services, file, screen);
        return builder.Build();
    }

    private void AddProtection(IServiceCollection services) => services
        .AddSingleton<UdpFilterHost>()
        .AddSingleton<IPacketDriver, WinDivertDriver>()
        .AddSingleton<IFirewall, WindowsFirewall>()
        .AddSingleton(new BanList(() => config.Current.Ban, _time))
        .AddSingleton<AccessRules>()
        .AddSingleton(s => new ModeController(
            () => config.Current, File.GetLastWriteTimeUtc(config.FilePath), state, _time,
            s.GetRequiredService<ILogger<ModeController>>()))
        .AddSingleton<Func<GuardMode>>(s => () => s.GetRequiredService<ModeController>().Current)
        .AddSingleton<Func<(GuardMode, FilterState)>>(s => () =>
            (s.GetRequiredService<ModeController>().Current, s.GetRequiredService<UdpFilterHost>().Status.State))
        .AddSingleton<Func<bool>>(s => () => s.GetRequiredService<ModeController>().Current == GuardMode.Protect)
        .AddSingleton(s => new ProtectionChecks(
            config, s.GetRequiredService<IPacketDriver>(), s.GetRequiredService<IFirewall>(),
            () => Environment.IsPrivilegedProcess, OpenUdpPorts.Read, RdpPorts.Read,
            () =>
            [
                CheckService(),
                .. s.GetRequiredService<WebChecks>().RunAsync().GetAwaiter().GetResult(),
                .. s.GetRequiredService<StorageService>().CheckAsync().GetAwaiter().GetResult(),
                .. s.GetRequiredService<DiscordService>().CheckAsync().GetAwaiter().GetResult()
            ]))
        .AddSingleton<StorageService>()
        .AddHostedService(s => s.GetRequiredService<StorageService>())
        .AddSingleton(s => new ProtectGate(
            s.GetRequiredService<ModeController>(), s.GetRequiredService<ProtectionChecks>().Run))
        .AddSingleton(s => new FirewallService(
            s.GetRequiredService<IFirewall>(), s.GetRequiredService<AccessRules>(), () => config.Current,
            s.GetRequiredService<Func<bool>>(),
            () => s.GetRequiredService<WebProxyHost>().Status.State == WebState.Running, RdpPorts.Read, _time, s.GetRequiredService<ILogger<FirewallService>>()))
        .AddSingleton(s => new ProtectionService(
            s.GetRequiredService<UdpFilterHost>(), s.GetRequiredService<AccessRules>(),
            s.GetRequiredService<ModeController>(), s.GetRequiredService<BanList>(),
            () => s.GetRequiredService<FirewallService>().Status, () => s.GetRequiredService<WebProxyHost>().Snapshot,
            () => config.Current, _time,
            s.GetRequiredService<ILogger<ProtectionService>>()))
        .AddHostedService(s => s.GetRequiredService<ProtectionService>())
        .AddHostedService(s => s.GetRequiredService<FirewallService>())
        .AddHostedService(s => new ReplyWatchService(
            s.GetRequiredService<IPacketDriver>(), s.GetRequiredService<UdpFilterHost>(), () => config.Current, _time,
            s.GetRequiredService<ILogger<ReplyWatchService>>()))
        .AddHostedService(s => new UdpFilterService(
            s.GetRequiredService<IPacketDriver>(), s.GetRequiredService<UdpFilterHost>(), () => config.Current,
            s.GetRequiredService<Func<bool>>(), kill: Process.GetCurrentProcess().Kill, _time,
            s.GetRequiredService<ILogger<UdpFilterService>>()));

    private void AddWeb(IServiceCollection services, BackgroundLineWriter puzzles) => services
        .AddSingleton<WebProxyHost>()
        .AddSingleton<AttackMode>()
        .AddSingleton<PasswordGate>()
        .AddSingleton<PuzzleGate>()
        .AddSingleton<UnderAttackPage>()
        .AddSingleton(new PuzzleLog(line => puzzles.Post(line), () => config.Current, _time))
        .AddSingleton(s => new Lazy<PuzzleBook>(() => new PuzzleBook(
            s.GetRequiredService<SecretStore>().ReadOrCreateKey(SecretStore.CookieKey, error => s
                .GetRequiredService<ILogger<PuzzleBook>>()
                .LogWarning("Kunci cookie tidak bisa disimpan: {Reason}. Pengunjung harus mengulang puzzle setelah restart", Wording.Reason(error))),
            _time)))
        .AddSingleton<WebOffenders>()
        .AddSingleton<WebProxyParts>()
        .AddSingleton<WebChecks>()
        .AddSingleton(new SecretStore(SecretStore.PathFor(config.FilePath)))
        .AddSingleton<Func<ClientAddress, bool>>(s => s.GetRequiredService<UdpFilterHost>().Flows.IsRegular)
        .AddHostedService(s => new WebProxyService(
            s.GetRequiredService<WebProxyParts>(), Path.GetDirectoryName(config.FilePath)!,
            () => s.GetRequiredService<SecretStore>().Read(SecretStore.CertificatePassword),
            s.GetRequiredService<ILogger<WebProxyService>>()))
        .AddHostedService<WebMonitorService>();

    private void AddMonitoring(IServiceCollection services, BackgroundLineWriter screen)
    {
        AddMonitoring(services);
        if (!isService)
        {
            services.AddHostedService(s => new StatusDisplayService(
                () => config.Current,
                s.GetRequiredService<ProtectionService>().ReadSnapshot,
                () => s.GetRequiredService<TrafficMonitor>().Latest,
                console.SetTitle,
                line => screen.Post(line),
                _time,
                s.GetRequiredService<ILogger<StatusDisplayService>>()));
        }
    }

    private void AddMonitoring(IServiceCollection services) => services
        .AddSingleton<WindowsTrafficSource>()
        .AddSingleton<ITrafficSource>(s => new FilterAwareTrafficSource(
            s.GetRequiredService<WindowsTrafficSource>(), s.GetRequiredService<UdpFilterHost>()))
        .AddSingleton<AttackBulletin>()
        .AddSingleton<TrafficMonitor>()
        .AddHostedService<MonitorService>()
        .AddSingleton(s => new DiscordService(
            s.GetRequiredService<AttackBulletin>(), () => s.GetRequiredService<SecretStore>().Read(SecretStore.DiscordWebhook),
            () => config.Current, s.GetRequiredService<ProtectionService>().ReadSnapshot,
            new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) },
            _time, s.GetRequiredService<ILogger<DiscordService>>()))
        .AddHostedService(s => s.GetRequiredService<DiscordService>());

    private void AddCommands(IServiceCollection services, BackgroundLineWriter file, BackgroundLineWriter screen)
    {
        AddCommands(services, file);
        services.AddHostedService(s => new ControlService(
            s.GetRequiredService<CommandDispatcher>(), _time, s.GetRequiredService<ILogger<ControlService>>()));
        if (!isService)
        {
            services.AddHostedService(s => new ConsoleInputService(
                s.GetRequiredService<CommandDispatcher>(),
                Console.In.ReadLine,
                isKeyboard: !Console.IsInputRedirected,
                line => screen.Post(line, important: true),
                s.GetRequiredService<ILogger<ConsoleInputService>>()));
        }
    }

    private void AddCommands(IServiceCollection services, BackgroundLineWriter file) => services
        .AddSingleton<IGuardCommand>(s => new StatusCommand(() => ReadStatus(s, file)))
        .AddSingleton<IGuardCommand>(s => new ModeCommand(
            s.GetRequiredService<ModeController>(), s.GetRequiredService<ProtectGate>(),
            () => DescribeFilterTrouble(s, isStrict: false)))
        .AddSingleton<IGuardCommand>(s => new ConfirmCommand(
            s.GetRequiredService<ModeController>(), () => DescribeFilterTrouble(s, isStrict: true)))
        .AddSingleton<IGuardCommand>(s => new PanicCommand(
            s.GetRequiredService<ModeController>(), s.GetRequiredService<BanList>(), () => DescribeBlocking(s)))
        .AddSingleton<IGuardCommand, BanCommand>()
        .AddSingleton<IGuardCommand, UnbanCommand>()
        .AddSingleton<IGuardCommand, WhitelistCommand>()
        .AddSingleton<IGuardCommand, AttackCommand>()
        .AddSingleton<IGuardCommand>(s => new SelftestCommand(s.GetRequiredService<ProtectionChecks>().Run))
        .AddSingleton<IGuardCommand, ReloadCommand>()
        .AddSingleton<IGuardCommand>(s => new ReportCommand(new ReportWriter(
            config,
            new ReportParts(
                () => StatusText.Full(ReadStatus(s, file)),
                () => new SelftestCommand(s.GetRequiredService<ProtectionChecks>().Run).Execute([]),
                () => ReadPrivateWords(s)),
            _time).Create))
        .AddSingleton<IGuardCommand>(s => new ExitCommand(
            s.GetRequiredService<IHostApplicationLifetime>().StopApplication))
        .AddSingleton<CommandDispatcher>();

    // nama domain dan server lain juga bisa nunjuk ke pemiliknya
    private IEnumerable<(string Text, string Replacement)> ReadPrivateWords(IServiceProvider services) =>
    [
        .. (services.GetRequiredService<WebProxyHost>().Certificates?.All ?? [])
            .SelectMany(certificate => certificate.Names).Select(name => (name.TrimStart('*', '.'), "[domain]")),
        (config.Current.Storage.Type == StorageKind.Memory ? "" : config.Current.Storage.Host, "[server-penyimpanan]"),
        (config.Current.Storage.User, "[pengguna-penyimpanan]"),
        (config.Current.Discord.ServerName, "[nama-server]")
    ];

    private CheckResult CheckService() => isService
        ? new("Layanan Windows", CheckOutcome.Passed, "terpasang, jadi menyala sendiri setelah server restart")
        : new(
            "Layanan Windows", CheckOutcome.Warning, "GTPS-GUARD jalan di jendela biasa, jadi mati kalau jendelanya ditutup",
            "Pasang dengan install.ps1 supaya menyala sendiri");

    private static IReadOnlyList<string> DescribeBlocking(IServiceProvider services)
    {
        var left = new List<string>();
        if (services.GetRequiredService<UdpFilterHost>().Status.State == FilterState.Blocking)
            left.Add("filter UDP masih menyaring");
        if (!services.GetRequiredService<FirewallService>().IsClear)
            left.Add("aturan firewall belum semuanya terhapus");
        return left;
    }

    private string DescribeFilterTrouble(IServiceProvider services, bool isStrict)
    {
        if (!config.Current.UdpFilter.Enabled)
            return "";

        var filter = services.GetRequiredService<UdpFilterHost>();
        return filter.Status switch
        {
            { State: FilterState.Failed } failed => $"filter UDP tidak jalan: {failed.Problem}. {failed.Solution}".TrimEnd(' ', '.'),
            { State: not FilterState.Blocking } when isStrict => "filter UDP masih disiapkan. Tunggu beberapa detik, lalu coba lagi",
            _ when isStrict && filter.Flows.Players is null => "balasan server game belum terbaca. Tunggu beberapa detik, lalu coba lagi",
            _ => ""
        };
    }

    private GuardStatus ReadStatus(IServiceProvider services, BackgroundLineWriter file) => new(
        config.Current, services.GetRequiredService<ProtectionService>().ReadSnapshot(),
        services.GetRequiredService<TrafficMonitor>().Latest, OpenUdpPorts.Read(), _time.GetElapsedTime(_startedAt),
        config.FilePath, config.UsesLastGoodCopy ? config.LastGoodName : null, config.LogFile.Folder, file.IsFailing)
    {
        Storage = services.GetRequiredService<StorageService>().Status.Describe(_time.GetUtcNow())
    };

    private LogEntry NewEntry(LogLevel level, string message, Exception? error = null) =>
        new(_time.GetLocalNow(), level, "Log", message, error);
}
