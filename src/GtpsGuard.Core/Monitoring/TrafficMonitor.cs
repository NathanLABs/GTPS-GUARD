using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Monitoring;

public sealed record MonitorSnapshot(TrafficRates Rates, bool IsUnderAttack);

public sealed class TrafficMonitor(
    ITrafficSource source, Func<GuardConfig> readConfig, Func<(GuardMode Mode, FilterState Filter)> readDefence,
    AttackBulletin bulletin, TimeProvider time, ILogger<TrafficMonitor> logger)
{
    private static readonly TimeSpan ShortestInterval = TimeSpan.FromMilliseconds(500);

    private readonly TrafficMeter _meter = new();
    private readonly AttackDetector _detector = new();

    private TrafficSummary _summary = new();
    private MonitorSnapshot? _latest;
    private long _lastTimestamp;

    public MonitorSnapshot? Latest => Volatile.Read(ref _latest);

    public void Tick()
    {
        try
        {
            Observe(source.Read());
        }
        catch
        {
            Volatile.Write(ref _latest, null);
            throw;
        }
    }

    private void Observe(TrafficReading reading)
    {
        var config = readConfig();
        var now = time.GetTimestamp();
        var elapsed = time.GetElapsedTime(_lastTimestamp, now);
        if (elapsed < ShortestInterval)
            return;

        _lastTimestamp = now;

        if (_meter.Measure(reading, elapsed) is not { } rates)
            return;

        var limits = config.AttackDetection.Udp;
        Report(_detector.Observe(rates.UdpPacketsPerSecond, elapsed, limits.Limits), limits);
        Volatile.Write(ref _latest, new MonitorSnapshot(rates, _detector.IsUnderAttack));

        _summary.Add(rates, elapsed);
        if (_summary.Duration >= TimeSpan.FromMinutes(config.Monitor.SummaryMinutes))
            ReportSummary();
    }

    private void Report(AttackEvent? attackEvent, UdpAttackConfig limits)
    {
        if (attackEvent is not null)
            bulletin.Publish(new AttackNotice(AttackTarget.Game, attackEvent, limits.PacketsPerSecond));

        switch (attackEvent)
        {
            case AttackEvent.Started started:
                logger.LogWarning(
                    "Serangan terdeteksi: {Rate:F0} paket UDP per detik, batasnya {Limit}. {Reaction}",
                    started.PerSecond, limits.PacketsPerSecond,
                    readDefence() switch
                    {
                        (GuardMode.Monitor, _) => "Mode monitor hanya mencatat, tidak ada yang diblokir",
                        (_, FilterState.Blocking) => "Filter UDP sedang menyaring",
                        _ => "Mode protect menyala, tapi filter UDP tidak jalan, jadi paket game tidak disaring"
                    });
                break;

            case AttackEvent.Ended ended:
                logger.LogWarning(
                    "Serangan selesai setelah {Duration}. Puncaknya {Peak:F0} paket UDP per detik",
                    Wording.Duration(ended.Duration), ended.PeakPerSecond);
                break;
        }
    }

    private void ReportSummary()
    {
        logger.LogInformation(
            "Ringkasan {Duration}: paket UDP per detik rata-rata {AveragePackets:F0} dan puncak {PeakPackets:F0}, "
            + "Mbps masuk rata-rata {AverageMbps:F1} dan puncak {PeakMbps:F1}, koneksi TCP terbanyak {Connections}",
            Wording.Duration(_summary.Duration),
            _summary.AveragePacketsPerSecond, _summary.PeakPacketsPerSecond,
            _summary.AverageMbps, _summary.PeakMbps,
            _summary.PeakTcpConnections);

        _summary = new TrafficSummary();
    }
}
