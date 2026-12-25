using GtpsGuard.Configuration;

namespace GtpsGuard.Commands;

public sealed class ModeCommand(ConfigStore config) : IGuardCommand
{
    public string Name => "mode";

    public string Arguments => "[monitor|protect]";

    public string Description => "menampilkan atau mengganti mode";

    public string Execute(IReadOnlyList<string> arguments) => arguments switch
    {
        [] or ["monitor"] => $"Mode sekarang: {StatusText.Mode(config.Current.Mode)}.",
        ["protect"] => "Mode protect belum tersedia karena versi ini belum bisa memblokir.",
        _ => $"Cara pakai: {Name} {Arguments}"
    };
}
