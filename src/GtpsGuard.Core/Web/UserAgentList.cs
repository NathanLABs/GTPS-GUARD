namespace GtpsGuard.Web;

public sealed class UserAgentList(IReadOnlyList<string> parts)
{
    public const string Missing = "(kosong)";

    public IReadOnlyList<string> Parts => parts;

    public bool Contains(string userAgent)
    {
        foreach (var part in parts)
        {
            if (part == Missing ? userAgent.Length == 0 : userAgent.Contains(part, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
