using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.Web;

public class ForwardedForTests
{
    private static readonly AddressSet Trusted = Addresses.Set("198.51.100.0/24", "2001:db8:aaaa::/48");

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("1.1.1.1, 203.0.113.7", "203.0.113.7")]
    [InlineData("1.1.1.1, 203.0.113.7, 198.51.100.9", "203.0.113.7")]
    [InlineData("203.0.113.7:51234", "203.0.113.7")]
    [InlineData("[2001:db8::7]:51234", "2001:db8::7")]
    [InlineData("2001:db8::7", "2001:db8::7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData(" 203.0.113.7 ", "203.0.113.7")]
    public void Visitor_is_the_last_address_that_is_not_a_trusted_proxy(string header, string expected)
    {
        Assert.Equal(expected, ForwardedFor.FindVisitor([header], Trusted).ToString());
    }

    [Fact]
    public void Several_headers_are_read_as_one_long_list()
    {
        Assert.Equal("203.0.113.7", ForwardedFor.FindVisitor(["1.1.1.1", "203.0.113.7", "198.51.100.9"], Trusted).ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("1.1.1.1, <script>")]
    [InlineData("203.0.113.7:")]
    [InlineData("[2001:db8::7")]
    [InlineData("999.1.1.1")]
    public void Nonsense_in_the_last_place_gives_no_visitor(string header)
    {
        Assert.Null(ForwardedFor.FindVisitor([header], Trusted));
    }

    [Fact]
    public void Nonsense_behind_a_trusted_proxy_falls_back_to_that_proxy()
    {
        Assert.Equal("198.51.100.9", ForwardedFor.FindVisitor(["bukan alamat, 198.51.100.9"], Trusted).ToString());
        Assert.Equal("198.51.100.8", ForwardedFor.FindVisitor(["198.51.100.8, 198.51.100.9"], Trusted).ToString());
    }

    [Fact]
    public void Endless_list_is_not_read_to_the_end()
    {
        var header = "203.0.113.7" + string.Concat(Enumerable.Repeat(", 198.51.100.9", 100_000));

        Assert.Equal("198.51.100.9", ForwardedFor.FindVisitor([header], Trusted).ToString());
    }

    [Fact]
    public void Missing_header_gives_no_visitor()
    {
        Assert.Null(ForwardedFor.FindVisitor([], Trusted));
        Assert.Null(ForwardedFor.FindVisitor([null], Trusted));
    }
}
