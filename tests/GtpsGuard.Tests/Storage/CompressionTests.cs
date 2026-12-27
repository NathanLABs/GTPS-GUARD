using System.IO.Compression;
using System.Text;
using GtpsGuard.Storage;
using ZstdSharp;

namespace GtpsGuard.Tests.Storage;

public class CompressionTests
{
    private const int Limit = 4 * 1024 * 1024;

    public static TheoryData<CompressionKind> Kinds => [.. Enum.GetValues<CompressionKind>()];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Everything_comes_back_unchanged(CompressionKind kind)
    {
        var random = new Random(2026);
        var noise = new byte[200_000];
        random.NextBytes(noise);
        byte[][] samples =
        [
            [], [0], [255, 255], "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"u8.ToArray(), noise,
            Encoding.UTF8.GetBytes(string.Join(',', Enumerable.Range(0, 30_000).Select(i => $"203.0.{i / 256 % 256}.{i % 256}"))),
            [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * i >> 7))]
        ];

        Assert.All(samples, sample => Assert.Equal(sample, Compression.Decompress(kind, Compression.Compress(kind, sample), Limit)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Repetitive_data_gets_smaller_except_without_compression(CompressionKind kind)
    {
        var text = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("{\"alasan\":\"kebanyakan request web\"}", 2_000)));

        var ratio = (double)Compression.Compress(kind, text).Length / text.Length;

        Assert.InRange(ratio, 0, kind == CompressionKind.None ? 1 : 0.2);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Data_that_grows_past_the_limit_is_stopped(CompressionKind kind)
    {
        var bomb = Compression.Compress(kind, new byte[3_000_000]);

        Assert.Equal(3_000_000, Compression.Decompress(kind, bomb, 3_000_000).Length);
        Assert.Throws<InvalidDataException>(() => Compression.Decompress(kind, bomb, 2_999_999));
    }

    [Fact]
    public void Real_bomb_costs_almost_no_memory()
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            for (var i = 0; i < 1_000; i++)
                gzip.Write(new byte[1_000_000]);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => Compression.Decompress(CompressionKind.GZip, packed.ToArray(), 100_000));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 4_000_000);
    }

    [Fact]
    public void Zstandard_that_asks_for_a_huge_window_is_refused()
    {
        using var compressor = new Compressor();
        compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_windowLog, 27);
        compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_contentSizeFlag, 0);
        using var packed = new MemoryStream();
        using (var stream = new CompressionStream(packed, compressor, leaveOpen: true))
            stream.Write(new byte[1_000]);

        Assert.Throws<InvalidDataException>(() => Compression.Decompress(CompressionKind.Zstd, packed.ToArray(), Limit));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Damaged_data_never_crashes_or_hangs(CompressionKind kind)
    {
        if (kind == CompressionKind.None)
            return;

        var random = new Random(7);
        var good = Compression.Compress(kind, Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 500).Select(i => $"baris {i}\n"))));
        for (var i = 0; i < 400; i++)
        {
            var bad = good.ToArray();
            for (var j = 0; j < 1 + i % 4; j++)
                bad[random.Next(bad.Length)] = (byte)random.Next(256);
            if (i % 3 == 0)
                bad = bad[..random.Next(bad.Length)];

            try
            {
                Assert.InRange(Compression.Decompress(kind, bad, 100_000).Length, 0, 100_000);
            }
            catch (InvalidDataException)
            {
                // memang harus ditolak
            }
        }
    }
}
