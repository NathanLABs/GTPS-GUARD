using System.Buffers.Binary;
using GtpsGuard.Net;

namespace GtpsGuard.Filtering;

public readonly ref struct UdpPacket
{
    private const int IPv4HeaderLength = 20;
    private const int IPv6HeaderLength = 40;
    private const int UdpHeaderLength = 8;
    private const int FragmentOffset = 0x1FFF;

    private const byte UdpProtocol = 17;
    private const byte HopByHop = 0;
    private const byte Routing = 43;
    private const byte DestinationOptions = 60;

    public ClientAddress Source { get; private init; }

    public ClientAddress Destination { get; private init; }

    public ushort SourcePort { get; private init; }

    public ushort DestinationPort { get; private init; }

    public ReadOnlySpan<byte> Payload { get; private init; }

    // 0 = batasnya gak ketemu
    public static int LengthOf(ReadOnlySpan<byte> batch)
    {
        if (batch.Length < IPv4HeaderLength)
            return 0;

        var (length, shortest) = (batch[0] >> 4) switch
        {
            4 => (UInt16At(batch, 2), IPv4HeaderLength),
            6 => (UInt16At(batch, 4) + IPv6HeaderLength, IPv6HeaderLength),
            _ => (0, IPv4HeaderLength)
        };

        return length >= shortest && length <= batch.Length ? length : 0;
    }

    public static bool TryRead(ReadOnlySpan<byte> bytes, out UdpPacket packet)
    {
        packet = default;

        var length = LengthOf(bytes);
        if (length == 0)
            return false;

        bytes = bytes[..length];
        var isIPv4 = bytes[0] >> 4 == 4;
        var start = isIPv4 ? UdpStartInIPv4(bytes) : UdpStartInIPv6(bytes);
        if (start == 0 || start + UdpHeaderLength > length)
            return false;

        var udp = bytes[start..];
        var udpLength = UInt16At(udp, 4);
        if (udpLength < UdpHeaderLength || udpLength > udp.Length)
            return false;

        packet = new UdpPacket
        {
            Source = isIPv4 ? ClientAddress.FromIPv4(bytes[12..]) : ClientAddress.FromIPv6(bytes[8..]),
            Destination = isIPv4 ? ClientAddress.FromIPv4(bytes[16..]) : ClientAddress.FromIPv6(bytes[24..]),
            SourcePort = UInt16At(udp, 0),
            DestinationPort = UInt16At(udp, 2),
            Payload = udp[UdpHeaderLength..udpLength]
        };
        return true;
    }

    private static int UdpStartInIPv4(ReadOnlySpan<byte> bytes)
    {
        var start = (bytes[0] & 0x0F) * 4;
        var isUsable = start >= IPv4HeaderLength && bytes[9] == UdpProtocol && (UInt16At(bytes, 6) & FragmentOffset) == 0;
        return isUsable ? start : 0;
    }

    private static int UdpStartInIPv6(ReadOnlySpan<byte> bytes)
    {
        var next = bytes[6];
        var start = IPv6HeaderLength;
        while (next is HopByHop or Routing or DestinationOptions && start + UdpHeaderLength <= bytes.Length)
        {
            next = bytes[start];
            start += (bytes[start + 1] + 1) * 8;
        }

        return next == UdpProtocol ? start : 0;
    }

    private static ushort UInt16At(ReadOnlySpan<byte> bytes, int index) => BinaryPrimitives.ReadUInt16BigEndian(bytes[index..]);
}
