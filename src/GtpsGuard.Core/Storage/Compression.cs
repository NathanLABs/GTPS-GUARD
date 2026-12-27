using System.IO.Compression;
using Snappier;
using ZstdSharp;
using ZstdSharp.Unsafe;

namespace GtpsGuard.Storage;

// angkanya ikut tersimpan di data, jadi jangan diurutkan ulang
public enum CompressionKind : byte
{
    None = 0,
    Lzw = 1,
    Brotli = 2,
    Zstd = 3,
    Zlib = 4,
    GZip = 5,
    Snappy = 6
}

public static class Compression
{
    // 8 MB, cukup buat data sekecil ini
    private const int LargestZstdWindow = 23;

    public static byte[] Compress(CompressionKind kind, ReadOnlySpan<byte> data) => kind switch
    {
        CompressionKind.None => data.ToArray(),
        CompressionKind.Lzw => Lzw.Compress(data),
        CompressionKind.Snappy => Snappy.CompressToArray(data),
        CompressionKind.Brotli => Pack(data, output => new BrotliStream(output, CompressionLevel.Optimal, leaveOpen: true)),
        CompressionKind.Zstd => Pack(data, output => new CompressionStream(output, leaveOpen: true)),
        CompressionKind.Zlib => Pack(data, output => new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true)),
        CompressionKind.GZip => Pack(data, output => new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true)),
        _ => throw new InvalidDataException($"Kompresi {(byte)kind} tidak dikenal")
    };

    // berhenti di tengah jalan begitu hasilnya melewati batas
    public static byte[] Decompress(CompressionKind kind, ReadOnlySpan<byte> data, int limit)
    {
        try
        {
            return kind switch
            {
                CompressionKind.None => data.Length <= limit ? data.ToArray() : throw TooLarge(),
                CompressionKind.Lzw => Lzw.Decompress(data, limit),
                CompressionKind.Snappy => UnpackSnappy(data, limit),
                CompressionKind.Brotli => Unpack(data, limit, input => new BrotliStream(input, CompressionMode.Decompress)),
                CompressionKind.Zstd => Unpack(data, limit, OpenZstd),
                CompressionKind.Zlib => Unpack(data, limit, input => new ZLibStream(input, CompressionMode.Decompress)),
                CompressionKind.GZip => Unpack(data, limit, input => new GZipStream(input, CompressionMode.Decompress)),
                _ => throw new InvalidDataException($"Kompresi {(byte)kind} tidak dikenal")
            };
        }
        catch (Exception error) when (error is ZstdException or InvalidOperationException or IOException)
        {
            throw new InvalidDataException("Data terkompresi rusak", error);
        }
    }

    private static InvalidDataException TooLarge() => new("Hasilnya lebih besar dari batas");

    private static byte[] Pack(ReadOnlySpan<byte> data, Func<Stream, Stream> open)
    {
        using var output = new MemoryStream();
        using (var compressor = open(output))
            compressor.Write(data);
        return output.ToArray();
    }

    private static byte[] Unpack(ReadOnlySpan<byte> data, int limit, Func<Stream, Stream> open)
    {
        using var decompressor = open(new MemoryStream(data.ToArray()));
        using var output = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (decompressor.Read(buffer) is var count and > 0)
        {
            if (output.Length + count > limit)
                throw TooLarge();
            output.Write(buffer, 0, count);
        }

        return output.ToArray();
    }

    private static DecompressionStream OpenZstd(Stream input)
    {
        var stream = new DecompressionStream(input);
        stream.SetParameter(ZSTD_dParameter.ZSTD_d_windowLogMax, LargestZstdWindow);
        return stream;
    }

    // panjang aslinya tertulis di depan, jadi bisa ditolak sebelum dibuka
    private static byte[] UnpackSnappy(ReadOnlySpan<byte> data, int limit) =>
        Snappy.GetUncompressedLength(data) is var length && length >= 0 && length <= limit
            ? Snappy.DecompressToArray(data)
            : throw TooLarge();
}
