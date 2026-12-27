using System.Globalization;
using System.Security.Cryptography;

namespace GtpsGuard.Web;

// bentuk teksnya: pbkdf2-sha256$putaran$salt$hash
public sealed class PasswordHash
{
    private const string Name = "pbkdf2-sha256";
    private const int FewestIterations = 100_000;
    private const int MostIterations = 5_000_000;
    private const int UsualIterations = 600_000;
    private const int SaltLength = 16;
    private const int HashLength = 32;

    private readonly int _iterations;
    private readonly byte[] _salt;
    private readonly byte[] _hash;

    private PasswordHash(int iterations, byte[] salt, byte[] hash)
    {
        _iterations = iterations;
        _salt = salt;
        _hash = hash;
    }

    public static string Create(string password, int iterations = UsualIterations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, FewestIterations);
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        return string.Join('$', Name, iterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt), Convert.ToBase64String(Compute(password, salt, iterations)));
    }

    public static bool TryParse(string text, out PasswordHash hash)
    {
        hash = null!;
        var salt = new byte[SaltLength];
        var value = new byte[HashLength];
        if (text.Split('$') is not [Name, var iterationText, var saltText, var hashText]
            || !int.TryParse(iterationText, NumberStyles.None, CultureInfo.InvariantCulture, out var iterations)
            || iterations is < FewestIterations or > MostIterations
            || !Convert.TryFromBase64String(saltText, salt, out var saltLength) || saltLength != SaltLength
            || !Convert.TryFromBase64String(hashText, value, out var hashLength) || hashLength != HashLength)
            return false;

        hash = new PasswordHash(iterations, salt, value);
        return true;
    }

    public bool Matches(string password) =>
        CryptographicOperations.FixedTimeEquals(Compute(password, _salt, _iterations), _hash);

    private static byte[] Compute(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashLength);
}
