using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using GtpsGuard.Net;

namespace GtpsGuard.Storage;

// susunannya: versi, jenis kompresi, nonce, tanda, isi. dikompres dulu baru dikunci
public sealed class SharedCodec
{
    public const int Pages = 64;

    private const byte Version = 1;
    private const int HeaderLength = 2;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int LargestPage = 4 * 1024 * 1024;
    private const int KeyLength = 32;
    private const int KeyIterations = 600_000;

    private readonly byte[] _contentKey;
    private readonly byte[] _nameKey;
    private readonly string _prefix;
    private readonly CompressionKind _compression;

    public SharedCodec(byte[] key, string prefix, CompressionKind compression)
    {
        _contentKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, KeyLength, info: "isi"u8.ToArray());
        _nameKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, KeyLength, info: "nama"u8.ToArray());
        _prefix = prefix;
        _compression = compression;
    }

    // kunci acak dari pemasangan, atau kalimat yang diketik sama di beberapa server
    public static byte[] KeyFrom(string text)
    {
        var key = new byte[KeyLength];
        return Convert.TryFromBase64String(text, key, out var length) && length == KeyLength
            ? key
            : Rfc2898DeriveBytes.Pbkdf2(text, "GTPS-GUARD penyimpanan"u8, KeyIterations, HashAlgorithmName.SHA256, KeyLength);
    }

    public string NameOf(int page) =>
        $"{_prefix}:{Convert.ToHexStringLower(HMACSHA256.HashData(_nameKey, Encoding.ASCII.GetBytes($"halaman {page}")).AsSpan(0, 16))}";

    // yang punya server penyimpanan cuma lihat nama acak, bukan alamat IP
    public int PageOf(ClientAddress address)
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, address.Network.Value);
        Span<byte> hash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(_nameKey, bytes, hash);
        return hash[0] % Pages;
    }

    public byte[] Encode(ReadOnlySpan<byte> page, string name)
    {
        var packed = Compression.Compress(_compression, page);
        var stored = new byte[HeaderLength + NonceLength + TagLength + packed.Length];
        stored[0] = Version;
        stored[1] = (byte)_compression;
        var nonce = stored.AsSpan(HeaderLength, NonceLength);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_contentKey, TagLength);
        aes.Encrypt(
            nonce, packed, stored.AsSpan(HeaderLength + NonceLength + TagLength), stored.AsSpan(HeaderLength + NonceLength, TagLength),
            Label(stored, name));
        return stored;
    }

    public byte[] Decode(ReadOnlySpan<byte> stored, string name)
    {
        const int start = HeaderLength + NonceLength + TagLength;
        if (stored.Length < start || stored[0] != Version)
            throw new InvalidDataException("Bukan data GTPS-GUARD");

        var packed = new byte[stored.Length - start];
        using var aes = new AesGcm(_contentKey, TagLength);
        aes.Decrypt(
            stored.Slice(HeaderLength, NonceLength), stored[start..], stored.Slice(HeaderLength + NonceLength, TagLength), packed,
            Label(stored, name));
        return Compression.Decompress((CompressionKind)stored[1], packed, LargestPage);
    }

    // namanya ikut dikunci, jadi isinya gak bisa ditukar ke halaman lain
    private static byte[] Label(ReadOnlySpan<byte> stored, string name) => [.. stored[..HeaderLength], .. Encoding.UTF8.GetBytes(name)];
}
