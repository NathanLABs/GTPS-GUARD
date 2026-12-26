using System.Buffers.Binary;

namespace GtpsGuard.Filtering;

public static class EnetHeader
{
    // connect asli 31 sampai 62 byte, dilonggarin buat klien modifan
    private const int ShortestConnect = 16;
    private const int LongestConnect = 128;

    // klien baru naruh 6 byte acak di depan header
    private const int NewHeaderPrefix = 6;

    // peerID 0xFFF + ada jam kirim. bit 0x4000 = dikompres, boleh ada boleh nggak
    private const int NoPeerYet = 0x8FFF;
    private const int IgnoreCompressed = 0xBFFF;

    public static bool LooksLikeConnect(ReadOnlySpan<byte> payload) =>
        payload.Length is >= ShortestConnect and <= LongestConnect
        && (HasNoPeerYet(payload) || HasNoPeerYet(payload[NewHeaderPrefix..]));

    private static bool HasNoPeerYet(ReadOnlySpan<byte> header) =>
        (BinaryPrimitives.ReadUInt16BigEndian(header) & IgnoreCompressed) == NoPeerYet;
}
