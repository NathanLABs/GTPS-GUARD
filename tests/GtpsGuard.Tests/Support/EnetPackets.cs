namespace GtpsGuard.Tests.Support;

internal static class EnetPackets
{
    // header lama: peerID dulu, header baru: 6 byte acak di depannya
    public static byte[] Connect(bool isNewHeader = false, bool isCompressed = false)
    {
        byte[] header = [(byte)(isCompressed ? 0xCF : 0x8F), 0xFF, 0x12, 0x34];
        byte[] body = [.. header, .. new byte[isCompressed ? 27 : 52]];
        return isNewHeader ? [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, .. body] : body;
    }

    public static byte[] Data(int peer = 3, int length = 60)
    {
        var payload = new byte[length];
        payload[0] = (byte)(0x80 | (peer >> 8));
        payload[1] = (byte)peer;
        return payload;
    }
}
