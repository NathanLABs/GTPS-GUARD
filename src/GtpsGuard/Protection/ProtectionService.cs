using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Firewall;
using GtpsGuard.Hosting;
using GtpsGuard.Web;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Protection;

// pekerjaan rutin tiap detik, di luar jalur paket
internal sealed class ProtectionService(
    UdpFilterHost host, AccessRules access, ModeController modes, BanList bans, Func<FirewallStatus> readFirewall,
    Func<WebSnapshot> readWeb, Func<GuardConfig> readConfig, TimeProvider time, ILogger<ProtectionService> logger)
    : SupervisedService(time, logger)
{
    private readonly TimeProvider _time = time;
    private readonly Lock _modeLock = new();

    private GuardMode _summaryMode = modes.Current;
    private FilterCounts _countsAtSummary = FilterCounts.None;
    private long _sendFailuresAtSummary;
    private long _summaryAt = time.GetTimestamp();
    private long _removedBefore;
    private long _tickedAt = time.GetTimestamp();
    private double _droppedPerSecond;
    private Exception? _lastFilterError;
    private long _queueDelay;
    private (GuardMode Mode, FilterCounts Counts) _modeStart = (modes.Current, FilterCounts.None);
    private long? _delayReportedAt;

    public ProtectionSnapshot ReadSnapshot() => new(
        modes.Current, modes.ConfirmTimeLeft, host.Status, ReadCountsOfThisMode(),
        Volatile.Read(ref _droppedPerSecond), new TimeSpan(Volatile.Read(ref _queueDelay)), host.Flows.Players,
        host.Filter.LoudestDropped, bans.Active.Count, readFirewall())
    {
        Web = readWeb()
    };

    public void Tick()
    {
        var now = _time.GetTimestamp();
        access.Refresh();
        host.Filter.Rules = FilterRules.From(readConfig(), access.Current.Allowed, access.Current.Blocked);
        host.Flows.Sweep(now);
        modes.Tick(host.Flows.Players);

        ReadCountsOfThisMode();
        MeasureDropRate(now);
        ReportFilterError();
        ReportDelay(now);

        // ganti mode = ringkasan baru, biar "dibuang" sama "akan dibuang" gak kecampur
        if (_summaryMode != modes.Current
            || _time.GetElapsedTime(_summaryAt, now) >= TimeSpan.FromMinutes(readConfig().Monitor.SummaryMinutes))
        {
            ReportSummary(now);
            _summaryMode = modes.Current;
        }
    }

    protected override async Task RunAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
        do
        {
            Tick();
        }
        while (await timer.WaitForNextTickAsync(stopping));
    }

    // angka dari masa monitor jangan ikut disebut "dibuang" begitu protect menyala
    private FilterCounts ReadCountsOfThisMode()
    {
        lock (_modeLock)
        {
            var counts = host.Filter.ReadCounts();
            if (_modeStart.Mode != modes.Current)
                _modeStart = (modes.Current, counts);
            return counts.Since(_modeStart.Counts);
        }
    }

    private void MeasureDropRate(long now)
    {
        var elapsed = _time.GetElapsedTime(_tickedAt, now).TotalSeconds;
        if (elapsed < 0.5)
            return;

        var removed = host.Filter.Removed;
        Volatile.Write(ref _droppedPerSecond, (removed - _removedBefore) / elapsed);
        _removedBefore = removed;
        _tickedAt = now;
    }

    private void ReportFilterError()
    {
        if (host.Filter.LastError is not { } error || ReferenceEquals(error, _lastFilterError))
            return;

        // satu jenis error bisa datang ribuan kali sedetik
        if (error.GetType() != _lastFilterError?.GetType())
            logger.LogError(error, "Filter UDP menemukan paket yang bikin error, paketnya diloloskan");
        _lastFilterError = error;
    }

    private void ReportDelay(long now)
    {
        var delay = host.TakeLongestDelay();
        Volatile.Write(ref _queueDelay, delay.Ticks);
        if (delay < TimeSpan.FromMilliseconds(500)
            || (_delayReportedAt is { } reportedAt && _time.GetElapsedTime(reportedAt, now) < TimeSpan.FromMinutes(1)))
            return;

        _delayReportedAt = now;
        logger.LogWarning(
            "Filter UDP tertinggal {Delay:F0} ms. CPU server kewalahan, jadi paket pemain bisa ikut terbuang", delay.TotalMilliseconds);
    }

    private void ReportSummary(long now)
    {
        var counts = host.Filter.ReadCounts();
        var recent = counts.Since(_countsAtSummary);
        var sendFailures = host.SendFailures - _sendFailuresAtSummary;
        var duration = Wording.Duration(_time.GetElapsedTime(_summaryAt, now));
        _countsAtSummary = counts;
        _sendFailuresAtSummary = host.SendFailures;
        _summaryAt = now;

        if (recent.Dropped > 0)
        {
            logger.LogInformation(
                "Filter {Duration}: {Dropped} dari {Seen} paket game {Action} ({Reasons}), pemain {Players}",
                duration, recent.Dropped, recent.Seen,
                _summaryMode == GuardMode.Protect ? "dibuang" : "akan dibuang kalau protect menyala",
                recent.DropDetails, host.Flows.Players?.ToString() ?? "belum diketahui");
        }

        if (recent.Of(Verdict.Unsure) > 0)
        {
            logger.LogInformation(
                "Filter {Duration}: {Unsure} paket belum pasti dan diloloskan", duration, recent.Of(Verdict.Unsure));
        }

        if (sendFailures > 0)
            logger.LogWarning("Filter {Duration}: {Count} kelompok paket gagal diteruskan utuh", duration, sendFailures);
    }
}
