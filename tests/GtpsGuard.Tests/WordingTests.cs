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
}
