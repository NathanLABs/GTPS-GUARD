using System.Globalization;
using System.Net;
using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed class BanCommand(BanList bans, AccessRules access, Func<GuardMode> readMode) : IGuardCommand
{
    private const int MostMinutes = 30 * 24 * 60;

    private static readonly AddressSet ThisComputer = AddressSet.From(
        [new AddressRange(ClientAddress.FromIPv4([127, 0, 0, 0]), ClientAddress.FromIPv4([127, 255, 255, 255])),
         new AddressRange(ClientAddress.From(IPAddress.IPv6Loopback), ClientAddress.From(IPAddress.IPv6Loopback))]);

    public string Name => "ban";

    public string Arguments => "[ip] [menit]";

    public string Description => "memblokir alamat, atau melihat daftar ban";

    public string Execute(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0)
            return List();

        if (!AddressRange.TryParse(arguments[0], out var target, out var problem))
            return Capitalized(problem);

        if (target.IsTooWideToBlock)
            return $"{target} terlalu lebar. Paling lebar /8 untuk IPv4 dan /16 untuk IPv6.";

        if (ThisComputer.Contains(target.First))
            return $"{target} adalah komputer ini sendiri.";

        if (access.Current.Allowed.Contains(target.First) && access.Current.Allowed.Contains(target.Last))
            return $"{target} ada di whitelist. Keluarkan dulu dari whitelist kalau memang mau diban.";

        TimeSpan? length = null;
        if (arguments.Count == 2 && TryReadMinutes(arguments[1], out var minutes))
            length = TimeSpan.FromMinutes(minutes);
        else if (arguments.Count > 1)
            return $"Tulis seperti ban 203.0.113.7 30. Lamanya 1 sampai {MostMinutes} menit.";

        var ban = bans.Add(target, "perintah ban", length);
        access.Refresh();

        var note = readMode() == GuardMode.Protect ? "" : " Ini baru berlaku setelah mode protect menyala.";
        return $"{ban.Target} diban {Wording.Duration(ban.Left)}.{note}";
    }

    private string List()
    {
        var active = bans.Active.OrderBy(ban => ban.Left).ToList();
        if (active.Count == 0)
            return "Tidak ada yang sedang diban. Contoh: ban 203.0.113.7";

        var width = active.Max(ban => ban.Target.ToString().Length);
        return $"{active.Count} ban sedang berjalan:" + string.Concat(active.Take(50).Select(ban =>
            $"{Environment.NewLine}  {ban.Target.ToString().PadRight(width)}  sisa {Wording.Duration(ban.Left)} ({ban.Reason})"))
            + (active.Count > 50 ? $"{Environment.NewLine}  dan {active.Count - 50} lagi" : "");
    }

    private static bool TryReadMinutes(string text, out int minutes) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out minutes) && minutes is >= 1 and <= MostMinutes;

    internal static string Capitalized(string problem) => $"{char.ToUpperInvariant(problem[0])}{problem[1..]}.";
}
