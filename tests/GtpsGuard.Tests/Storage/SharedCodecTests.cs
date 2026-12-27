using System.Security.Cryptography;
using System.Text;
using GtpsGuard.Storage;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Storage;

public class SharedCodecTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly byte[] Text = Encoding.UTF8.GetBytes("""{"ban":"203.0.113.7","alasan":"kebanyakan request web"}""");

    [Theory]
    [InlineData(CompressionKind.None)]
    [InlineData(CompressionKind.Lzw)]
    [InlineData(CompressionKind.Zstd)]
    [InlineData(CompressionKind.Snappy)]
    public void Data_can_be_read_back_with_the_same_key_even_after_the_compression_setting_changed(CompressionKind kind)
    {
        var stored = new SharedCodec(Key, "gtpsguard", kind).Encode(Text, "a");

        Assert.Equal(Text, new SharedCodec(Key, "gtpsguard", CompressionKind.Brotli).Decode(stored, "a"));
    }

    [Fact]
    public void Nothing_readable_leaves_this_computer()
    {
        var codec = new SharedCodec(Key, "gtpsguard", CompressionKind.None);
        var stored = codec.Encode(Text, "a");

        Assert.Equal(-1, stored.AsSpan().IndexOf("203.0.113.7"u8));
        Assert.Equal(-1, stored.AsSpan().IndexOf("alasan"u8));
        Assert.All(Enumerable.Range(0, SharedCodec.Pages), page => Assert.Matches("^gtpsguard:[0-9a-f]{32}$", codec.NameOf(page)));
    }

    [Fact]
    public void Same_data_never_looks_the_same_twice()
    {
        var codec = new SharedCodec(Key, "gtpsguard", CompressionKind.None);

        var nonces = Enumerable.Range(0, 5_000).Select(_ => Convert.ToHexString(codec.Encode(Text, "a").AsSpan(2, 12))).ToHashSet();

        Assert.Equal(5_000, nonces.Count);
    }

    [Fact]
    public void Changed_moved_or_foreign_data_is_refused()
    {
        var codec = new SharedCodec(Key, "gtpsguard", CompressionKind.None);
        var stored = codec.Encode(Text, "a");

        for (var i = 0; i < stored.Length; i++)
        {
            var changed = stored.ToArray();
            changed[i] ^= 1;
            Assert.ThrowsAny<Exception>(() => codec.Decode(changed, "a"));
        }

        Assert.Throws<AuthenticationTagMismatchException>(() => codec.Decode(stored, "b"));
        Assert.Throws<AuthenticationTagMismatchException>(
            () => new SharedCodec(RandomNumberGenerator.GetBytes(32), "gtpsguard", CompressionKind.None).Decode(stored, "a"));
        Assert.Throws<InvalidDataException>(() => codec.Decode(stored[..20], "a"));
        Assert.Throws<InvalidDataException>(() => codec.Decode([], "a"));
    }

    [Fact]
    public void Names_and_pages_depend_on_the_key_and_spread_out()
    {
        var codec = new SharedCodec(Key, "gtpsguard", CompressionKind.None);
        var other = new SharedCodec(RandomNumberGenerator.GetBytes(32), "gtpsguard", CompressionKind.None);

        Assert.Equal(SharedCodec.Pages, Enumerable.Range(0, SharedCodec.Pages).Select(codec.NameOf).Distinct().Count());
        Assert.NotEqual(codec.NameOf(0), other.NameOf(0));
        var pages = Enumerable.Range(0, 6_400).GroupBy(i => codec.PageOf(Addresses.One($"203.0.{i / 256}.{i % 256}"))).ToList();
        Assert.Equal(SharedCodec.Pages, pages.Count);
        Assert.All(pages, page => Assert.InRange(page.Count(), 40, 180));
        Assert.Equal(codec.PageOf(Addresses.One("2001:db8::1")), codec.PageOf(Addresses.One("2001:db8::2")));
    }

    [Fact]
    public void Key_can_be_typed_as_a_sentence_so_two_servers_can_share()
    {
        var key = SharedCodec.KeyFrom("kucing terbang di atas awan");

        Assert.Equal(32, key.Length);
        Assert.Equal(key, SharedCodec.KeyFrom("kucing terbang di atas awan"));
        Assert.NotEqual(key, SharedCodec.KeyFrom("kucing terbang di atas awan."));
        Assert.Equal(Key, SharedCodec.KeyFrom(Convert.ToBase64String(Key)));
    }
}
