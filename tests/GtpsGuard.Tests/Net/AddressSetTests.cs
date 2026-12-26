using GtpsGuard.Net;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Net;

public class AddressSetTests
{
    [Fact]
    public void Contains_every_address_of_its_ranges_and_nothing_else()
    {
        var set = Set("192.0.2.0/24", "198.51.100.7", "2001:db8::/32");

        Assert.True(set.Contains(Address("192.0.2.0")));
        Assert.True(set.Contains(Address("192.0.2.255")));
        Assert.True(set.Contains(Address("198.51.100.7")));
        Assert.True(set.Contains(Address("2001:db8:ffff::1")));
        Assert.False(set.Contains(Address("192.0.1.255")));
        Assert.False(set.Contains(Address("192.0.3.0")));
        Assert.False(set.Contains(Address("198.51.100.8")));
        Assert.False(set.Contains(Address("2001:db9::")));
    }

    [Fact]
    public void Empty_set_contains_nobody()
    {
        Assert.False(AddressSet.Empty.Contains(Address("192.0.2.1")));
        Assert.Empty(AddressSet.Empty.Ranges);
    }

    [Fact]
    public void Overlapping_and_neighbouring_ranges_become_one()
    {
        var set = Set("192.0.2.128/25", "192.0.2.0/25", "192.0.2.77", "192.0.2.64/26");

        Assert.Equal("192.0.2.0/24", Assert.Single(set.Ranges).ToString());
    }

    [Fact]
    public void Ranges_of_different_families_are_kept_apart()
    {
        var set = Set("255.255.255.255", "0.0.0.0", "::1");

        Assert.Equal(3, set.Ranges.Count);
    }

    [Fact]
    public void Excluded_addresses_are_cut_out_of_a_wider_range()
    {
        var set = Set("192.0.2.0/24", "198.51.100.7").Except(Set("192.0.2.10", "192.0.2.0", "192.0.2.255", "198.51.100.0/24"));

        Assert.Equal(["192.0.2.1-192.0.2.9", "192.0.2.11-192.0.2.254"], set.Ranges.Select(r => r.ToString()));
    }

    [Theory]
    [InlineData("192.0.2.0/25", true)]
    [InlineData("192.0.2.9", true)]
    [InlineData("192.0.2.0/24", false)]
    [InlineData("198.51.100.0/24", false)]
    [InlineData("203.0.113.0/24", false)]
    public void Range_is_covered_only_when_every_address_of_it_is(string text, bool expected)
    {
        var set = Set("192.0.2.0/25", "198.51.100.0", "198.51.100.255");
        Assert.True(AddressRange.TryParse(text, out var range, out _));

        Assert.Equal(expected, set.Covers(range));
    }

    [Fact]
    public void Agrees_with_a_plain_search_on_random_ranges()
    {
        var random = new Random(20261226);
        for (var round = 0; round < 200; round++)
        {
            var blocked = RandomRanges(random, 12);
            var excluded = RandomRanges(random, 6);
            var set = AddressSet.From(blocked).Except(AddressSet.From(excluded));

            for (var last = 0; last < 256; last++)
            {
                var address = Address($"192.0.2.{last}");
                var expected = blocked.Any(r => r.Contains(address)) && !excluded.Any(r => r.Contains(address));
                Assert.True(expected == set.Contains(address), $"putaran {round}, alamat {address}");
            }
        }
    }

    [Fact]
    public void Searching_does_not_allocate()
    {
        var set = Set([.. Enumerable.Range(0, 1000).Select(i => $"10.{i / 256}.{i % 256}.0/30")]);
        var address = Address("10.1.7.2");

        Assert.Equal(0, Allocation.Of(() =>
        {
            for (var i = 0; i < 1000; i++)
                set.Contains(address);
        }));
    }

    private static List<AddressRange> RandomRanges(Random random, int count) =>
    [
        .. Enumerable.Range(0, count).Select(_ =>
        {
            var first = random.Next(256);
            return new AddressRange(Address($"192.0.2.{first}"), Address($"192.0.2.{random.Next(first, Math.Min(256, first + 40))}"));
        })
    ];

    private static AddressSet Set(params string[] ranges) => AddressSet.From(ranges.Select(text =>
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return range;
    }));

    private static ClientAddress Address(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));
        return address;
    }
}
