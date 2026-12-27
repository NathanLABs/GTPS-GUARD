namespace GtpsGuard.Web;

// yang diakhiri garis miring berarti semua isi folder itu
public sealed class PathList(IReadOnlyList<string> paths)
{
    public IReadOnlyList<string> Paths => paths;

    public bool Contains(string path)
    {
        foreach (var entry in paths)
        {
            if (path.Equals(entry, StringComparison.OrdinalIgnoreCase))
                return true;

            if (entry.EndsWith('/')
                && (path.StartsWith(entry, StringComparison.OrdinalIgnoreCase)
                    || path.AsSpan().Equals(entry.AsSpan(0, entry.Length - 1), StringComparison.OrdinalIgnoreCase) && path.Length > 0))
                return true;
        }

        return false;
    }
}
