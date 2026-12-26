using GtpsGuard.Filtering;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Filtering;

public class PacketSieveTests
{
    private readonly PacketSieve _sieve = new();

    [Fact]
    public void Dropped_packets_disappear_and_the_rest_keeps_its_own_tag()
    {
        var packets = Enumerable.Range(0, 9).Select(i => Packets.Udp($"203.0.113.{i}", 5000, new byte[10 + i * 7])).ToList();
        var batch = Join(packets);
        var tags = Enumerable.Range(0, 9).Select(i => $"alamat {i}").ToArray();

        var kept = _sieve.Sift(batch, tags, packets.Count, (packet, _) => LastByte(packet) % 3 == 0, out var length);

        Assert.Equal(3, kept);
        Assert.Equal(["alamat 0", "alamat 3", "alamat 6"], tags.Take(kept));
        Assert.Equal(Join([packets[0], packets[3], packets[6]]), batch.AsSpan(0, length).ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void All_or_nothing_works_too(bool keep)
    {
        var packets = Enumerable.Range(0, 255).Select(i => Packets.Udp($"203.0.113.{i}", 5000, new byte[i])).ToList();
        var batch = Join(packets);
        var expected = keep ? batch.ToArray() : [];

        var kept = _sieve.Sift(batch, new int[255], 255, (_, _) => keep, out var length);

        Assert.Equal(keep ? 255 : 0, kept);
        Assert.Equal(expected, batch.AsSpan(0, length).ToArray());
    }

    [Fact]
    public void Batch_that_does_not_add_up_is_left_untouched()
    {
        var packet = Packets.Udp("203.0.113.7", 5000, new byte[10]);
        byte[] batch = [.. packet, 1, 2, 3, .. packet];
        var original = batch.ToArray();

        var kept = _sieve.Sift(batch, new int[2], 2, (_, _) => false, out var length);

        Assert.Equal(2, kept);
        Assert.Equal(original.Length, length);
        Assert.Equal(original, batch);
        Assert.Equal(1, _sieve.Unreadable);
    }

    [Fact]
    public void Bytes_nobody_asked_about_are_never_silently_lost()
    {
        var packet = Packets.Udp("203.0.113.7", 5000, new byte[10]);
        byte[] batch = [.. packet, .. packet, .. packet];

        var kept = _sieve.Sift(batch, new int[2], 2, (_, _) => false, out var length);

        Assert.Equal(2, kept);
        Assert.Equal(batch.Length, length);
    }

    [Fact]
    public void Random_mixes_survive()
    {
        var random = new Random(26);
        for (var round = 0; round < 300; round++)
        {
            var packets = Enumerable.Range(0, random.Next(1, 60))
                .Select(i => Packets.Udp($"203.0.113.{i}", 5000, new byte[random.Next(0, 1400)])).ToList();
            var keep = packets.Select(_ => random.Next(2) == 0).ToList();
            var batch = Join(packets);

            var kept = _sieve.Sift(batch, new int[60], packets.Count, (_, index) => keep[index], out var length);

            Assert.Equal(keep.Count(k => k), kept);
            Assert.Equal(Join([.. packets.Where((_, i) => keep[i])]), batch.AsSpan(0, length).ToArray());
        }
    }

    private static byte LastByte(ReadOnlySpan<byte> packet) => packet[15];

    private static byte[] Join(IReadOnlyList<byte[]> packets) => [.. packets.SelectMany(p => p)];
}
