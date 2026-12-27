using System.Globalization;
using GtpsGuard.Configuration;
using GtpsGuard.Net;

namespace GtpsGuard.Web;

// satu baris satu kejadian, bentuknya jangan diubah: dibaca Fail2Ban punya orang
internal sealed class PuzzleLog(Action<string> write, Func<GuardConfig> readConfig, TimeProvider time)
{
    private const int MostPerSecond = 200;
    private const int LongestPath = 200;

    private readonly Lock _lock = new();
    private long _second;
    private int _written;

    public void Solved(ClientAddress address, string path)
    {
        if (readConfig().Web.UnderAttack.LogSolved)
            Write($"berhasil ip={address} path={Clean(path)}");
    }

    public void Failed(ClientAddress address, string reason, string path)
    {
        if (readConfig().Web.UnderAttack.LogFailed)
            Write($"gagal ip={address} alasan={reason} path={Clean(path)}");
    }

    // %0A di alamat bisa bikin baris palsu
    private static string Clean(string path) => string.Create(Math.Min(path.Length, LongestPath), path, static (clean, text) =>
    {
        for (var i = 0; i < clean.Length; i++)
            clean[i] = text[i] is > ' ' and < '\x7F' ? text[i] : '?';
    });

    private void Write(string text)
    {
        var now = time.GetLocalNow();
        lock (_lock)
        {
            // pas dibanjiri, sisanya cukup diwakili dua ratus baris ini
            if (_second != now.ToUnixTimeSeconds())
                (_second, _written) = (now.ToUnixTimeSeconds(), 0);
            if (++_written > MostPerSecond)
                return;
        }

        write(string.Create(CultureInfo.InvariantCulture, $"{now:yyyy-MM-dd HH:mm:ss} puzzle {text}"));
    }
}
