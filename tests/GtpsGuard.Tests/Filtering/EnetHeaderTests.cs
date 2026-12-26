using GtpsGuard.Filtering;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Filtering;

public class EnetHeaderTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Connection_request_is_recognised_in_both_header_styles(bool isNewHeader, bool isCompressed)
    {
        Assert.True(EnetHeader.LooksLikeConnect(EnetPackets.Connect(isNewHeader, isCompressed)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1023)]
    [InlineData(4094)]
    public void Packet_of_a_connected_player_is_not_a_connection_request(int peer)
    {
        Assert.False(EnetHeader.LooksLikeConnect(EnetPackets.Data(peer)));
    }

    [Theory]
    [InlineData(15, false)]
    [InlineData(16, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    [InlineData(1400, false)]
    public void Connection_request_has_a_known_size(int length, bool expected)
    {
        byte[] payload = [.. EnetPackets.Connect(), .. new byte[length]];

        Assert.Equal(expected, EnetHeader.LooksLikeConnect(payload.AsSpan(0, length)));
    }

    [Theory]
    [InlineData(0xFFFF)]
    [InlineData(0x0FFF)]
    [InlineData(0x9FFF)]
    public void Flags_no_client_sends_are_not_a_connection_request(int start)
    {
        byte[] payload = [(byte)(start >> 8), (byte)start, .. new byte[50]];

        Assert.False(EnetHeader.LooksLikeConnect(payload));
    }

    [Fact]
    public void Random_bytes_are_rarely_taken_for_a_connection_request()
    {
        var random = new Random(17091);
        var payload = new byte[60];
        var mistakes = 0;
        for (var i = 0; i < 1_000_000; i++)
        {
            random.NextBytes(payload);
            if (EnetHeader.LooksLikeConnect(payload))
                mistakes++;
        }

        Assert.InRange(mistakes, 1, 120);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    public void Tiny_packets_are_handled(int length)
    {
        Assert.False(EnetHeader.LooksLikeConnect(new byte[length]));
    }
}
