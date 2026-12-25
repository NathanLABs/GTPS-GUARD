using System.Net.NetworkInformation;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Monitoring;

/// <summary>Membaca penghitung bawaan Windows. Tidak butuh driver dan tidak menyentuh paketnya.</summary>
internal sealed class WindowsTrafficSource(TimeProvider time, ILogger<WindowsTrafficSource> logger) : ITrafficSource
{
    private static readonly TimeSpan AdapterRefresh = TimeSpan.FromMinutes(1);

    private readonly IPGlobalProperties _network = IPGlobalProperties.GetIPGlobalProperties();

    private List<NetworkInterface> _adapters = [];
    private string? _adapterNames;
    private long? _adaptersReadAt;

    private bool _hasIPv6 = true;
    private uint _ipv6Datagrams;
    private long _ipv6Connections;

    public TrafficReading Read()
    {
        if (_adaptersReadAt is not { } readAt || time.GetElapsedTime(readAt) >= AdapterRefresh)
            RefreshAdapters();

        ReadIPv6();
        return new TrafficReading(
            unchecked(CountDatagrams(_network.GetUdpIPv4Statistics()) + _ipv6Datagrams),
            ReadAdapterBytes(),
            _network.GetTcpIPv4Statistics().CurrentConnections + _ipv6Connections);
    }

    // Bila IPv6 dimatikan, angka terakhirnya dibekukan. Kalau dijadikan nol, selisihnya terlihat seperti serangan.
    private void ReadIPv6()
    {
        if (!_hasIPv6)
            return;

        try
        {
            _ipv6Datagrams = CountDatagrams(_network.GetUdpIPv6Statistics());
            _ipv6Connections = _network.GetTcpIPv6Statistics().CurrentConnections;
        }
        catch (NetworkInformationException)
        {
            _hasIPv6 = false;
            _ipv6Connections = 0;
        }
    }

    // Datagram ke port yang tertutup ikut dihitung, karena banjir ke port acak juga membebani server.
    private static uint CountDatagrams(UdpStatistics statistics) => unchecked((uint)(
        statistics.DatagramsReceived + statistics.IncomingDatagramsDiscarded + statistics.IncomingDatagramsWithErrors));

    private Dictionary<string, long> ReadAdapterBytes()
    {
        var bytes = new Dictionary<string, long>(_adapters.Count);
        foreach (var adapter in _adapters)
        {
            try
            {
                bytes[adapter.Id] = adapter.GetIPStatistics().BytesReceived;
            }
            catch (NetworkInformationException)
            {
                // Kartu baru saja dicabut atau dimatikan. Daftarnya dibaca ulang di putaran berikutnya.
                _adaptersReadAt = null;
            }
        }

        return bytes;
    }

    private void RefreshAdapters()
    {
        var found = new Dictionary<AdapterInfo, NetworkInterface>(ReferenceEqualityComparer.Instance);
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (Describe(adapter) is { } info)
                found[info] = adapter;
        }

        _adapters = [.. AdapterSelection.Choose(found.Keys).Select(info => found[info])];
        _adaptersReadAt = time.GetTimestamp();

        var names = string.Join(", ", _adapters.Select(a => a.Name));
        if (names == _adapterNames)
            return;

        _adapterNames = names;
        if (_adapters.Count > 0)
            logger.LogInformation("Bandwidth dihitung dari kartu jaringan: {Adapters}", names);
        else
            logger.LogWarning("Tidak ada kartu jaringan yang aktif, jadi bandwidth tidak bisa dihitung");
    }

    private static AdapterInfo? Describe(NetworkInterface adapter)
    {
        try
        {
            var ip = adapter.GetIPProperties();
            return new AdapterInfo(
                adapter.Id,
                adapter.Name,
                IsUp: adapter.OperationalStatus == OperationalStatus.Up,
                IsLoopback: adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback,
                HasAddress: ip.UnicastAddresses.Count > 0,
                HasGateway: ip.GatewayAddresses.Count > 0);
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }
}
