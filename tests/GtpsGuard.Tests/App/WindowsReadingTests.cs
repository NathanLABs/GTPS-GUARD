using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using GtpsGuard.Monitoring;
using GtpsGuard.Tests.Support;
using GtpsGuard.Windows;
using Microsoft.Win32;

namespace GtpsGuard.Tests.App;

public class WindowsReadingTests
{
    private readonly WindowsTrafficSource _source = new(TimeProvider.System, new ListLogger<WindowsTrafficSource>());

    [Fact]
    public void Owner_of_an_open_tcp_port_is_found()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var listenerV6 = new TcpListener(IPAddress.IPv6Loopback, 0);
        listenerV6.Start();
        var portV6 = ((IPEndPoint)listenerV6.LocalEndpoint).Port;

        var owner = Assert.Single(OpenTcpPorts.Read(), o => o.Port == port);
        var ownerV6 = Assert.Single(OpenTcpPorts.Read(), o => o.Port == portV6);

        Assert.Equal((IPAddress.Loopback, Environment.ProcessId), (owner.Address, owner.ProcessId));
        Assert.Equal((IPAddress.IPv6Loopback, Environment.ProcessId), (ownerV6.Address, ownerV6.ProcessId));
        Assert.StartsWith("GtpsGuard.Tests.exe (PID", owner.Describe());
        Assert.Contains("IIS", new TcpListenerOwner(IPAddress.Any, 80, 4).Describe());
    }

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
    public async Task Open_tcp_connections_are_counted()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var before = _source.Read().TcpConnections;

        var clients = new List<TcpClient>();
        for (var i = 0; i < 50; i++)
        {
            var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, TestContext.Current.CancellationToken);
            clients.Add(client);
            clients.Add(await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken));
        }

        var during = _source.Read().TcpConnections;
        clients.ForEach(client => client.Dispose());

        Assert.InRange(during - before, 40, 200);
        Assert.True(
            SpinWait.SpinUntil(() => _source.Read().TcpConnections - before < 25, TimeSpan.FromSeconds(5)),
            "Jumlahnya tidak turun lagi setelah koneksi ditutup.");
    }

    [Fact]
    public void Adapter_figures_are_received_bytes()
    {
        var adapters = NetworkInterface.GetAllNetworkInterfaces().DistinctBy(a => a.Id).ToDictionary(a => a.Id);

        foreach (var id in _source.Read().AdapterBytes.Keys)
        {
            var before = adapters[id].GetIPStatistics().BytesReceived;
            var bytes = _source.Read().AdapterBytes[id];
            Assert.InRange(bytes, before, adapters[id].GetIPStatistics().BytesReceived);
        }
    }

    [Fact]
    public void Port_opened_by_a_program_is_found()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;

        Assert.Contains(port, OpenUdpPorts.Read());
    }

    [Fact]
    public void Remote_desktop_default_port_is_always_protected()
    {
        Assert.Contains(3389, RdpPorts.Read());
    }

    [Fact]
    public void Remote_desktop_settings_are_looked_up_where_windows_keeps_them()
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"{RdpPorts.ListenersKey}\RDP-Tcp");

        Assert.IsType<int>(key?.GetValue("PortNumber"));
    }

    [Fact]
    public void Moved_remote_desktop_port_is_found_in_the_registry()
    {
        var path = $@"Software\GtpsGuard-tes-{Guid.NewGuid():N}";
        try
        {
            using (var listener = Registry.CurrentUser.CreateSubKey($@"{path}\RDP-Tcp"))
                listener.SetValue("PortNumber", 50123, RegistryValueKind.DWord);

            Assert.Equal([3389, 50123], RdpPorts.Read(Registry.CurrentUser, path).Order());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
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
