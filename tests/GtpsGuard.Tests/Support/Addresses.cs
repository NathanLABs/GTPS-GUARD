using GtpsGuard.Net;

namespace GtpsGuard.Tests.Support;

public static class Addresses
{
    public static AddressRange Range(string text)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return range;
    }

    public static AddressSet Set(params string[] ranges) => AddressSet.From(ranges.Select(Range));

    public static ClientAddress One(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));
        return address;
    }
}
