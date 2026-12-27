using GtpsGuard.Web;

namespace GtpsGuard.Tests.Web;

public class WebRulesTests
{
    private static readonly RangeRules Ranges = new(RangeAction.Limit, new Dictionary<string, RangeAction>
    {
        ["/cache/"] = RangeAction.Allow,
        ["/cache/rahasia/"] = RangeAction.Block
    });

    [Theory]
    [InlineData("/", "bytes=0-99", true)]
    [InlineData("/", "bytes=100-", true)]
    [InlineData("/", "bytes=-500", true)]
    [InlineData("/", "bytes=0-1,2-3", false)]
    [InlineData("/", "bytes=0-,0-,0-", false)]
    [InlineData("/", "bytes=-", false)]
    [InlineData("/", "bytes=5-2", false)]
    [InlineData("/", "ngawur", false)]
    [InlineData("/", "bytes=99999999999999999999-", false)]
    [InlineData("/cache/a.png", "bytes=0-1,2-3", true)]
    [InlineData("/CACHE/a.png", "bytes=0-1,2-3", true)]
    [InlineData("/cache/rahasia/a", "bytes=0-99", false)]
    public void Range_header_is_judged_by_the_rule_of_the_longest_matching_path(string path, string header, bool isAccepted)
    {
        Assert.Equal(isAccepted, Ranges.IsAccepted(path, header));
    }

    [Theory]
    [InlineData("sqlmap/1.7", true)]
    [InlineData("Mozilla/5.0 SQLMAP", true)]
    [InlineData("Mozilla/5.0", false)]
    [InlineData("", false)]
    public void Browser_name_matches_anywhere_in_the_text(string userAgent, bool isMatch)
    {
        Assert.Equal(isMatch, new UserAgentList(["sqlmap", "nikto"]).Contains(userAgent));
    }

    [Fact]
    public void Missing_browser_name_can_be_listed_too()
    {
        Assert.True(new UserAgentList(["(kosong)"]).Contains(""));
        Assert.False(new UserAgentList(["(kosong)"]).Contains("Mozilla"));
        Assert.False(new UserAgentList([]).Contains(""));
    }

    [Theory]
    [InlineData("/admin/")]
    [InlineData("/admin")]
    [InlineData("//admin/")]
    [InlineData("/ADMIN/panel")]
    [InlineData("/x/../admin/")]
    [InlineData("/./admin/")]
    [InlineData("/admin%2Fpanel")]
    [InlineData("/%2e%2e/admin/")]
    [InlineData("/%252e/admin/")]
    [InlineData("\\admin\\")]
    [InlineData("/admin;x=1/")]
    [InlineData("/%61dmin/")]
    [InlineData("/x/%2e%2e%2fadmin/")]
    public void Protected_area_cannot_be_reached_by_writing_its_path_differently(string path)
    {
        Assert.True(new PathList(["/admin/"]).Covers(path));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/administrasi")]
    [InlineData("/x/admin/")]
    public void Other_paths_stay_open(string path)
    {
        Assert.False(new PathList(["/admin/"]).Covers(path));
    }
}
