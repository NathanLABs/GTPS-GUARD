namespace GtpsGuard;

internal static class Suggestion
{
    /// <summary>Mencari nama yang paling mirip, atau null bila tidak ada yang cukup mirip.</summary>
    public static string? Closest(string unknown, IReadOnlyCollection<string> known)
    {
        var partial = known.FirstOrDefault(k =>
            unknown.Length >= 3 && k.Contains(unknown, StringComparison.OrdinalIgnoreCase));
        if (partial is not null)
            return partial;

        var closest = known
            .Select(k => (Key: k, Distance: EditDistance(unknown.ToLowerInvariant(), k.ToLowerInvariant())))
            .OrderBy(k => k.Distance)
            .FirstOrDefault();

        // Dua huruf yang tertukar dihitung sebagai jarak 2.
        var tolerance = unknown.Length < 4 ? 1 : Math.Max(2, unknown.Length / 4);
        return closest.Key is not null && closest.Distance <= tolerance ? closest.Key : null;
    }

    // Jarak Levenshtein: jumlah huruf yang harus ditambah, dihapus, atau diganti.
    private static int EditDistance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        var current = new int[b.Length + 1];

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var replace = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(replace, Math.Min(previous[j], current[j - 1]) + 1);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
