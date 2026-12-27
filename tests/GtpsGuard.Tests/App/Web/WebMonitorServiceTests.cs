using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Monitoring;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.App.Web;

public sealed class WebMonitorServiceTests : IDisposable
{
    private static readonly GuardConfig Config = new() { Monitor = new MonitorConfig { SummaryMinutes = 1 } };

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly ListLogger<WebMonitorService> _logger = new();
    private readonly WebProxyHost _host;
    private readonly UdpFilterHost _game;
    private readonly AttackMode _attack;
    private readonly AttackBulletin _bulletin = new();
    private readonly TempFolder _folder = new();
    private readonly WebMonitorService _service;
    private bool _isProtecting;

    public WebMonitorServiceTests()
    {
        _host = new WebProxyHost(_time) { Status = new WebStatus(WebState.Running) };
        _game = new UdpFilterHost(_time);
        _attack = new AttackMode(() => Config, StateStore.Open(_folder.PathOf("state.json"), out _));
        _service = new WebMonitorService(
            _host, _game, _attack, _bulletin, () => Config, () => _isProtecting, _time, _logger);
    }

    public void Dispose()
    {
        _service.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Rates_and_active_addresses_are_shown()
    {
        _isProtecting = true;
        Pass(1);
        for (var i = 0; i < 30; i++)
            _host.Counters.NoteRequest(RequestKind.Page);
        for (var i = 0; i < 12; i++)
            _host.Counters.NoteRefusal(WebVerdict.RequestsTooFast);
        _host.Visitors.Hold(Addresses.One("203.0.113.1"));
        _host.Visitors.Hold(Addresses.One("203.0.113.2"));
        _game.Flows.NoteReply(new FlowKey(Addresses.One("203.0.113.2"), 5000, 17091), _time.GetTimestamp());

        Pass(2);

        var web = _host.Snapshot;
        Assert.Equal((15, 6, 2, 12), (web.RequestsPerSecond, web.RefusedPerSecond, web.ActiveAddresses, web.Counts.Refused));
    }

    [Fact]
    public void Refusals_of_the_monitor_time_are_not_called_refused_after_the_switch()
    {
        _host.Counters.NoteRefusal(WebVerdict.RequestsTooFast);
        Pass(1);
        Assert.Equal((1, 0), (_host.Snapshot.Counts.Refused, _host.Snapshot.RefusedPerSecond));

        _isProtecting = true;
        Pass(1);

        Assert.Equal(0, _host.Snapshot.Counts.Refused);
        Assert.Contains("1 akan ditolak kalau protect menyala (request terlalu cepat 1)", Assert.Single(_logger.Entries).Message);
    }

    [Fact]
    public void Summary_appears_only_when_something_happened()
    {
        Pass(61);
        Assert.Empty(_logger.Entries);

        for (var i = 0; i < 120; i++)
            _host.Counters.NoteRequest(RequestKind.Page);
        Pass(1);
        Pass(60);

        Assert.Contains("120 request, puncaknya 120 per detik", Assert.Single(_logger.Entries).Message);
    }

    [Fact]
    public void Unreachable_game_web_server_is_reported_once_a_minute()
    {
        for (var i = 0; i < 90; i++)
        {
            _host.Counters.NoteUpstreamFailure(new TimeoutException());
            Pass(1);
        }

        var warnings = _logger.MessagesAt(LogLevel.Warning).ToList();
        Assert.Equal(2, warnings.Count);
        Assert.Contains("gagal dihubungi 1 kali: tidak menjawab", warnings[0]);
        Assert.Contains("gagal dihubungi 60 kali", warnings[1]);
    }

    [Fact]
    public void Same_kind_of_error_is_logged_once()
    {
        foreach (var error in (Exception[])[new InvalidOperationException(), new InvalidOperationException(), new FormatException()])
        {
            _host.Counters.LastError = error;
            Pass(1);
            Pass(1);
        }

        Assert.Equal(2, _logger.MessagesAt(LogLevel.Error).Count());
    }

    [Fact]
    public void Attack_on_the_web_starts_and_ends_and_game_files_do_not_count()
    {
        void Flood(RequestKind kind, int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                for (var j = 0; j < 500; j++)
                    _host.Counters.NoteRequest(kind);
                Pass(1);
            }
        }

        Flood(RequestKind.Asset, 20);
        Assert.Empty(_logger.MessagesAt(LogLevel.Warning));

        var notices = new List<AttackNotice>();
        _bulletin.Published += notices.Add;
        _isProtecting = true;
        Flood(RequestKind.Page, 5);
        Assert.True(_host.Snapshot is { IsUnderAttack: true, IsPuzzleOn: true });
        Pass(120);

        Assert.Collection(
            _logger.MessagesAt(LogLevel.Warning),
            m => Assert.Contains("500 request per detik, batasnya 200. Under Attack Mode menyala", m),
            m => Assert.Contains("Serangan web selesai", m));
        Assert.False(_host.Snapshot.IsPuzzleOn);
        Assert.Equal([(AttackTarget.Web, 200), (AttackTarget.Web, 200)], notices.Select(n => (n.Target, n.Limit)));
    }

    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 1)]
    public void Game_web_server_that_starts_refusing_logins_is_noticed(int refusals, int warnings)
    {
        Pass(1);
        for (var i = 0; i < refusals; i++)
            _host.Counters.NoteLoginRefusal();
        Pass(60);

        Assert.Equal(warnings, _logger.MessagesAt(LogLevel.Warning).Count(m => m.Contains("X-Forwarded-For")));
    }

    [Theory]
    [InlineData(20, "")]
    [InlineData(10, "kedaluwarsa dalam")]
    [InlineData(-1, "sudah kedaluwarsa")]
    public void Certificate_that_is_about_to_expire_is_mentioned_once_a_day(int daysLeft, string expected)
    {
        using var folder = new TempFolder();
        File.WriteAllBytes(folder.PathOf("a.pfx"), TestCertificates.CreatePfx(["a.id"], daysLeft));
        _host.Certificates = CertificateBook.Load(["a.pfx"], folder.FullPath, TestCertificates.Password);

        for (var hour = 0; hour < 25; hour++)
            Pass(3_600);

        Assert.Equal(expected.Length == 0 ? 0 : 2, _logger.MessagesAt(LogLevel.Warning).Count(m => m.Contains(expected) && m.StartsWith("Sertifikat a.pfx")));
        Assert.Contains(expected, _host.Snapshot.CertificateWarning);
    }

    private void Pass(int seconds)
    {
        _time.Advance(TimeSpan.FromSeconds(seconds));
        _service.Tick();
    }
}
