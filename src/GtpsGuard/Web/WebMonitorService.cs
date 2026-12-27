using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Hosting;
using GtpsGuard.Monitoring;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Web;

internal sealed class WebMonitorService(
    WebProxyHost host, UdpFilterHost game, AttackMode attack, AttackBulletin bulletin, Func<GuardConfig> readConfig, Func<bool> isProtecting,
    TimeProvider time, ILogger<WebMonitorService> logger)
    : SupervisedService(time, logger)
{
    private const int SuspiciousRefusals = 10;

    private static readonly TimeSpan CertificateNotice = TimeSpan.FromDays(14);

    private readonly TimeProvider _time = time;

    private WebCounts _countsBefore = WebCounts.None;
    private WebCounts _countsAtSummary = WebCounts.None;
    private long _tickedAt = time.GetTimestamp();
    private long _summaryAt = time.GetTimestamp();
    private double _peak;
    private bool _wasProtecting;
    private (bool IsProtecting, WebCounts Counts) _modeStart = (false, WebCounts.None);
    private long _refusalsBefore;
    private long _failuresBefore;
    private long? _failureReportedAt;
    private long? _refusalReportedAt;
    private long? _refusalsCountedAt;
    private long? _certificateReportedAt;
    private Exception? _lastError;

    public void Tick()
    {
        var now = _time.GetTimestamp();
        var elapsed = _time.GetElapsedTime(_tickedAt, now).TotalSeconds;
        if (elapsed < 0.5)
            return;

        var counts = host.Counters.Read();
        var recent = counts.Since(_countsBefore);
        _countsBefore = counts;
        _tickedAt = now;
        host.Visitors.Sweep();

        ReportAttack(attack.Observe(
            (recent.Requests - recent.Assets + recent.RefusedConnections) / elapsed, TimeSpan.FromSeconds(elapsed)));
        var rate = recent.Requests / elapsed;
        _peak = Math.Max(_peak, rate);
        var certificateWarning = DescribeCertificates();
        host.Snapshot = new WebSnapshot(
            host.Status, rate, isProtecting() ? recent.Refused / elapsed : 0, host.Visitors.OpenConnections,
            game.Flows.Addresses + host.Visitors.CountRecent(address => game.Flows.UsageOf(address) is null),
            ReadCountsOfThisMode(counts), certificateWarning)
        {
            Attack = attack.Setting,
            IsUnderAttack = attack.IsDetected,
            IsPuzzleOn = attack.IsActive && isProtecting()
        };

        ReportError();
        ReportCertificates(certificateWarning, now);
        ReportFailures(counts, now);
        ReportLoginRefusals(counts, now);
        if (_wasProtecting != isProtecting()
            || _time.GetElapsedTime(_summaryAt, now) >= TimeSpan.FromMinutes(readConfig().Monitor.SummaryMinutes))
        {
            ReportSummary(counts, now);
            _wasProtecting = isProtecting();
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

    // angka dari masa monitor jangan ikut disebut "ditolak" begitu protect menyala
    private WebCounts ReadCountsOfThisMode(WebCounts counts)
    {
        if (_modeStart.IsProtecting != isProtecting())
            _modeStart = (isProtecting(), counts);
        return counts.Since(_modeStart.Counts);
    }

    private string DescribeCertificates()
    {
        if (host.Status.State != WebState.Running || host.Certificates is not { } certificates)
            return "";

        var now = _time.GetUtcNow();
        var first = certificates.All.MinBy(c => c.ExpiresAt)!;
        return first.ExpiresAt <= now ? $"sertifikat {first.File} sudah kedaluwarsa"
            : first.ExpiresAt - now <= CertificateNotice ? $"sertifikat {first.File} kedaluwarsa dalam {Wording.TimeLeft(first.ExpiresAt - now)}"
            : "";
    }

    private void ReportAttack(AttackEvent? attackEvent)
    {
        if (attackEvent is not null)
            bulletin.Publish(new AttackNotice(AttackTarget.Web, attackEvent, readConfig().AttackDetection.Web.RequestsPerSecond));

        switch (attackEvent)
        {
            case AttackEvent.Started started:
                logger.LogWarning(
                    "Serangan web terdeteksi: {Rate:F0} request per detik, batasnya {Limit}. {Reaction}",
                    started.PerSecond, readConfig().AttackDetection.Web.RequestsPerSecond,
                    !isProtecting() ? "Mode monitor hanya mencatat, tidak ada yang diblokir"
                        : attack.IsActive ? "Under Attack Mode menyala, pengunjung web harus mengerjakan puzzle dulu"
                        : "Under Attack Mode dimatikan, jadi yang bekerja hanya batas per IP");
                break;

            case AttackEvent.Ended ended:
                logger.LogWarning(
                    "Serangan web selesai setelah {Duration}. Puncaknya {Peak:F0} request per detik",
                    Wording.Duration(ended.Duration), ended.PeakPerSecond);
                break;
        }
    }

    private void ReportError()
    {
        if (host.Counters.LastError is not { } error || ReferenceEquals(error, _lastError))
            return;

        if (error.GetType() != _lastError?.GetType())
            logger.LogError(error, "Proxy web menemukan request yang bikin error, jawabannya HTTP 500");
        _lastError = error;
    }

    private void ReportCertificates(string warning, long now)
    {
        if (warning.Length == 0 || !IsDue(ref _certificateReportedAt, TimeSpan.FromDays(1), now))
            return;

        logger.LogWarning("{Warning}. Pemain bisa gagal login kalau tidak diganti", $"{char.ToUpperInvariant(warning[0])}{warning[1..]}");
    }

    private void ReportFailures(WebCounts counts, long now)
    {
        var failures = counts.UpstreamFailures - _failuresBefore;
        if (failures == 0 || !IsDue(ref _failureReportedAt, TimeSpan.FromMinutes(1), now))
            return;

        _failuresBefore = counts.UpstreamFailures;
        var upstream = readConfig().Web.Upstream;
        logger.LogWarning(
            "Web server GTPS di {Upstream} gagal dihubungi {Count} kali: {Reason}. Selama begitu pemain tidak bisa login",
            WebProxyService.Shown(upstream), failures, WebTrouble.DescribeUpstream(host.Counters.LastUpstreamError, upstream));
    }

    // tandanya .exe gtps punya pembatas IP sendiri dan ngira semua orang itu satu alamat
    private void ReportLoginRefusals(WebCounts counts, long now)
    {
        if (!IsDue(ref _refusalsCountedAt, TimeSpan.FromMinutes(1), now))
            return;

        var refusals = counts.LoginRefusals - _refusalsBefore;
        _refusalsBefore = counts.LoginRefusals;
        if (refusals >= SuspiciousRefusals && IsDue(ref _refusalReportedAt, TimeSpan.FromMinutes(10), now))
        {
            logger.LogWarning(
                "Web server GTPS menolak {Count} login (403 atau 429) dalam semenit. Mungkin .exe-nya membatasi request per IP, padahal lewat proxy alamatnya lokal semua. Baca bagian X-Forwarded-For di docs/web.md",
                refusals);
        }
    }

    private void ReportSummary(WebCounts counts, long now)
    {
        var recent = counts.Since(_countsAtSummary);
        var duration = Wording.Duration(_time.GetElapsedTime(_summaryAt, now));
        _countsAtSummary = counts;
        _summaryAt = now;

        if (recent.Requests > 0 || recent.Refused > 0)
        {
            logger.LogInformation(
                "Web {Duration}: {Requests} request, puncaknya {Peak:F0} per detik, {Refused} {Action}{Details}",
                duration, recent.Requests, _peak, recent.Refused, _wasProtecting ? "ditolak" : "akan ditolak kalau protect menyala",
                recent.Refused > 0 ? $" ({recent.RefusalDetails})" : "");
        }

        _peak = 0;
    }

    private bool IsDue(ref long? lastAt, TimeSpan pause, long now)
    {
        if (lastAt is { } at && _time.GetElapsedTime(at, now) < pause)
            return false;

        lastAt = now;
        return true;
    }
}
