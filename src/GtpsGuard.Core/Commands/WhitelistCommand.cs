using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed class WhitelistCommand(StateStore state, AccessRules access, Func<GuardConfig> readConfig) : IGuardCommand
{
    private const int MostAddresses = 5_000;

    public string Name => "whitelist";

    public string Arguments => "[add|remove <ip>]";

    public string Description => "alamat yang bebas dari ban dan batas per IP";

    public string Execute(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0)
            return List();

        if (arguments.Count != 2)
            return "Tulis seperti whitelist add 203.0.113.7 atau whitelist remove 203.0.113.7.";

        if (!AddressRange.TryParse(arguments[1], out var target, out var problem))
            return BanCommand.Capitalized(problem);

        return arguments[0].ToLowerInvariant() switch
        {
            "add" => Add(target),
            "remove" => Remove(target),
            _ => "Pilihannya add atau remove, contoh whitelist add 203.0.113.7."
        };
    }

    private string Add(AddressRange target)
    {
        if (target.IsTooWideToBlock)
            return $"{target} terlalu lebar. Paling lebar /8 untuk IPv4 dan /16 untuk IPv6.";

        if (access.Current.Allowed.Covers(target))
            return $"{target} sudah ada di whitelist.";

        if (state.Current.Whitelist.Count >= MostAddresses)
            return $"Whitelist sudah penuh, paling banyak {MostAddresses} alamat.";

        return Save(s => s with { Whitelist = [.. s.Whitelist, target] }, $"{target} masuk whitelist. Ban, blacklist, dan batas per IP tidak berlaku untuknya.");
    }

    private string Remove(AddressRange target)
    {
        var answer = state.Current.Whitelist.Contains(target)
            ? Save(s => s with { Whitelist = [.. s.Whitelist.Where(r => r != target)] }, $"{target} dikeluarkan dari whitelist.")
            : $"{target} tidak ada di whitelist.";

        bool Covers(AddressRange range) => range.Contains(target.First) && range.Contains(target.Last);
        if (state.Current.Whitelist.Where(Covers).Select(r => (AddressRange?)r).FirstOrDefault() is { } wider)
            return $"{answer} Tapi alamat ini ikut {wider}, ketik whitelist remove {wider} untuk mengeluarkannya.";

        return readConfig().Access.Whitelist.Any(Covers)
            ? $"{answer} Tapi alamat ini ada di access.whitelist di file pengaturan. Hapus dari sana, lalu ketik reload."
            : answer;
    }

    private string Save(Func<GuardState, GuardState> change, string answer)
    {
        var problem = state.Change(change);
        access.Refresh();
        return problem is null ? answer : $"{answer} Tapi ini hilang setelah restart, karena {problem}.";
    }

    private string List()
    {
        var lines = readConfig().Access.Whitelist.Select(range => $"{range} (dari access.whitelist di file pengaturan)")
            .Concat(state.Current.Whitelist.Select(range => $"{range}"))
            .ToList();

        return lines.Count == 0
            ? "Whitelist kosong. Contoh: whitelist add 203.0.113.7"
            : "Bebas dari ban, blacklist, dan batas per IP:" + string.Concat(lines.Select(line => $"{Environment.NewLine}  {line}"));
    }
}
