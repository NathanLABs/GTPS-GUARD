using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging.Abstractions;

namespace GtpsGuard.Tests.App.Web;

// proxy sungguhan di 127.0.0.1, di depannya pengunjung dan di belakangnya web server tiruan
internal sealed class WebProxyFixture : IAsyncDisposable
{
    private readonly TempFolder _folder = new();
    private volatile GuardConfig _config;
    private volatile bool _isProtecting;

    public WebProxyFixture(GameWebServer? game = null, Func<WebConfig, CancellationToken, Task<bool>>? isAnswering = null)
    {
        Game = game ?? new GameWebServer();
        HttpPort = FindFreePort();
        _config = new GuardConfig
        {
            Web = new WebConfig
            {
                Enabled = true,
                ListenAddress = IPAddress.Loopback,
                HttpPorts = [HttpPort],
                HttpsPorts = [],
                Upstream = Game.Address
            }
        };
        Bans = new BanList(() => _config.Ban, TimeProvider.System);
        Access = new AccessRules(() => _config, StateStore.Open(_folder.PathOf("state.json"), out _), Bans);
        Host = new WebProxyHost(TimeProvider.System);
        var offenders = new WebOffenders(Bans, Access, () => _config, a => Regulars.ContainsKey(a), OffenderLogger);
        Attack = new AttackMode(() => _config, StateStore.Open(_folder.PathOf("attack.json"), out _));
        var book = new Lazy<PuzzleBook>(() => new PuzzleBook(RandomNumberGenerator.GetBytes(32), TimeProvider.System));
        var puzzles = new PuzzleGate(
            book, new UnderAttackPage(), new PuzzleLog(PuzzleLines.Enqueue, () => _config, TimeProvider.System), Host, offenders,
            TimeProvider.System);
        Service = new WebProxyService(
            new WebProxyParts(
                Host, Access, () => _config, () => _isProtecting, a => Regulars.ContainsKey(a), offenders, Attack, puzzles,
                new PasswordGate(TimeProvider.System, PasswordLogger), TimeProvider.System, NullLoggerFactory.Instance),
            _folder.FullPath, () => CertificatePassword, Logger, retryEvery: TimeSpan.FromMilliseconds(300),
            lookEvery: TimeSpan.FromMilliseconds(isAnswering is null ? 30_000 : 200), isAnswering);
    }

    public GameWebServer Game { get; }

    public int HttpPort { get; }

    public BanList Bans { get; }

    public AccessRules Access { get; }

    public WebProxyHost Host { get; }

    public WebProxyService Service { get; }

    public ListLogger<WebProxyService> Logger { get; } = new();

    public ListLogger<WebOffenders> OffenderLogger { get; } = new();

    public ListLogger<PasswordGate> PasswordLogger { get; } = new();

    public ConcurrentQueue<string> PuzzleLines { get; } = [];

    public AttackMode Attack { get; }

    public ConcurrentDictionary<ClientAddress, bool> Regulars { get; } = [];

    public string? CertificatePassword { get; set; } = TestCertificates.Password;

    public bool IsProtecting
    {
        get => _isProtecting;
        set => _isProtecting = value;
    }

    public WebConfig Web
    {
        get => _config.Web;
        set => _config = _config with { Web = value };
    }

    public AccessConfig Lists
    {
        set
        {
            _config = _config with { Access = value };
            Access.Refresh();
        }
    }

    public string PathOf(string fileName) => _folder.PathOf(fileName);

    public async Task<WebProxyFixture> StartAsync()
    {
        await Service.StartAsync(TestContext.Current.CancellationToken);
        await UntilAsync(() => Host.Status.State == WebState.Running);
        return this;
    }

    public Task<RawVisitor> VisitAsync(string from = "127.9.0.1") => RawVisitor.ConnectAsync(HttpPort, from);

    public async Task<RawResponse> GetAsync(string path = "/", string from = "127.9.0.1", string headers = "")
    {
        await using var visitor = await VisitAsync(from);
        await visitor.GetAsync(path, headers);
        return await visitor.ReadAsync();
    }

    public static IPAddress FindOwnAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(a => a is { OperationalStatus: OperationalStatus.Up, NetworkInterfaceType: not NetworkInterfaceType.Loopback })
        .SelectMany(a => a.GetIPProperties().UnicastAddresses)
        .First(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Address;

    public static int FindFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Kondisi tidak tercapai dalam 20 detik.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Service.StopAsync(CancellationToken.None);
        Service.Dispose();
        await Game.DisposeAsync();
        _folder.Dispose();
    }
}
