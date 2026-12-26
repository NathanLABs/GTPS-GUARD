using System.Globalization;

namespace GtpsGuard.Net;

public readonly record struct AddressRange(ClientAddress First, ClientAddress Last)
{
    private const string Examples = "tulis seperti 203.0.113.7, 203.0.113.0/24, atau 2001:db8::/32";

    // lebih lebar dari /8 (ipv6 /16) hampir pasti salah ketik
    public bool IsTooWideToBlock => Last.Value - First.Value >= UInt128.One << (First.IsIPv4 ? 24 : 112);

    // termasuk 0.0.0.0 dan ::, windows firewall juga nolak yang ipv6
    public bool IsThisComputer =>
        First.IsIPv4 ? First.Value >> 24 == 0xFFFF7F || (First == Last && (uint)First.Value == 0) : Last.Value <= 1;

    public bool Contains(ClientAddress address) => address >= First && address <= Last;

    public static bool TryParse(string text, out AddressRange range, out string problem)
    {
        range = default;
        problem = $"\"{text}\" bukan alamat IP yang benar, {Examples}";

        var parts = text.Split('/');
        if (parts.Length > 2 || !ClientAddress.TryParse(parts[0], out var address))
            return false;

        var prefix = address.Bits;
        if (parts.Length == 2 && !TryParsePrefix(parts[1], address.Bits, out prefix))
        {
            problem = $"angka setelah garis miring di \"{text}\" harus 0 sampai {address.Bits}";
            return false;
        }

        var hostPart = HostPart(address.Bits - prefix);
        var first = new ClientAddress(address.Value & ~hostPart);
        range = new AddressRange(first, new ClientAddress(first.Value | hostPart));

        if (first != address)
        {
            problem = $"\"{text}\" menunjuk ke tengah jaringan, mungkin maksudnya {range} atau {address}";
            return false;
        }

        if (first.IsIPv4 != range.Last.IsIPv4 || !first.IsIPv4 && range.Contains(ClientAddress.FromIPv4([0, 0, 0, 0])))
        {
            problem = $"\"{text}\" ikut mencakup semua IPv4. Untuk semua IPv6 tulis 2000::/3";
            return false;
        }

        problem = "";
        return true;
    }

    public override string ToString()
    {
        if (First == Last)
            return First.ToString();

        var hostPart = First.Value ^ Last.Value;
        var isNetwork = (hostPart & (hostPart + 1)) == 0 && (First.Value & hostPart) == 0;
        return isNetwork
            ? $"{First}/{First.Bits - (int)UInt128.PopCount(hostPart)}"
            : $"{First}-{Last}";
    }

    private static UInt128 HostPart(int bits) => bits == 128 ? UInt128.MaxValue : (UInt128.One << bits) - 1;

    private static bool TryParsePrefix(string text, int max, out int prefix) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out prefix)
        && prefix <= max
        && text == prefix.ToString(CultureInfo.InvariantCulture);
}
