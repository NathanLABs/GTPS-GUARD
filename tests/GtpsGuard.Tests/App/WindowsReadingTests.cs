using System.Net;
using System.Net.Sockets;
using GtpsGuard.Monitoring;
using GtpsGuard.Tests.Support;
using GtpsGuard.Windows;

namespace GtpsGuard.Tests.App;

/// <summary>Membaca angka asli dari Windows, tanpa tiruan.</summary>
public class WindowsReadingTests
{
    private readonly WindowsTrafficSource _source = new(TimeProvider.System, new ListLogger<WindowsTrafficSource>());

    [Fact]
    public async Task Received_datagrams_are_counted()
    {
        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));

        Assert.InRange(await DatagramsCountedWhileSendingTo((IPEndPoint)receiver.Client.LocalEndPoint!), 500u, uint.MaxValue / 2);
    }

    [Fact]
    public async Task Datagrams_to_a_closed_port_are_counted_too()
    {
        IPEndPoint closed;
        using (var temporary = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            closed = (IPEndPoint)temporary.Client.LocalEndPoint!;

        Assert.InRange(await DatagramsCountedWhileSendingTo(closed), 500u, uint.MaxValue / 2);
    }

    [Fact]
    public void Remote_desktop_default_port_is_always_protected()
    {
        Assert.Contains(3389, RdpPorts.Read());
    }

    private async Task<uint> DatagramsCountedWhileSendingTo(IPEndPoint target)
    {
        using var sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        var before = _source.Read().UdpDatagrams;

        for (var i = 0; i < 500; i++)
            await sender.SendToAsync(new byte[16], target, TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);

        return unchecked(_source.Read().UdpDatagrams - before);
    }
}
