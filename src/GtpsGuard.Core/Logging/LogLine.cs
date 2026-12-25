using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Logging;

/// <summary>
/// Mengubah catatan menjadi satu baris teks. Isi pesan bisa berasal dari pengunjung, jadi karakter
/// yang bisa memalsukan baris log atau mengacaukan tampilan console ditulis sebagai kode biasa.
/// </summary>
public static class LogLine
{
    private const int MaxMessageLength = 2_000;
    private const string ErrorLinePrefix = "    | ";

    public static string ForFile(LogEntry entry)
    {
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{entry.Time:yyyy-MM-dd HH:mm:ss.fff zzz} [{NameOf(entry.Level)}] {entry.Source}: {Clean(entry.Message)}");

        if (entry.Error is null)
            return line;

        var text = new StringBuilder(line);
        foreach (var errorLine in entry.Error.ToString().Split('\n'))
            text.AppendLine().Append(ErrorLinePrefix).Append(Clean(errorLine.TrimEnd('\r')));

        return text.ToString();
    }

    public static string ForConsole(LogEntry entry)
    {
        var reason = entry.Error is null ? "" : $" ({Clean(entry.Error.Message)})";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{entry.Time:HH:mm:ss} [{NameOf(entry.Level)}] {Clean(entry.Message)}{reason}");
    }

    private static string NameOf(LogLevel level) => level switch
    {
        LogLevel.Critical => "FATAL",
        LogLevel.Error => "ERROR",
        LogLevel.Warning => "WARN",
        LogLevel.Information => "INFO",
        _ => "DEBUG"
    };

    private static string Clean(string text)
    {
        var isTooLong = text.Length > MaxMessageLength;
        if (!isTooLong && !text.Any(IsUnsafe))
            return text;

        var result = new StringBuilder(MaxMessageLength);
        foreach (var character in text.AsSpan(0, Math.Min(text.Length, MaxMessageLength)))
        {
            _ = character switch
            {
                '\r' => result.Append(@"\r"),
                '\n' => result.Append(@"\n"),
                '\t' => result.Append(@"\t"),
                _ when IsUnsafe(character) => result.Append(CultureInfo.InvariantCulture, $@"\u{(int)character:X4}"),
                _ => result.Append(character)
            };
        }

        return isTooLong ? result.Append("... (dipotong)").ToString() : result.ToString();
    }

    private static bool IsUnsafe(char character) => char.GetUnicodeCategory(character)
        is UnicodeCategory.Control
        or UnicodeCategory.Format
        or UnicodeCategory.LineSeparator
        or UnicodeCategory.ParagraphSeparator;
}
