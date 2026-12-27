using System.Buffers.Binary;
using System.Buffers.Text;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using GtpsGuard.Net;

namespace GtpsGuard.Web;

public enum PuzzleResult
{
    Solved,
    Malformed,
    Forged,
    Expired,
    Wrong
}

// gak ada yang disimpan di memori, semuanya dititipkan ke pengunjung dengan tanda tangan
public sealed class PuzzleBook(byte[] key, TimeProvider time)
{
    public static readonly TimeSpan TimeToSolve = TimeSpan.FromMinutes(5);

    private const int LongestText = 128;

    private long Now => time.GetUtcNow().ToUnixTimeSeconds();

    // batas waktu.kesulitan.acak.tanda tangan
    public string CreatePuzzle(ClientAddress visitor, string userAgent, int difficulty)
    {
        var details = string.Create(CultureInfo.InvariantCulture,
            $"{Now + (long)TimeToSolve.TotalSeconds}.{difficulty}.{RandomNumberGenerator.GetHexString(16, lowercase: true)}");
        return $"{details}.{Sign("soal", details, visitor, userAgent)}";
    }

    // soalnya ditambah .angka yang ketemu
    public PuzzleResult Check(string answer, ClientAddress visitor, string userAgent)
    {
        if (answer.Length > LongestText || answer.Split('.') is not [var until, var level, var random, var signature, var number]
            || !TryReadNumber(until, out var expiresAt) || !TryReadNumber(level, out var difficulty) || !TryReadNumber(number, out _))
            return PuzzleResult.Malformed;

        if (!IsSignedBy(signature, "soal", $"{until}.{level}.{random}", visitor, userAgent))
            return PuzzleResult.Forged;

        if (expiresAt <= Now)
            return PuzzleResult.Expired;

        return CountZeroBits(SHA256.HashData(Encoding.ASCII.GetBytes($"{signature}.{number}"))) >= difficulty
            ? PuzzleResult.Solved
            : PuzzleResult.Wrong;
    }

    public string CreatePass(ClientAddress visitor, string userAgent, TimeSpan length)
    {
        var until = (Now + (long)length.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        return $"{until}.{Sign("lolos", until, visitor, userAgent)}";
    }

    public bool IsPass(string text, ClientAddress visitor, string userAgent) =>
        text.Length <= LongestText
        && text.Split('.') is [var until, var signature]
        && TryReadNumber(until, out var expiresAt)
        && IsSignedBy(signature, "lolos", until, visitor, userAgent)
        && expiresAt > Now;

    private static bool TryReadNumber(string text, out long number) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);

    private static int CountZeroBits(ReadOnlySpan<byte> hash)
    {
        var count = 0;
        for (; !hash.IsEmpty; hash = hash[8..])
        {
            var zeros = BitOperations.LeadingZeroCount(BinaryPrimitives.ReadUInt64BigEndian(hash));
            count += zeros;
            if (zeros < 64)
                break;
        }

        return count;
    }

    private bool IsSignedBy(string signature, string purpose, string details, ClientAddress visitor, string userAgent) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(signature), Encoding.UTF8.GetBytes(Sign(purpose, details, visitor, userAgent)));

    private string Sign(string purpose, string details, ClientAddress visitor, string userAgent) =>
        Base64Url.EncodeToString(HMACSHA256.HashData(
            key, Encoding.UTF8.GetBytes($"{purpose}\n{details}\n{visitor.Network}\n{userAgent}")));
}
