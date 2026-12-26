using System.Net;
using GtpsGuard.Net;

namespace GtpsGuard.Tests.Net;

public class ClientAddressTests
{
    [Theory]
    [InlineData("1.2.3.4")]
    [InlineData("255.255.255.255")]
    [InlineData("2001:db8::1")]
    [InlineData("::1")]
    public void Text_survives_a_round_trip(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));

        Assert.Equal(text, address.ToString());
    }

    [Fact]
    public void Ipv4_inside_ipv6_is_the_same_visitor()
    {
        Assert.True(ClientAddress.TryParse("203.0.113.7", out var plain));

        Assert.Equal(plain, ClientAddress.From(IPAddress.Parse("::ffff:203.0.113.7")));
        Assert.Equal(plain, ClientAddress.From(IPAddress.Parse("203.0.113.7")));
        Assert.True(plain.IsIPv4);
    }

    [Fact]
    public void Bytes_from_a_packet_give_the_same_address_as_text()
    {
        Assert.True(ClientAddress.TryParse("203.0.113.7", out var v4));
        Assert.True(ClientAddress.TryParse("2001:db8:1:2:3:4:5:6", out var v6));

        Assert.Equal(v4, ClientAddress.FromIPv4([203, 0, 113, 7]));
        Assert.Equal(v6, ClientAddress.FromIPv6(IPAddress.Parse("2001:db8:1:2:3:4:5:6").GetAddressBytes()));
    }

    [Fact]
    public void Ipv6_visitors_are_grouped_by_their_64_bit_network()
    {
        Assert.True(ClientAddress.TryParse("2001:db8:1:2:aaaa::1", out var first));
        Assert.True(ClientAddress.TryParse("2001:db8:1:2:bbbb::9", out var second));
        Assert.True(ClientAddress.TryParse("2001:db8:1:3::1", out var neighbour));

        Assert.Equal(first.Network, second.Network);
        Assert.NotEqual(first.Network, neighbour.Network);
    }

    [Fact]
    public void Ipv4_visitors_are_never_grouped()
    {
        Assert.True(ClientAddress.TryParse("203.0.113.7", out var address));

        Assert.Equal(address, address.Network);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.2.3")]
    [InlineData("010.1.1.1")]
    [InlineData("0x7f.1.1.1")]
    [InlineData("1.2.3.256")]
    [InlineData(" 1.2.3.4")]
    [InlineData("fe80::1%4")]
    [InlineData("pemain")]
    public void Unusual_spelling_is_refused(string text)
    {
        Assert.False(ClientAddress.TryParse(text, out _));
    }
}
