using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Monitoring;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Monitoring;

public class TrafficMonitorTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly ScriptedSource _source = new();
    private readonly ListLogger<TrafficMonitor> _logger = new();
    private readonly TrafficMonitor _monitor;

    private GuardConfig _config = new()
    {
        Monitor = new MonitorConfig { SummaryMinutes = 1 },
        AttackDetection = new AttackDetectionConfig
        {
            Udp = new UdpAttackConfig { PacketsPerSecond = 1_000, StartAfterSeconds = 5, StopAfterSeconds = 10 }
        }
    };

    private readonly AttackBulletin _bulletin = new();
    private (GuardMode, FilterState) _defence = (GuardMode.Monitor, FilterState.Watching);

    public TrafficMonitorTests() => _monitor = new TrafficMonitor(_source, () => _config, () => _defence, _bulletin, _time, _logger);

    [Fact]
    public void Snapshot_appears_once_two_readings_can_be_compared()
    {
        _monitor.Tick();
        Assert.Null(_monitor.Latest);

        RunSeconds(1, packetsPerSecond: 250, bytesPerSecond: 1_250_000);

        Assert.Equal(new MonitorSnapshot(new TrafficRates(250, 10, 7), IsUnderAttack: false), _monitor.Latest);
    }

    [Fact]
    public void Attack_is_logged_once_when_it_starts_and_once_when_it_ends()
    {
        var notices = new List<AttackNotice>();
        _bulletin.Published += notices.Add;
        _monitor.Tick();
        RunSeconds(20, packetsPerSecond: 35_000);
        Assert.True(_monitor.Latest?.IsUnderAttack);
        RunSeconds(10, packetsPerSecond: 50);
        Assert.False(_monitor.Latest?.IsUnderAttack);
        Assert.Equal([(AttackTarget.Game, 1_000), (AttackTarget.Game, 1_000)], notices.Select(n => (n.Target, n.Limit)));

        var warnings = _logger.MessagesAt(LogLevel.Warning).ToList();
        Assert.Equal(2, warnings.Count);
        Assert.Contains("35000", warnings[0]);
        Assert.Contains("1000", warnings[0]);
        Assert.Contains("20 detik", warnings[1]);
        Assert.Contains("35000", warnings[1]);
    }

    [Theory]
    [InlineData(GuardMode.Monitor, FilterState.Watching, "tidak ada yang diblokir")]
    [InlineData(GuardMode.Protect, FilterState.Blocking, "sedang menyaring")]
    [InlineData(GuardMode.Protect, FilterState.Failed, "tidak disaring")]
    [InlineData(GuardMode.Protect, FilterState.TurnedOff, "tidak disaring")]
    public void Attack_message_says_whether_anything_is_done_about_it(GuardMode mode, FilterState filter, string expected)
    {
        _defence = (mode, filter);
        _monitor.Tick();
        RunSeconds(6, packetsPerSecond: 35_000);

        Assert.Contains(expected, Assert.Single(_logger.MessagesAt(LogLevel.Warning)));
    }

    [Fact]
    public void Summary_shows_average_and_peak_for_each_interval()
    {
        _monitor.Tick();
        RunSeconds(30, packetsPerSecond: 100, bytesPerSecond: 125_000);
        RunSeconds(30, packetsPerSecond: 300, bytesPerSecond: 375_000);
        var first = Assert.Single(_logger.MessagesAt(LogLevel.Information));
        RunSeconds(60, packetsPerSecond: 40);

        var second = _logger.MessagesAt(LogLevel.Information).Last();
        Assert.Contains("rata-rata 200 dan puncak 300", first);
        Assert.Contains("rata-rata 2.0 dan puncak 3.0", first);
        Assert.Contains("rata-rata 40 dan puncak 40", second);
        Assert.EndsWith("terbanyak 7", first);
    }

    [Fact]
    public void Reloaded_limits_apply_to_the_next_measurement()
    {
        _monitor.Tick();
        RunSeconds(5, packetsPerSecond: 500);
        Assert.False(_monitor.Latest?.IsUnderAttack);

        _config = _config with
        {
            AttackDetection = new AttackDetectionConfig { Udp = _config.AttackDetection.Udp with { PacketsPerSecond = 100 } }
        };
        RunSeconds(5, packetsPerSecond: 500);

        Assert.True(_monitor.Latest?.IsUnderAttack);
    }

    [Fact]
    public void Two_ticks_right_after_each_other_do_not_inflate_the_peak()
    {
        _monitor.Tick();
        RunSeconds(10, packetsPerSecond: 100);

        _source.Packets += 300;
        _time.Advance(TimeSpan.FromSeconds(3));
        _monitor.Tick();
        _source.Packets += 5;
        _time.Advance(TimeSpan.FromMilliseconds(1));
        _monitor.Tick();
        _source.Packets += 95;
        _time.Advance(TimeSpan.FromMilliseconds(999));
        _monitor.Tick();
        RunSeconds(46, packetsPerSecond: 100);

        Assert.Contains("rata-rata 100 dan puncak 100", Assert.Single(_logger.MessagesAt(LogLevel.Information)));
    }

    [Fact]
    public void Old_figures_are_not_shown_when_windows_cannot_be_read()
    {
        _monitor.Tick();
        RunSeconds(1, packetsPerSecond: 250);
        _source.Error = new IOException("penghitung tidak bisa dibaca");

        Assert.Throws<IOException>(_monitor.Tick);

        Assert.Null(_monitor.Latest);
    }

    private void RunSeconds(int seconds, uint packetsPerSecond, long bytesPerSecond = 0)
    {
        for (var second = 0; second < seconds; second++)
        {
            _source.Packets += packetsPerSecond;
            _source.Bytes += bytesPerSecond;
            _time.Advance(TimeSpan.FromSeconds(1));
            _monitor.Tick();
        }
    }

    private sealed class ScriptedSource : ITrafficSource
    {
        public uint Packets { get; set; }

        public long Bytes { get; set; }

        public Exception? Error { get; set; }

        public TrafficReading Read() => Error is null
            ? new TrafficReading(Packets, new Dictionary<string, long> { ["eth0"] = Bytes }, TcpConnections: 7)
            : throw Error;
    }
}
