using GtpsGuard.Monitoring;

namespace GtpsGuard.Tests.Monitoring;

public class TrafficMeterTests
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private readonly TrafficMeter _meter = new();

    [Fact]
    public void First_reading_has_nothing_to_compare_with()
    {
        Assert.Null(_meter.Measure(Reading(udp: 5_000_000, ("eth0", 9_000_000_000)), OneSecond));
    }

    [Fact]
    public void Rates_use_the_time_that_really_passed()
    {
        _meter.Measure(Reading(udp: 1_000, ("eth0", 1_000_000)), OneSecond);

        var rates = _meter.Measure(Reading(udp: 4_000, ("eth0", 3_500_000), tcp: 12), TimeSpan.FromSeconds(2));

        Assert.Equal(new TrafficRates(UdpPacketsPerSecond: 1_500, InboundMbps: 10, TcpConnections: 12), rates);
    }

    [Fact]
    public void Udp_counter_may_wrap_around_to_zero()
    {
        _meter.Measure(Reading(udp: 4_294_967_290), OneSecond);

        var rates = _meter.Measure(Reading(udp: 9), OneSecond);

        Assert.Equal(15, rates?.UdpPacketsPerSecond);
    }

    [Fact]
    public void Traffic_of_several_adapters_is_added_up()
    {
        _meter.Measure(Reading(udp: 0, ("eth0", 0), ("eth1", 0)), OneSecond);

        var rates = _meter.Measure(Reading(udp: 0, ("eth0", 1_000_000), ("eth1", 250_000)), OneSecond);

        Assert.Equal(10, rates?.InboundMbps);
    }

    [Fact]
    public void Adapter_that_just_appeared_is_not_seen_as_a_burst()
    {
        _meter.Measure(Reading(udp: 0, ("eth0", 0)), OneSecond);

        var appeared = _meter.Measure(Reading(udp: 0, ("eth0", 0), ("vpn", 50_000_000_000)), OneSecond);
        var afterwards = _meter.Measure(Reading(udp: 0, ("eth0", 0), ("vpn", 50_000_125_000)), OneSecond);

        Assert.Equal(0, appeared?.InboundMbps);
        Assert.Equal(1, afterwards?.InboundMbps);
    }

    [Fact]
    public void Adapter_that_restarts_or_disappears_never_gives_a_negative_rate()
    {
        _meter.Measure(Reading(udp: 0, ("eth0", 9_000_000), ("vpn", 9_000_000)), OneSecond);

        var rates = _meter.Measure(Reading(udp: 0, ("eth0", 1_000)), OneSecond);

        Assert.Equal(0, rates?.InboundMbps);
    }

    [Fact]
    public void Two_readings_at_the_same_moment_are_skipped_without_losing_traffic()
    {
        _meter.Measure(Reading(udp: 0), OneSecond);

        Assert.Null(_meter.Measure(Reading(udp: 50), TimeSpan.Zero));
        Assert.Equal(100, _meter.Measure(Reading(udp: 100), OneSecond)?.UdpPacketsPerSecond);
    }

    private static TrafficReading Reading(uint udp, params (string Id, long Bytes)[] adapters) =>
        new(udp, adapters.ToDictionary(a => a.Id, a => a.Bytes), TcpConnections: 0);

    private static TrafficReading Reading(uint udp, (string Id, long Bytes) adapter, long tcp) =>
        Reading(udp, adapter) with { TcpConnections = tcp };
}
