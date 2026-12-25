using System.Globalization;
using GtpsGuard.Logging;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Tests.Logging;

public class LogLineTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 25, 10, 35, 12, 123, TimeSpan.FromHours(7));

    [Fact]
    public void File_line_carries_full_time_level_source_and_message()
    {
        var line = LogLine.ForFile(new LogEntry(Time, LogLevel.Information, "Monitor", "Mode monitor aktif"));

        Assert.Equal("2026-12-25 10:35:12.123 +07:00 [INFO] Monitor: Mode monitor aktif", line);
    }

    [Fact]
    public void Console_line_is_shorter()
    {
        var line = LogLine.ForConsole(new LogEntry(Time, LogLevel.Warning, "Monitor", "UDP naik"));

        Assert.Equal("10:35:12 [WARN] UDP naik", line);
    }

    [Fact]
    public void Time_format_does_not_follow_the_windows_language()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("id-ID"); // memakai titik di jam
        try
        {
            var entry = new LogEntry(Time, LogLevel.Information, "Monitor", "x");
            Assert.StartsWith("2026-12-25 10:35:12.123 +07:00 ", LogLine.ForFile(entry));
            Assert.StartsWith("10:35:12 ", LogLine.ForConsole(entry));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Line_break_in_a_message_cannot_forge_a_second_entry()
    {
        const string attack = "login gagal\r\n2026-12-25 10:35:13.000 +07:00 [INFO] Login: admin masuk";
        var entry = new LogEntry(Time, LogLevel.Information, "Web", attack);

        Assert.EndsWith(@"login gagal\r\n2026-12-25 10:35:13.000 +07:00 [INFO] Login: admin masuk", LogLine.ForFile(entry));
        Assert.DoesNotContain('\n', LogLine.ForFile(entry));
        Assert.DoesNotContain('\n', LogLine.ForConsole(entry));
    }

    [Theory]
    [InlineData('\u001B', @"\u001B")] // awal perintah warna/kursor terminal
    [InlineData('\u009B', @"\u009B")] // sama, versi 8-bit
    [InlineData('\0', @"\u0000")]
    [InlineData('\t', @"\t")]
    [InlineData('\u007F', @"\u007F")]
    [InlineData('\u0085', @"\u0085")] // baris baru gaya lain
    [InlineData('\u2028', @"\u2028")]
    [InlineData('\u202E', @"\u202E")] // membalik arah tulisan
    public void Characters_that_could_disturb_a_viewer_are_made_visible(char character, string expected)
    {
        var line = LogLine.ForConsole(new LogEntry(Time, LogLevel.Information, "Web", $"a{character}b"));

        Assert.EndsWith($"a{expected}b", line);
    }

    [Fact]
    public void Ordinary_text_in_any_language_is_kept()
    {
        const string text = "Pemain é 漢字 😀 100% \"C:\\logs\"";

        Assert.EndsWith(text, LogLine.ForFile(new LogEntry(Time, LogLevel.Information, "Web", text)));
    }

    [Fact]
    public void Oversized_message_is_cut()
    {
        var line = LogLine.ForFile(new LogEntry(Time, LogLevel.Information, "Web", new string('a', 1_000_000)));

        Assert.InRange(line.Length, 1_000, 5_000);
        Assert.EndsWith("(dipotong)", line);
    }

    [Fact]
    public void Exception_follows_on_marked_lines_that_cannot_pass_as_entries()
    {
        var error = new InvalidOperationException("rusak\n2026-12-25 10:35:13.000 +07:00 [INFO] Login: admin masuk");

        var lines = LogLine.ForFile(new LogEntry(Time, LogLevel.Error, "Monitor", "Gagal", error))
            .Split(Environment.NewLine);

        Assert.EndsWith("[ERROR] Monitor: Gagal", lines[0]);
        Assert.True(lines.Length >= 3);
        Assert.All(lines.Skip(1), line => Assert.StartsWith("    | ", line));
        Assert.Contains(lines, line => line.Contains("InvalidOperationException"));
    }

    [Fact]
    public void Console_shows_only_the_short_reason_of_an_exception()
    {
        var error = new InvalidOperationException("disk penuh");

        var line = LogLine.ForConsole(new LogEntry(Time, LogLevel.Error, "Log", "Gagal menulis", error));

        Assert.Equal("10:35:12 [ERROR] Gagal menulis (disk penuh)", line);
    }
}
