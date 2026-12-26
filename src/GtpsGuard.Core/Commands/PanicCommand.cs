using System.Diagnostics;
using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed class PanicCommand(
    ModeController modes, BanList bans, Func<IReadOnlyList<string>> readStillBlocking, TimeSpan? patience = null)
    : IGuardCommand
{
    private readonly TimeSpan _patience = patience ?? TimeSpan.FromSeconds(10);

    public string Name => "panic";

    public string Arguments => "";

    public string Description => "mematikan semua pemblokiran sekarang juga";

    public string Execute(IReadOnlyList<string> arguments)
    {
        modes.Switch(GuardMode.Monitor);

        var started = Stopwatch.GetTimestamp();
        while (readStillBlocking().Count > 0 && Stopwatch.GetElapsedTime(started) < _patience)
            Thread.Sleep(20);

        var left = readStillBlocking();
        if (left.Count > 0)
        {
            return $"Belum semuanya lepas: {string.Join(", ", left)}. Masih dicoba terus, periksa dengan perintah status."
                + " Kalau tetap begitu, tutup GTPS-GUARD.";
        }

        var answer = modes.SaveProblem is null
            ? "Semua pemblokiran sudah dimatikan. Mode monitor dipakai sampai Anda mengetik mode protect."
            : $"Semua pemblokiran sudah dimatikan.{ModeCommand.SaveNote(modes)}";
        return bans.Active.Count is var count and > 0
            ? $"{answer} {count} ban masih tersimpan dan berlaku lagi begitu protect menyala, hapus dengan perintah unban."
            : answer;
    }
}
