using GtpsGuard.Configuration;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Monitoring;

public sealed record MonitorSnapshot(TrafficRates Rates, bool IsUnderAttack);

/// <summary>Satu putaran pemantauan: baca angka, hitung laju, kenali serangan, lalu catat.</summary>
public sealed class TrafficMonitor(
    ITrafficSource source, Func<GuardConfig> readConfig, TimeProvider time, ILogger<TrafficMonitor> logger)
{
    private readonly TrafficMeter _meter = new();
    private readonly AttackDetector _detector = new();

    private TrafficSummary _summary = new();
    private MonitorSnapshot? _latest;
    private long _lastTimestamp;

    /// <summary>Hasil terakhir, atau null bila belum ada atau pembacaan terakhir gagal.</summary>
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
        _lastTimestamp = now;

        if (_meter.Measure(reading, elapsed) is not { } rates)
            return;

        var limits = config.AttackDetection.Udp;
        Report(_detector.Observe(rates.UdpPacketsPerSecond, elapsed, limits), limits);
        Volatile.Write(ref _latest, new MonitorSnapshot(rates, _detector.IsUnderAttack));

        _summary.Add(rates, elapsed);
        if (_summary.Duration >= TimeSpan.FromMinutes(config.Monitor.SummaryMinutes))
            ReportSummary();
    }

    private void Report(AttackEvent? attackEvent, UdpAttackConfig limits)
    {
        switch (attackEvent)
        {
            case AttackEvent.Started started:
                logger.LogWarning(
                    "Serangan terdeteksi: {Rate:F0} paket UDP per detik, batasnya {Limit}. Mode monitor hanya mencatat, tidak ada yang diblokir",
                    started.PacketsPerSecond, limits.PacketsPerSecond);
                break;

            case AttackEvent.Ended ended:
                logger.LogWarning(
                    "Serangan selesai setelah {Duration}. Puncaknya {Peak:F0} paket UDP per detik",
                    Wording.Duration(ended.Duration), ended.PeakPacketsPerSecond);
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
