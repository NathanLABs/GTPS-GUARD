namespace GtpsGuard.Net;

public sealed class AddressSet
{
    private readonly AddressRange[] _ranges;

    private AddressSet(AddressRange[] ranges) => _ranges = ranges;

    public static AddressSet Empty { get; } = new([]);

    public IReadOnlyList<AddressRange> Ranges => _ranges;

    public static AddressSet From(IEnumerable<AddressRange> ranges)
    {
        var merged = new List<AddressRange>();
        foreach (var range in ranges.OrderBy(r => r.First.Value))
        {
            if (merged.Count > 0 && Touches(merged[^1], range))
                merged[^1] = merged[^1] with { Last = Max(merged[^1].Last, range.Last) };
            else
                merged.Add(range);
        }

        return merged.Count == 0 ? Empty : new AddressSet([.. merged]);
    }

    public AddressSet Except(AddressSet excluded)
    {
        var left = new List<AddressRange>();
        var next = 0;
        foreach (var range in _ranges)
        {
            while (next < excluded._ranges.Length && excluded._ranges[next].Last < range.First)
                next++;

            Cut(range, excluded._ranges.AsSpan(next), left);
        }

        return left.Count == 0 ? Empty : new AddressSet([.. left]);
    }

    public bool Contains(ClientAddress address)
    {
        var low = 0;
        var high = _ranges.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            ref readonly var range = ref _ranges[middle];

            if (address < range.First)
                high = middle - 1;
            else if (address > range.Last)
                low = middle + 1;
            else
                return true;
        }

        return false;
    }

    public bool Covers(AddressRange range) => _ranges.Any(r => r.Contains(range.First) && r.Contains(range.Last));

    private static void Cut(AddressRange range, ReadOnlySpan<AddressRange> holes, List<AddressRange> left)
    {
        var first = range.First;
        foreach (var hole in holes)
        {
            if (hole.First > range.Last)
                break;

            if (hole.First > first)
                left.Add(new AddressRange(first, new ClientAddress(hole.First.Value - 1)));

            if (hole.Last >= range.Last)
                return;

            first = new ClientAddress(hole.Last.Value + 1);
        }

        left.Add(new AddressRange(first, range.Last));
    }

    private static bool Touches(AddressRange before, AddressRange after) =>
        after.First <= before.Last
        || (after.First.Value == before.Last.Value + 1 && after.First.IsIPv4 == before.Last.IsIPv4);

    private static ClientAddress Max(ClientAddress a, ClientAddress b) => a > b ? a : b;
}
