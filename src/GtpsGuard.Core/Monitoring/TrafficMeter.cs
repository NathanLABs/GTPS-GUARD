namespace GtpsGuard.Monitoring;

public readonly record struct TrafficRates(double UdpPacketsPerSecond, double InboundMbps, long TcpConnections);

public sealed class TrafficMeter
{
    private const double BitsPerMegabit = 1_000_000;

    private TrafficReading? _previous;

    public TrafficRates? Measure(TrafficReading reading, TimeSpan elapsed)
    {
        if (_previous is not { } previous)
        {
            _previous = reading;
            return null;
        }

        if (elapsed <= TimeSpan.Zero)
            return null;

        _previous = reading;

        // counter windows 32-bit, bisa balik ke 0
        var packets = unchecked(reading.UdpDatagrams - previous.UdpDatagrams);
        var bytes = reading.AdapterBytes.Sum(adapter => BytesSince(previous, adapter.Key, adapter.Value));

        return new TrafficRates(
            packets / elapsed.TotalSeconds,
            bytes * 8 / BitsPerMegabit / elapsed.TotalSeconds,
            reading.TcpConnections);
    }

    // adapter baru (vpn dll) jangan dihitung lonjakan
    private static long BytesSince(TrafficReading previous, string adapterId, long bytes) =>
        previous.AdapterBytes.TryGetValue(adapterId, out var before) && bytes > before ? bytes - before : 0;
}
