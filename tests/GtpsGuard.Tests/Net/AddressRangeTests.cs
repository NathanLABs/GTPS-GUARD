using GtpsGuard.Net;

namespace GtpsGuard.Tests.Net;

public class AddressRangeTests
{
    [Theory]
    [InlineData("192.0.2.0/24", "192.0.2.0", "192.0.2.255")]
    [InlineData("10.0.0.0/8", "10.0.0.0", "10.255.255.255")]
    [InlineData("192.0.2.9", "192.0.2.9", "192.0.2.9")]
    [InlineData("192.0.2.9/32", "192.0.2.9", "192.0.2.9")]
    [InlineData("0.0.0.0/0", "0.0.0.0", "255.255.255.255")]
    [InlineData("2001:db8::/32", "2001:db8::", "2001:db8:ffff:ffff:ffff:ffff:ffff:ffff")]
    [InlineData("2001:db8::5", "2001:db8::5", "2001:db8::5")]
    public void Range_covers_exactly_its_network(string text, string first, string last)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out _));

        Assert.Equal(first, range.First.ToString());
        Assert.Equal(last, range.Last.ToString());
    }

    [Fact]
    public void Everything_in_ipv4_does_not_reach_into_ipv6()
    {
        Assert.True(AddressRange.TryParse("0.0.0.0/0", out var all, out _));

        Assert.False(all.Contains(Address("2001:db8::1")));
        Assert.False(all.Contains(Address("::1")));
    }

    [Theory]
    [InlineData("::/0")]
    [InlineData("::/64")]
    public void Ipv6_range_that_would_swallow_all_of_ipv4_is_refused(string text)
    {
        Assert.False(AddressRange.TryParse(text, out _, out var problem));

        Assert.Contains("2000::/3", problem);
    }

    [Theory]
    [InlineData("192.0.2.9/24", "192.0.2.0/24")]
    [InlineData("2001:db8::9/64", "2001:db8::/64")]
    public void Address_that_is_not_the_start_of_its_network_gets_a_suggestion(string text, string suggestion)
    {
        Assert.False(AddressRange.TryParse(text, out _, out var problem));

        Assert.Contains(suggestion, problem);
    }

    [Theory]
    [InlineData("192.0.2.0/33")]
    [InlineData("192.0.2.0/-1")]
    [InlineData("192.0.2.0/")]
    [InlineData("192.0.2.0/2 4")]
    [InlineData("192.0.2.0/024")]
    [InlineData("192.0.2.0/24/8")]
    [InlineData("2001:db8::/129")]
    [InlineData("192.0.2/24")]
    [InlineData("/24")]
    [InlineData("")]
    public void Broken_range_is_refused_with_a_reason(string text)
    {
        Assert.False(AddressRange.TryParse(text, out _, out var problem));

        Assert.NotEmpty(problem);
    }

    [Theory]
    [InlineData("192.0.2.0/24")]
    [InlineData("192.0.2.9")]
    [InlineData("10.0.0.0/8")]
    [InlineData("0.0.0.0/0")]
    [InlineData("2001:db8::/32")]
    [InlineData("2001:db8::9")]
    public void Range_is_written_back_the_way_it_was_read(string text)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out _));

        Assert.Equal(text, range.ToString());
    }

    [Theory]
    [InlineData("10.0.0.0/8", false)]
    [InlineData("10.0.0.0/7", true)]
    [InlineData("0.0.0.0/0", true)]
    [InlineData("2001::/16", false)]
    [InlineData("2000::/15", true)]
    [InlineData("2000::/3", true)]
    public void Range_that_covers_a_large_part_of_the_internet_is_recognised(string text, bool isTooWide)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out _));

        Assert.Equal(isTooWide, range.IsTooWideToBlock);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.0/8", true)]
    [InlineData("::1", true)]
    [InlineData("::", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("203.0.113.7", false)]
    [InlineData("2001:db8::1", false)]
    public void Addresses_of_this_computer_are_recognised(string text, bool expected)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out _));

        Assert.Equal(expected, range.IsThisComputer);
    }

    [Fact]
    public void Merged_range_that_is_no_network_is_written_as_from_and_to()
    {
        var range = new AddressRange(Address("192.0.2.5"), Address("192.0.2.9"));

        Assert.Equal("192.0.2.5-192.0.2.9", range.ToString());
        Assert.Equal(
            "192.0.2.1-192.0.2.254", new AddressRange(Address("192.0.2.1"), Address("192.0.2.254")).ToString());
    }

    private static ClientAddress Address(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));
        return address;
    }
}
