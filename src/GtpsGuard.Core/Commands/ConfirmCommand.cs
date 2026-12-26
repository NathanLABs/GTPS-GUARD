using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed class ConfirmCommand(ModeController modes) : IGuardCommand
{
    public string Name => "confirm";

    public string Arguments => "";

    public string Description => "menyetujui mode protect setelah dicoba";

    public string Execute(IReadOnlyList<string> arguments) => modes.Confirm() switch
    {
        ConfirmResult.Confirmed => "Dikonfirmasi. Mode protect tetap menyala, juga setelah restart.",
        ConfirmResult.AlreadyConfirmed => "Mode protect memang sudah dikonfirmasi.",
        _ => "Tidak ada yang perlu dikonfirmasi. Ketik mode protect untuk mulai memblokir."
    };
}
