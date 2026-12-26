using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed class ConfirmCommand(ModeController modes, Func<string> readFilterTrouble) : IGuardCommand
{
    public string Name => "confirm";

    public string Arguments => "";

    public string Description => "menyetujui mode protect setelah dicoba";

    public string Execute(IReadOnlyList<string> arguments)
    {
        // yang belum jalan berarti juga belum dicoba
        if (modes.ConfirmTimeLeft is not null && readFilterTrouble() is { Length: > 0 } trouble)
            return $"Belum bisa dikonfirmasi, karena {trouble}.";

        return modes.Confirm() switch
        {
            ConfirmResult.Confirmed when modes.SaveProblem is not null =>
                $"Dikonfirmasi, mode protect tetap menyala.{ModeCommand.SaveNote(modes)}",
            ConfirmResult.Confirmed =>
                "Dikonfirmasi. Mode protect tetap menyala, dan dipakai lagi saat GTPS-GUARD dijalankan ulang.",
            ConfirmResult.AlreadyConfirmed => "Mode protect memang sudah dikonfirmasi.",
            _ => "Tidak ada yang perlu dikonfirmasi. Ketik mode protect untuk mulai memblokir."
        };
    }
}
