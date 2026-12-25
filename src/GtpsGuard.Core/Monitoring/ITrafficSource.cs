namespace GtpsGuard.Monitoring;

public sealed record TrafficReading(
    uint UdpDatagrams, IReadOnlyDictionary<string, long> AdapterBytes, long TcpConnections);

public interface ITrafficSource
{
    TrafficReading Read();
}
