using GtpsGuard.Reports;

namespace GtpsGuard.Tests.Reports;

public class TextMaskerTests
{
    private readonly TextMasker _masker = new([("login.contoh.id", "[domain]"), ("PC-BUDI", "[nama-komputer]"), ("", "x"), ("ab", "x")]);

    [Theory]
    [InlineData("diban 203.0.113.7 selama 10 menit", "diban ip-1 selama 10 menit")]
    [InlineData("\"203.0.113.0/24\", \"203.0.113.0\"", "\"ip-1/24\", \"ip-1\"")]
    [InlineData("dari 203.0.113.7:51234.", "dari ip-1:51234.")]
    [InlineData("[2001:db8::7]:443 dan 2001:db8::/32", "[ip-1]:443 dan ip-2/32")]
    [InlineData("::ffff:203.0.113.7 = 203.0.113.7", "ip-1 = ip-1")]
    [InlineData("2001:DB8:0:0:0:0:0:7", "ip-1")]
    public void Addresses_get_a_nickname(string text, string expected)
    {
        Assert.Equal(expected, _masker.Clean(text));
    }

    [Theory]
    [InlineData("2026-12-27 08:45:51 [INFO] 1.0.0-beta.1 di Windows 10.0.26300 dengan .NET 10.0.16")]
    [InlineData("diteruskan ke https://127.0.0.1:8444, juga 0.0.0.0 dan ::1")]
    [InlineData("UDP 35.250 paket, 1.234.567 lewat")]
    [InlineData("""{ "packetsPerSecond": 20000, "loginPaths": ["/growtopia/server_data.php"] }""")]
    public void Ordinary_text_stays_readable(string text)
    {
        Assert.Equal(text, _masker.Clean(text));
    }

    [Fact]
    public void Same_address_keeps_its_nickname_in_every_file()
    {
        Assert.Equal("ip-1 ip-2", _masker.Clean("203.0.113.7 203.0.113.8"));
        Assert.Equal("ip-2 ip-1", _masker.Clean("203.0.113.8 203.0.113.7"));
    }

    [Theory]
    [InlineData("https://discord.com/api/webhooks/123456/AbCdEf-ghijk_lmnop", "AbCdEf")]
    [InlineData("\"users\": { \"budi\": \"pbkdf2-sha256$600000$c2FsdA==$aGFzaA==\" }", "aGFzaA")]
    [InlineData("\"password\": \"kucing terbang\"", "kucing")]
    [InlineData("\"StoragePassword\" : \"kucing\"", "kucing")]
    [InlineData("cookie gtpsguard_lolos=1798337216.q83vEjRWeJASNFZ4kBI0VniQEjRWeJASNFZ4kBI0Vng", "q83vEjRW")]
    [InlineData("di C:\\Users\\Budi Santoso\\Desktop\\gtps", "Budi Santoso")]
    [InlineData("di C:/Users/budi/gtps", "budi")]
    [InlineData("sertifikat untuk LOGIN.contoh.id di pc-budi", "contoh")]
    public void Secrets_and_names_are_gone(string text, string secret)
    {
        Assert.DoesNotContain(secret, _masker.Clean(text));
    }

    [Theory]
    [InlineData("LULUS      Administrator: GTPS-GUARD jalan sebagai Administrator")]
    [InlineData("System.IO.IOException: at System.IO.File.Open")]
    [InlineData("Tool untuk Growtopia Private Server")]
    public void Common_account_names_and_parts_of_words_are_left_alone(string text)
    {
        var masker = new TextMasker([("Administrator", "[pengguna]"), ("SYSTEM", "[pengguna]"), ("Pri", "[nama-server]")]);

        Assert.Equal(text, masker.Clean(text));
        Assert.Equal("di [nama-server], bukan yang lain", masker.Clean("di PRI, bukan yang lain"));
    }

    [Fact]
    public void Path_after_the_user_folder_is_kept()
    {
        Assert.Equal(@"C:\Users\***\Desktop\gtps\config.json", _masker.Clean(@"C:\Users\budi\Desktop\gtps\config.json"));
    }
}
