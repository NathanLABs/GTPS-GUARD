using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed class UnbanCommand(BanList bans, AccessRules access, Func<GuardConfig> readConfig) : IGuardCommand
{
    public string Name => "unban";

    public string Arguments => "<ip>";

    public string Description => "mencabut ban";

    public string Execute(IReadOnlyList<string> arguments)
    {
        if (arguments.Count != 1)
            return "Tulis seperti unban 203.0.113.7. Ketik ban untuk melihat daftarnya.";

        if (!AddressRange.TryParse(arguments[0], out var target, out var problem))
            return BanCommand.Capitalized(problem);

        var isLifted = bans.Remove(target);
        access.Refresh();

        var answer = isLifted ? $"Ban {target} dicabut." : $"{target} tidak sedang diban.";
        if (bans.Covering(target).FirstOrDefault() is { } wider)
            return $"{answer} Tapi alamat ini ikut ban {wider.Target}, ketik unban {wider.Target} untuk mencabutnya.";

        return readConfig().Access.Blacklist.Any(range => range.Contains(target.First))
            ? $"{answer} Tapi alamat ini ada di access.blacklist di file pengaturan. Hapus dari sana, lalu ketik reload."
            : answer;
    }
}
