using System.Net;
using GtpsGuard.Filtering;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Filtering;

public class UdpPacketTests
{
    private static readonly IPAddress Player = IPAddress.Parse("203.0.113.7");
    private static readonly IPAddress Server = IPAddress.Parse("198.51.100.1");
    private static readonly byte[] Payload = [1, 2, 3, 4, 5];

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("2001:db8::7")]
    public void Sender_ports_and_payload_are_read(string player)
    {
        Assert.True(UdpPacket.TryRead(Packets.Udp(player, 50123, Payload), out var packet));

        Assert.Equal(player, packet.Source.ToString());
        Assert.Equal(50123, packet.SourcePort);
        Assert.Equal(17091, packet.DestinationPort);
        Assert.Equal(Payload, packet.Payload);
    }

    [Fact]
    public void Server_reply_shows_the_player_as_the_destination()
    {
        var reply = Packets.Udp("198.51.100.1", 17091, Payload, to: "203.0.113.7", toPort: 50123);

        Assert.True(UdpPacket.TryRead(reply, out var packet));

        Assert.Equal("203.0.113.7", packet.Destination.ToString());
        Assert.Equal(50123, packet.DestinationPort);
        Assert.Equal(17091, packet.SourcePort);
    }

    [Fact]
    public void Ipv4_options_are_skipped()
    {
        var bytes = Packets.IPv4(Player, Server, Packets.UdpSegment(1000, 17091, Payload), optionBytes: 12);

        Assert.True(UdpPacket.TryRead(bytes, out var packet));

        Assert.Equal(1000, packet.SourcePort);
        Assert.Equal(Payload, packet.Payload);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    [InlineData(43)]
    public void Ipv6_extension_headers_are_skipped(byte extension)
    {
        byte[] body = [17, 0, 0, 0, 0, 0, 0, 0, .. Packets.UdpSegment(1000, 17091, Payload)];
        var bytes = Packets.IPv6(IPAddress.Parse("2001:db8::7"), IPAddress.Parse("2001:db8::1"), body, extension);

        Assert.True(UdpPacket.TryRead(bytes, out var packet));

        Assert.Equal(1000, packet.SourcePort);
        Assert.Equal(Payload, packet.Payload);
    }

    [Fact]
    public void Bytes_after_the_datagram_are_not_payload()
    {
        byte[] padded = [.. Packets.Udp("203.0.113.7", 1000, Payload), 9, 9, 9];

        Assert.True(UdpPacket.TryRead(padded, out var packet));

        Assert.Equal(Payload, packet.Payload);
    }

    [Fact]
    public void Tcp_and_later_fragments_are_not_understood()
    {
        var segment = Packets.UdpSegment(1000, 17091, Payload);

        Assert.False(UdpPacket.TryRead(Packets.IPv4(Player, Server, segment, protocol: 6), out _));
        Assert.False(UdpPacket.TryRead(Packets.IPv4(Player, Server, segment, fragment: 0x2010), out _));
        Assert.False(UdpPacket.TryRead(
            Packets.IPv6(IPAddress.Parse("2001:db8::7"), IPAddress.Parse("2001:db8::1"), segment, nextHeader: 44), out _));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(9_000)]
    public void Datagram_length_that_cannot_be_true_is_not_understood(ushort length)
    {
        var bytes = Packets.Udp("203.0.113.7", 1000, Payload);
        bytes[24] = (byte)(length >> 8);
        bytes[25] = (byte)length;

        Assert.False(UdpPacket.TryRead(bytes, out _));
    }

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("2001:db8::7")]
    public void Any_truncated_packet_is_refused_without_an_exception(string player)
    {
        var bytes = Packets.Udp(player, 1000, Payload);

        for (var length = 0; length < bytes.Length; length++)
            Assert.False(UdpPacket.TryRead(bytes.AsSpan(0, length), out _), $"panjang {length}");
    }

    [Fact]
    public void Packet_too_short_for_what_its_header_promises_is_refused()
    {
        var player = IPAddress.Parse("2001:db8::7");

        Assert.False(UdpPacket.TryRead(Packets.IPv4(Player, Server, new byte[5]), out _));
        Assert.False(UdpPacket.TryRead(Packets.IPv6(player, player, [17, 255, 0, 0, 0, 0, 0, 0], nextHeader: 0), out _));
    }

    [Fact]
    public void Random_bytes_never_cause_an_exception()
    {
        var random = new Random(17091);
        var bytes = new byte[120];
        for (var i = 0; i < 200_000; i++)
        {
            random.NextBytes(bytes);
            bytes[0] = (byte)(i % 2 == 0 ? 0x40 | (bytes[0] & 0x0F) : 0x60);
            UdpPacket.TryRead(bytes.AsSpan(0, random.Next(bytes.Length)), out _);
        }
    }

    [Theory]
    [InlineData("203.0.113.7")]
    [InlineData("2001:db8::7")]
    public void Length_of_one_packet_inside_a_batch_is_found(string player)
    {
        var first = Packets.Udp(player, 1000, Payload);
        byte[] batch = [.. first, .. Packets.Udp("203.0.113.9", 1000, Payload)];

        Assert.Equal(first.Length, UdpPacket.LengthOf(batch));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x45, 0, 0 })]
    [InlineData(new byte[] { 0x45, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0x45, 0, 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0x99, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
    public void Length_that_makes_no_sense_is_reported_as_zero(byte[] bytes)
    {
        Assert.Equal(0, UdpPacket.LengthOf(bytes));
    }
}
