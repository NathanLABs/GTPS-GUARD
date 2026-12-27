using GtpsGuard.Web;

namespace GtpsGuard.Tests.Web;

public class PasswordHashTests
{
    [Fact]
    public void Password_matches_its_own_hash_only()
    {
        var text = PasswordHash.Create("rahasia Ünikode", iterations: 100_000);
        Assert.True(PasswordHash.TryParse(text, out var hash));

        Assert.True(hash.Matches("rahasia Ünikode"));
        Assert.False(hash.Matches("rahasia"));
        Assert.False(hash.Matches(""));
        Assert.DoesNotContain("rahasia", text);
    }

    [Fact]
    public void Same_password_never_gives_the_same_text()
    {
        Assert.NotEqual(PasswordHash.Create("a", 100_000), PasswordHash.Create("a", 100_000));
    }

    [Fact]
    public void Usual_strength_is_well_above_the_minimum()
    {
        Assert.StartsWith("pbkdf2-sha256$600000$", PasswordHash.Create("a"));
        Assert.Throws<ArgumentOutOfRangeException>(() => PasswordHash.Create("a", 99_999));
    }

    [Theory]
    [InlineData("")]
    [InlineData("rahasia")]
    [InlineData("pbkdf2-sha256$1000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("pbkdf2-sha256$99999999$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("pbkdf2-sha256$600000$AAAA$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("pbkdf2-sha256$600000$AAAAAAAAAAAAAAAAAAAAAA==$AAAA")]
    [InlineData("md5$600000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Weak_or_damaged_hash_is_refused(string text)
    {
        Assert.False(PasswordHash.TryParse(text, out _));
    }
}
