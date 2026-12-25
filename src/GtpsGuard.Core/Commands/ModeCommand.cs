using GtpsGuard.Configuration;

namespace GtpsGuard.Commands;

public sealed class ModeCommand(ConfigStore config) : IGuardCommand
{
    public string Name => "mode";

    public string Arguments => "";

    public string Description => "menampilkan mode yang sedang dipakai";

    public string Execute(IReadOnlyList<string> arguments) => arguments switch
    {
        ["protect"] => "Mode protect belum tersedia karena versi ini belum bisa memblokir.",
        _ => $"Mode sekarang: {StatusText.Mode(config.Current.Mode)}."
    };
}
