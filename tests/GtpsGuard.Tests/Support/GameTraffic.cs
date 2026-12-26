using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using GtpsGuard.Filtering;

namespace GtpsGuard.Tests.Support;

// server game tiruan plus pemain dari 198.18.x.x, alamat khusus uji jaringan (RFC 2544).
// paketnya disuntik lewat driver sebagai trafik masuk, jadi gak ada yang keluar dari komputer ini
internal sealed class GameTraffic : IDisposable
{
    public const int Port = 27091;

    private readonly IPacketPort _players;
    private readonly IPacketPort _nothingLeaves;
    private readonly Socket _server = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly IPAddress _serverAddress;
    private readonly uint _interfaceIndex;
    private readonly ConcurrentDictionary<IPEndPoint, int> _received = [];
    private long _total;

    public GameTraffic()
    {
        (_serverAddress, _interfaceIndex) = FindNetworkCard();

        var driver = new WinDivertDriver();
        _nothingLeaves = driver.Open(
            "outbound and ip.DstAddr >= 198.18.0.0 and ip.DstAddr <= 198.19.255.255", PortFlags.Drop, priority: -1000);
        _players = driver.Open("false", PortFlags.SendOnly, priority: 1000);

        _server.ReceiveBufferSize = 16 * 1024 * 1024;
        _server.Bind(new IPEndPoint(_serverAddress, Port));
        new Thread(Serve) { IsBackground = true }.Start();
    }

    public long Total => Interlocked.Read(ref _total);

    public int ReceivedFrom(string player, int port = 5000) =>
        _received.GetValueOrDefault(new IPEndPoint(IPAddress.Parse(player), port));

    public void Send(string player, byte[] payload, int port = 5000, int count = 1)
    {
        var packet = Packets.Udp(player, port, payload, _serverAddress.ToString(), Port);
        while (count > 0)
        {
            var batch = Math.Min(count, PacketSieve.MostPackets);
            var bytes = new byte[packet.Length * batch];
            for (var i = 0; i < batch; i++)
                packet.CopyTo(bytes, i * packet.Length);

            var addresses = new PacketAddress[batch];
            Array.Fill(addresses, new PacketAddress { InterfaceIndex = _interfaceIndex });
            Assert.True(_players.Send(bytes, addresses));
            count -= batch;
        }
    }

    public async Task Join(string player, int port = 5000)
    {
        var before = ReceivedFrom(player, port);
        Send(player, EnetPackets.Connect(), port);
        await Until(() => ReceivedFrom(player, port) > before, $"{player} tidak bisa masuk");
    }

    public static async Task Until(Func<bool> condition, string problem, double seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, problem);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    public void Dispose()
    {
        _server.Dispose();
        _players.Dispose();
        _nothingLeaves.Dispose();
    }

    private void Serve()
    {
        var buffer = new byte[4096];
        EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
        try
        {
            while (true)
            {
                var length = _server.ReceiveFrom(buffer, ref sender);
                _received.AddOrUpdate((IPEndPoint)sender, 1, (_, count) => count + 1);
                Interlocked.Increment(ref _total);

                // dua balasan langsung = server beneran ngobrol, bukan cuma ngulang jawaban
                var isConnect = EnetHeader.LooksLikeConnect(buffer.AsSpan(0, length));
                for (var i = 0; i < (isConnect ? 2 : 1); i++)
                    _server.SendTo(buffer, 0, 20, SocketFlags.None, sender);
            }
        }
        catch (Exception error) when (error is SocketException or ObjectDisposedException)
        {
            // servernya ditutup
        }
    }

    private static (IPAddress Address, uint Index) FindNetworkCard()
    {
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
        {
            var ip = card.GetIPProperties();
            var address = ip.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address;
            if (card.OperationalStatus == OperationalStatus.Up && ip.GatewayAddresses.Count > 0 && address is not null)
                return (address, (uint)ip.GetIPv4Properties().Index);
        }

        throw new InvalidOperationException("Tidak ada kartu jaringan yang tersambung");
    }
}
