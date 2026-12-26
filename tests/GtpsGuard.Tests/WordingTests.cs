using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests;

public class WordingTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(999.6, "1.000")]
    [InlineData(1_234_567, "1.234.567")]
    public void Whole_numbers_use_dots_between_thousands(double value, string expected)
    {
        Assert.Equal(expected, Wording.Whole(value));
    }

    [Theory]
    [InlineData(0, "0,0")]
    [InlineData(1_234.56, "1.234,6")]
    public void Decimals_use_a_comma(double value, string expected)
    {
        Assert.Equal(expected, Wording.OneDecimal(value));
    }

    [Theory]
    [InlineData(0, "0 detik")]
    [InlineData(59.9, "59 detik")]
    [InlineData(60, "1 menit")]
    [InlineData(200, "3 menit 20 detik")]
    [InlineData(3_600, "1 jam")]
    [InlineData(7_985, "2 jam 13 menit")]
    [InlineData(86_400, "1 hari")]
    [InlineData(446_400, "5 hari 4 jam")]
    public void Durations_show_the_two_largest_units(double seconds, string expected)
    {
        Assert.Equal(expected, Wording.Duration(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void Missing_folder_has_an_indonesian_reason()
    {
        Assert.Equal("drive atau foldernya tidak ada", ReasonFor(f => File.ReadAllText(f.PathOf(@"tidak\ada.txt"))));
    }

    [Fact]
    public void Refused_access_has_an_indonesian_reason()
    {
        Assert.Equal("aksesnya ditolak Windows", ReasonFor(f => File.ReadAllText(f.FullPath)));
    }

    [Fact]
    public void File_in_use_has_an_indonesian_reason()
    {
        Assert.Equal("sedang dibuka program lain", ReasonFor(f =>
        {
            using var locked = new FileStream(f.PathOf("a"), FileMode.Create, FileAccess.Write, FileShare.None);
            File.ReadAllText(f.PathOf("a"));
        }));
    }

    [Fact]
    public void Name_taken_by_a_file_has_an_indonesian_reason()
    {
        Assert.Equal("sudah ada file dengan nama itu", ReasonFor(f =>
        {
            File.WriteAllText(f.PathOf("logs"), "");
            Directory.CreateDirectory(f.PathOf("logs"));
        }));
    }

    [Fact]
    public void Full_disk_has_an_indonesian_reason()
    {
        const int diskFull = unchecked((int)0x80070070);

        Assert.Equal("disk penuh", Wording.Reason(new IOException("There is not enough space on the disk.", diskFull)));
    }

    [Fact]
    public void Unknown_problem_keeps_its_own_text()
    {
        Assert.Equal("aneh", Wording.Reason(new IOException("aneh")));
    }

    private static string ReasonFor(Action<TempFolder> action)
    {
        using var folder = new TempFolder();
        return Wording.Reason(Assert.ThrowsAny<Exception>(() => action(folder)));
    }

    [Theory]
    [InlineData(299.98, "5 menit")]
    [InlineData(300, "5 menit")]
    [InlineData(0.2, "1 detik")]
    [InlineData(61, "1 menit 1 detik")]
    public void Time_left_is_rounded_up(double seconds, string expected)
    {
        Assert.Equal(expected, Wording.TimeLeft(TimeSpan.FromSeconds(seconds)));
    }
}
