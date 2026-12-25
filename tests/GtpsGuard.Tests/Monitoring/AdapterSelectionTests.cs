using GtpsGuard.Monitoring;

namespace GtpsGuard.Tests.Monitoring;

public class AdapterSelectionTests
{
    private static readonly AdapterInfo Wifi = new("wifi", "Wi-Fi", IsUp: true, IsLoopback: false, HasAddress: true, HasGateway: true);

    [Fact]
    public void Filter_copies_of_the_same_adapter_are_not_counted()
    {
        // Susunan nyata dari Windows 11: satu Wi-Fi muncul bersama salinan filternya.
        var chosen = AdapterSelection.Choose(
        [
            Wifi,
            Wifi with { Id = "wfp", Name = "Wi-Fi-WFP Native MAC Layer LightWeight Filter-0000", HasAddress = false, HasGateway = false },
            Wifi with { Id = "qos", Name = "Wi-Fi-QoS Packet Scheduler-0000", HasAddress = false, HasGateway = false },
            Wifi with { Id = "hyperv", Name = "Hyper-V Virtual Ethernet Adapter", HasGateway = false },
            Wifi with { Id = "lo", Name = "Loopback", IsLoopback = true, HasGateway = false }
        ]);

        Assert.Equal(["wifi"], chosen.Select(a => a.Id));
    }

    [Fact]
    public void Every_adapter_with_a_gateway_is_counted()
    {
        var chosen = AdapterSelection.Choose([Wifi, Wifi with { Id = "lan" }]);

        Assert.Equal(["wifi", "lan"], chosen.Select(a => a.Id));
    }

    [Fact]
    public void Disconnected_adapter_is_not_counted()
    {
        Assert.Empty(AdapterSelection.Choose([Wifi with { IsUp = false }]));
    }

    [Fact]
    public void Without_any_gateway_all_real_adapters_are_counted()
    {
        // Sebagian penyedia VPS memakai rute langsung tanpa alamat gateway.
        var chosen = AdapterSelection.Choose(
        [
            Wifi with { Id = "eth0", HasGateway = false },
            Wifi with { Id = "salinan", HasGateway = false, HasAddress = false }
        ]);

        Assert.Equal(["eth0"], chosen.Select(a => a.Id));
    }
}
