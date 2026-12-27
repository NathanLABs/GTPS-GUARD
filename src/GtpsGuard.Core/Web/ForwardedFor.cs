using GtpsGuard.Net;

namespace GtpsGuard.Web;

public static class ForwardedFor
{
    private const int MostHops = 20;

    // dibaca dari kanan, soalnya yang kiri bisa diisi sembarangan sama pengunjung
    public static ClientAddress? FindVisitor(IReadOnlyList<string?> headers, AddressSet trusted)
    {
        ClientAddress? nearest = null;
        var hops = 0;
        for (var i = headers.Count - 1; i >= 0; i--)
        {
            var rest = headers[i].AsSpan();
            while (!rest.IsEmpty)
            {
                var comma = rest.LastIndexOf(',');
                if (++hops > MostHops || !TryRead(rest[(comma + 1)..].Trim(), out var address))
                    return nearest;

                if (!trusted.Contains(address))
                    return address;

                nearest = address;
                rest = comma < 0 ? [] : rest[..comma];
            }
        }

        return nearest;
    }

    // ada proxy yang ikut nulis portnya: 203.0.113.7:51234 atau [2001:db8::7]:51234
    private static bool TryRead(ReadOnlySpan<char> text, out ClientAddress address)
    {
        if (text.StartsWith('['))
        {
            var end = text.IndexOf(']');
            text = end < 0 ? [] : text[1..end];
        }
        else if (text.Count(':') == 1 && ushort.TryParse(text[(text.IndexOf(':') + 1)..], out _))
        {
            text = text[..text.IndexOf(':')];
        }

        return ClientAddress.TryParse(text.ToString(), out address);
    }
}
