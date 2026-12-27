using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Web;

// alamat TCP gak bisa dipalsukan, jadi beda sama UDP di sini boleh ban otomatis
internal sealed class WebOffenders(
    BanList bans, AccessRules access, Func<GuardConfig> readConfig, Func<ClientAddress, bool> isRegular,
    ILogger<WebOffenders> logger)
{
    public void Note(ClientAddress address, Visitor visitor, string reason, long now)
    {
        var config = readConfig();
        if (visitor.NoteRefusal(config.Web.Limits.RefusedPerMinuteToBan, now))
            Ban(address, reason, config);
    }

    private void Ban(ClientAddress address, string reason, GuardConfig config)
    {
        var first = address.Network;
        var last = address.IsIPv4 ? first : new ClientAddress(first.Value | ulong.MaxValue);
        var target = new AddressRange(first, last);

        // satu IP bisa dipakai ratusan pemain HP, jadi yang ada pemainnya cukup kena yang paling pendek
        var shortest = isRegular(address) ? TimeSpan.FromMinutes(config.Ban.Minutes[0]) : (TimeSpan?)null;
        var ban = bans.Add(target, reason, shortest, isWebOnly: true);
        access.Refresh();
        logger.LogWarning("{Target} diban dari web selama {Length}: {Reason}", ban.Target, Wording.Duration(ban.Left), reason);
    }
}
