using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace GtpsGuard.Net;

// ipv4 disimpan sebagai ::ffff:a.b.c.d, jadi dua bentuk tulisan itu tetap satu orang
public readonly record struct ClientAddress(UInt128 Value)
{
    private const int IPv4Bits = 32;

    private static readonly UInt128 IPv4Block = (UInt128)0xFFFF << IPv4Bits;
    private static readonly UInt128 NetworkPart = UInt128.MaxValue << 64;

    public bool IsIPv4 => Value >> IPv4Bits == 0xFFFF;

    public int Bits => IsIPv4 ? IPv4Bits : 128;

    // satu rumah ipv6 biasanya dapat /64 utuh
    public ClientAddress Network => IsIPv4 ? this : new ClientAddress(Value & NetworkPart);

    public static ClientAddress FromIPv4(ReadOnlySpan<byte> bytes) =>
        new(IPv4Block | BinaryPrimitives.ReadUInt32BigEndian(bytes));

    public static ClientAddress FromIPv6(ReadOnlySpan<byte> bytes) => new(BinaryPrimitives.ReadUInt128BigEndian(bytes));

    public static ClientAddress From(IPAddress address)
    {
        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out var length);
        return length == 4 ? FromIPv4(bytes) : FromIPv6(bytes);
    }

    public static bool TryParse(string text, out ClientAddress address)
    {
        address = default;
        if (!IPAddress.TryParse(text, out var parsed))
            return false;

        // .NET mau nerima "1", "010.1.1.1", dan "[::1]:80"
        var isUsual = parsed.AddressFamily == AddressFamily.InterNetwork
            ? parsed.ToString() == text
            : text.All(c => char.IsAsciiHexDigit(c) || c is ':' or '.');
        if (!isUsual)
            return false;

        address = From(parsed);
        return true;
    }

    public override string ToString()
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, Value);
        return new IPAddress(IsIPv4 ? bytes[12..] : bytes).ToString();
    }

    public static bool operator <(ClientAddress a, ClientAddress b) => a.Value < b.Value;

    public static bool operator >(ClientAddress a, ClientAddress b) => a.Value > b.Value;

    public static bool operator <=(ClientAddress a, ClientAddress b) => a.Value <= b.Value;

    public static bool operator >=(ClientAddress a, ClientAddress b) => a.Value >= b.Value;
}
