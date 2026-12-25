namespace GtpsGuard.Monitoring;

public readonly record struct TrafficRates(double UdpPacketsPerSecond, double InboundMbps, long TcpConnections);

/// <summary>Mengubah angka yang terus bertambah menjadi laju per detik.</summary>
public sealed class TrafficMeter
{
    private const double BitsPerMegabit = 1_000_000;

    private TrafficReading? _previous;

    /// <param name="reading">Pembacaan terbaru.</param>
    /// <param name="elapsed">Waktu sejak pembacaan sebelumnya.</param>
    /// <returns>Null bila belum ada pembacaan yang bisa dibandingkan.</returns>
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

        // Selisih uint tetap benar walaupun penghitung Windows baru saja kembali ke nol.
        var packets = unchecked(reading.UdpDatagrams - previous.UdpDatagrams);
        var bytes = reading.AdapterBytes.Sum(adapter => BytesSince(previous, adapter.Key, adapter.Value));

        return new TrafficRates(
            packets / elapsed.TotalSeconds,
            bytes * 8 / BitsPerMegabit / elapsed.TotalSeconds,
            reading.TcpConnections);
    }

    // Kartu yang baru muncul (misalnya VPN) membawa angka lama yang besar. Itu bukan lonjakan trafik.
    private static long BytesSince(TrafficReading previous, string adapterId, long bytes) =>
        previous.AdapterBytes.TryGetValue(adapterId, out var before) && bytes > before ? bytes - before : 0;
}
