using GtpsGuard.Filtering;
using GtpsGuard.Monitoring;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.App;

public class FilterAwareTrafficSourceTests
{
    [Fact]
    public void Packets_windows_never_saw_are_added_back()
    {
        var time = new FakeTimeProvider();
        var host = new UdpFilterHost(time);
        var empty = Packets.Udp("203.0.113.7", 5000, []);
        host.Filter.Decide(empty, time.GetTimestamp(), isEnforcing: true);
        host.Filter.Decide(empty, time.GetTimestamp(), isEnforcing: false);

        Assert.Equal(101u, new FilterAwareTrafficSource(new HundredPackets(), host).Read().UdpDatagrams);
    }

    private sealed class HundredPackets : ITrafficSource
    {
        public TrafficReading Read() => new(100, new Dictionary<string, long>(), 0);
    }
}
