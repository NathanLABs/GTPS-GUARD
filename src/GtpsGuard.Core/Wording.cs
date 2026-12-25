using System.Globalization;

namespace GtpsGuard;

public static class Wording
{
    private static readonly NumberFormatInfo Indonesian = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ","
    };

    public static string Whole(double value) => value.ToString("N0", Indonesian);

    public static string OneDecimal(double value) => value.ToString("N1", Indonesian);

    public static string Duration(TimeSpan duration)
    {
        (int Count, string Unit)[] parts =
        [
            (duration.Days, "hari"), (duration.Hours, "jam"), (duration.Minutes, "menit"), (duration.Seconds, "detik")
        ];

        var shown = parts.SkipWhile(p => p.Count == 0).Take(2).Where(p => p.Count > 0).ToList();
        return shown.Count == 0 ? "0 detik" : string.Join(' ', shown.Select(p => $"{p.Count} {p.Unit}"));
    }
}
