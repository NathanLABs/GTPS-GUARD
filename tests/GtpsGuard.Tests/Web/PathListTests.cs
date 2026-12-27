using GtpsGuard.Web;

namespace GtpsGuard.Tests.Web;

public class PathListTests
{
    private static readonly PathList Paths = new(["/growtopia/server_data.php", "/player/"]);

    [Theory]
    [InlineData("/growtopia/server_data.php")]
    [InlineData("/Growtopia/SERVER_DATA.php")]
    [InlineData("/player/")]
    [InlineData("/player")]
    [InlineData("/player/growid/login/validate")]
    public void Listed_path_and_everything_below_a_folder_matches(string path)
    {
        Assert.True(Paths.Contains(path));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("")]
    [InlineData("/play")]
    [InlineData("/players")]
    [InlineData("/growtopia/server_data.php/")]
    [InlineData("/growtopia/server_data.php.bak")]
    [InlineData("/x/player/")]
    public void Other_paths_do_not(string path)
    {
        Assert.False(Paths.Contains(path));
    }

    [Fact]
    public void Slash_alone_means_everything()
    {
        Assert.True(new PathList(["/"]).Contains("/apa/saja"));
        Assert.True(new PathList(["/"]).Contains("/"));
        Assert.False(new PathList([]).Contains("/"));
    }
}
