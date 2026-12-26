using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace GtpsGuard.Tests.Support;

internal static class Packets
{
    public const int GamePort = 17091;

    public static byte[] Udp(string from, int fromPort, ReadOnlySpan<byte> payload, string? to = null, int toPort = GamePort)
    {
        var source = IPAddress.Parse(from);
        return source.AddressFamily == AddressFamily.InterNetwork
            ? IPv4(source, IPAddress.Parse(to ?? "198.51.100.1"), UdpSegment(fromPort, toPort, payload))
            : IPv6(source, IPAddress.Parse(to ?? "2001:db8:ffff::1"), UdpSegment(fromPort, toPort, payload));
    }

    public static byte[] IPv4(
        IPAddress source, IPAddress destination, ReadOnlySpan<byte> body, byte protocol = 17, int optionBytes = 0,
        ushort fragment = 0)
    {
        var headerLength = 20 + optionBytes;
        var packet = new byte[headerLength + body.Length];
        packet[0] = (byte)(0x40 | (headerLength / 4));
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)packet.Length);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), fragment);
        packet[8] = 64;
        packet[9] = protocol;
        source.GetAddressBytes().CopyTo(packet, 12);
        destination.GetAddressBytes().CopyTo(packet, 16);
        body.CopyTo(packet.AsSpan(headerLength));
        return packet;
    }

    public static byte[] IPv6(IPAddress source, IPAddress destination, ReadOnlySpan<byte> body, byte nextHeader = 17)
    {
        var packet = new byte[40 + body.Length];
        packet[0] = 0x60;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), (ushort)body.Length);
        packet[6] = nextHeader;
        packet[7] = 64;
        source.GetAddressBytes().CopyTo(packet, 8);
        destination.GetAddressBytes().CopyTo(packet, 24);
        body.CopyTo(packet.AsSpan(40));
        return packet;
    }

    public static byte[] UdpSegment(int fromPort, int toPort, ReadOnlySpan<byte> payload)
    {
        var segment = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(segment, (ushort)fromPort);
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)toPort);
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(4), (ushort)segment.Length);
        payload.CopyTo(segment.AsSpan(8));
        return segment;
    }
}
