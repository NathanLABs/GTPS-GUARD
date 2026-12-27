using System.Net;
using System.Text.RegularExpressions;
using GtpsGuard.Net;

namespace GtpsGuard.Reports;

// alamat yang sama selalu dapat nama yang sama, jadi kejadiannya masih bisa diurutkan
public sealed partial class TextMasker(IEnumerable<(string Text, string Replacement)> privateWords)
{
    private const string Removed = "[dihapus]";

    // ada di hampir semua server, jadi bukan petunjuk siapa pemiliknya
    private static readonly string[] CommonNames = ["Administrator", "SYSTEM"];

    private readonly Dictionary<ClientAddress, string> _names = [];
    private readonly (Regex Word, string Replacement)[] _privateWords =
    [
        .. privateWords
            .Where(word => word.Text.Trim().Length >= 3 && !CommonNames.Contains(word.Text, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(word => word.Text.Length)
            .Select(word => (WholeWord(word.Text), word.Replacement))
    ];

    public string Clean(string text)
    {
        text = SecretUrl().Replace(text, Removed);
        text = SecretField().Replace(text, $"$1\"{Removed}\"");
        text = PasswordHash().Replace(text, Removed);
        text = LongToken().Replace(text, Removed);
        text = UserFolder().Replace(text, "$1***");
        text = MaybeIPv6().Replace(text, Mask);
        text = MaybeIPv4().Replace(text, Mask);
        foreach (var (word, replacement) in _privateWords)
            text = word.Replace(text, _ => replacement);
        return text;
    }

    private static Regex WholeWord(string text) => new(
        $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(text)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private string Mask(Match match)
    {
        if (!IPAddress.TryParse(match.Value, out var parsed))
            return match.Value;

        // 127.0.0.1, 0.0.0.0, dan kawan-kawannya bukan alamat siapa-siapa
        if (IPAddress.IsLoopback(parsed) || parsed.Equals(IPAddress.Any) || parsed.Equals(IPAddress.IPv6Any) || parsed.Equals(IPAddress.Broadcast))
            return match.Value;

        var address = ClientAddress.From(parsed);
        if (!_names.TryGetValue(address, out var name))
            _names[address] = name = $"ip-{_names.Count + 1}";
        return name;
    }

    [GeneratedRegex(@"https?://[^\s""']*(webhooks?|token|key)[^\s""']*", RegexOptions.IgnoreCase)]
    private static partial Regex SecretUrl();

    [GeneratedRegex(@"(""[^""]*(?:password|secret|token|webhook|rahasia)[^""]*""\s*:\s*)""[^""]*""", RegexOptions.IgnoreCase)]
    private static partial Regex SecretField();

    [GeneratedRegex(@"pbkdf2-sha256\$[^\s""']*")]
    private static partial Regex PasswordHash();

    [GeneratedRegex(@"(?<![A-Za-z0-9+/_-])[A-Za-z0-9+/_-]*[A-Za-z0-9]{12}[A-Za-z0-9+_-]{31,}={0,2}")]
    private static partial Regex LongToken();

    [GeneratedRegex(@"([A-Za-z]:[\\/]+Users[\\/]+)[^\\/\r\n""]+", RegexOptions.IgnoreCase)]
    private static partial Regex UserFolder();

    [GeneratedRegex(@"(?<![\w:.])(?=[0-9A-Fa-f]*:[0-9A-Fa-f:.]*:)[0-9A-Fa-f:]+(?:(?:\d{1,3}\.){3}\d{1,3})?(?![\w:]|\.\d)")]
    private static partial Regex MaybeIPv6();

    [GeneratedRegex(@"(?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?![\w]|\.\d)")]
    private static partial Regex MaybeIPv4();
}
