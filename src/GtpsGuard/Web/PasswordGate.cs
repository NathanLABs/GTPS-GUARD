using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Web;

internal sealed class PasswordGate(TimeProvider time, ILogger<PasswordGate> logger)
{
    private const int MostRemembered = 1_000;

    private static readonly TimeSpan RememberFor = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private static readonly PasswordHash Nobody = CreateNobody();

    // satu hitungan makan CPU ratusan milidetik, jangan sampai dipakai buat bikin server lemot
    private readonly SemaphoreSlim _seats = new(Math.Max(1, Environment.ProcessorCount / 4));
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly ConcurrentDictionary<string, long> _known = new();

    // true = boleh lanjut
    public async Task<bool> TryEnterAsync(
        HttpContext context, ProtectedArea area, ClientAddress address, Visitor visitor, bool isSecure)
    {
        if (!isSecure)
        {
            await RequestGuard.RefuseAsync(context, StatusCodes.Status403Forbidden, "Halaman ini hanya bisa dibuka lewat HTTPS.");
            return false;
        }

        if (!TryRead(context.Request.Headers.Authorization.ToString(), out var name, out var password))
        {
            await AskAsync(context);
            return false;
        }

        var stored = area.Users.GetValueOrDefault(name) ?? "";
        var fingerprint = Convert.ToBase64String(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{name}\n{stored}\n{password}")));
        var now = time.GetTimestamp();
        if (_known.TryGetValue(fingerprint, out var knownAt) && time.GetElapsedTime(knownAt, now) < RememberFor)
            return Accept(context);

        if (!visitor.TryGuess(now))
        {
            await RequestGuard.RefuseAsync(
                context, StatusCodes.Status429TooManyRequests, "Terlalu banyak percobaan password. Coba lagi beberapa menit lagi.");
            return false;
        }

        if (!await _seats.WaitAsync(Patience, context.RequestAborted))
        {
            await RequestGuard.RefuseAsync(context, StatusCodes.Status503ServiceUnavailable, "Server sedang ramai. Coba lagi sebentar.");
            return false;
        }

        bool isRight;
        try
        {
            // nama yang gak ada tetap dihitung, biar gak ketahuan dari lamanya jawaban
            var hash = PasswordHash.TryParse(stored, out var own) ? own : Nobody;
            isRight = await Task.Run(() => hash.Matches(password)) && stored.Length > 0;
        }
        finally
        {
            _seats.Release();
        }

        if (!isRight)
        {
            logger.LogWarning("Password salah untuk {Path} dari {Address}", area.Path.Paths[0], address);
            await AskAsync(context);
            return false;
        }

        visitor.ForgiveGuesses();
        Remember(fingerprint, now);
        return Accept(context);
    }

    // .exe gtps gak perlu tahu password-nya
    private static bool Accept(HttpContext context) => context.Request.Headers.Remove("Authorization");

    private static Task AskAsync(HttpContext context)
    {
        context.Response.Headers.WWWAuthenticate = "Basic realm=\"Halaman terkunci\", charset=\"UTF-8\"";
        return RequestGuard.RefuseAsync(context, StatusCodes.Status401Unauthorized, "Masukkan nama dan password.");
    }

    private static bool TryRead(string header, out string name, out string password)
    {
        (name, password) = ("", "");
        const string scheme = "Basic ";
        var bytes = new byte[header.Length];
        if (!header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)
            || !Convert.TryFromBase64String(header[scheme.Length..].Trim(), bytes, out var length)
            || Encoding.UTF8.GetString(bytes, 0, length).Split(':', 2) is not [var first, var second])
            return false;

        (name, password) = (first, second);
        return true;
    }

    private static PasswordHash CreateNobody()
    {
        PasswordHash.TryParse(PasswordHash.Create(RandomNumberGenerator.GetHexString(32)), out var hash);
        return hash;
    }

    private void Remember(string fingerprint, long now)
    {
        foreach (var (key, at) in _known)
        {
            if (_known.Count >= MostRemembered || time.GetElapsedTime(at, now) >= RememberFor)
                _known.TryRemove(key, out _);
        }

        _known[fingerprint] = now;
    }
}
