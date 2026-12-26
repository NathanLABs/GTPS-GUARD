using GtpsGuard.Filtering;

namespace GtpsGuard.Monitoring;

// yang dibuang filter gak pernah sampai ke penghitung windows, jadi ditambahin lagi
internal sealed class FilterAwareTrafficSource(ITrafficSource windows, UdpFilterHost host) : ITrafficSource
{
    public TrafficReading Read()
    {
        var reading = windows.Read();
        return reading with { UdpDatagrams = unchecked(reading.UdpDatagrams + (uint)host.Filter.Removed) };
    }
}
