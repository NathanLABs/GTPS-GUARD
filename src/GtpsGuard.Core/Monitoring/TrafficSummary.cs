namespace GtpsGuard.Monitoring;

/// <summary>Rata-rata dan puncak trafik selama satu jangka waktu.</summary>
internal sealed class TrafficSummary
{
    private double _packets;
    private double _megabits;

    public TimeSpan Duration { get; private set; }

    public double PeakPacketsPerSecond { get; private set; }

    public double PeakMbps { get; private set; }

    public long PeakTcpConnections { get; private set; }

    public double AveragePacketsPerSecond => _packets / Duration.TotalSeconds;

    public double AverageMbps => _megabits / Duration.TotalSeconds;

    public void Add(TrafficRates rates, TimeSpan elapsed)
    {
        Duration += elapsed;
        _packets += rates.UdpPacketsPerSecond * elapsed.TotalSeconds;
        _megabits += rates.InboundMbps * elapsed.TotalSeconds;

        PeakPacketsPerSecond = Math.Max(PeakPacketsPerSecond, rates.UdpPacketsPerSecond);
        PeakMbps = Math.Max(PeakMbps, rates.InboundMbps);
        PeakTcpConnections = Math.Max(PeakTcpConnections, rates.TcpConnections);
    }
}
