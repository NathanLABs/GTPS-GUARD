namespace GtpsGuard.Web;

// yang diakhiri garis miring berarti semua isi folder itu
public sealed class PathList(IReadOnlyList<string> paths)
{
    public IReadOnlyList<string> Paths => paths;

    // buat halaman berpassword: yang ditulis aneh-aneh pun harus tetap kena
    public bool Covers(string path) => Contains(path) || Contains(Simplify(path));

    private static string Simplify(string path)
    {
        // %252e itu %2e yang disandikan dua kali
        for (var i = 0; i < 3 && path.Contains('%'); i++)
            path = Uri.UnescapeDataString(path);

        var folders = new List<string>();
        foreach (var part in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = part.Split(';')[0];
            if (name == "..")
                folders.RemoveRange(Math.Max(0, folders.Count - 1), Math.Min(1, folders.Count));
            else if (name is not ("." or ""))
                folders.Add(name);
        }

        return "/" + string.Join('/', folders);
    }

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
