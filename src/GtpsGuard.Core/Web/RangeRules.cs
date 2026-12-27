using System.Globalization;

namespace GtpsGuard.Web;

public enum RangeAction
{
    Allow,

    // cuma satu rentang, soalnya puluhan rentang sekaligus itu cara lama bikin server kewalahan
    Limit,
    Block
}

public sealed class RangeRules(RangeAction usual, IReadOnlyDictionary<string, RangeAction> byPath)
{
    private readonly (PathList Path, RangeAction Action)[] _rules =
        [.. byPath.OrderByDescending(rule => rule.Key.Length).Select(rule => (new PathList([rule.Key]), rule.Value))];

    public bool IsAccepted(string path, string header)
    {
        var action = usual;
        foreach (var (rule, ruleAction) in _rules)
        {
            if (!rule.Contains(path))
                continue;

            action = ruleAction;
            break;
        }

        return action switch
        {
            RangeAction.Allow => true,
            RangeAction.Limit => IsSingleRange(header),
            _ => false
        };
    }

    private static bool IsSingleRange(string header)
    {
        const string unit = "bytes=";
        if (!header.StartsWith(unit, StringComparison.OrdinalIgnoreCase) || header[unit.Length..].Split('-') is not [var first, var last])
            return false;

        return (first.Length, last.Length) switch
        {
            (0, 0) => false,
            (0, _) => TryRead(last, out _),
            (_, 0) => TryRead(first, out _),
            _ => TryRead(first, out var from) && TryRead(last, out var until) && from <= until
        };
    }

    private static bool TryRead(string text, out long value) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
