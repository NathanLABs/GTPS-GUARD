using System.Runtime.InteropServices;

namespace GtpsGuard.Filtering;

[Flags]
internal enum PortFlags : ulong
{
    Divert = 0,
    Sniff = 1,
    Drop = 2,
    ReceiveOnly = 4,
    SendOnly = 8
}

// WINDIVERT_ADDRESS. isinya dikirim balik apa adanya, yang dibaca cuma jamnya
[StructLayout(LayoutKind.Explicit, Size = 80)]
internal struct PacketAddress
{
    [FieldOffset(0)]
    public long Timestamp;

    [FieldOffset(8)]
    public uint Flags;

    [FieldOffset(16)]
    public uint InterfaceIndex;
}

internal interface IPacketDriver
{
    IPacketPort Open(string filter, PortFlags flags, short priority = 0);
}

internal interface IPacketPort : IDisposable
{
    bool IsReleased { get; }

    // 0 = sudah ditutup dan antreannya habis
    int Receive(Span<byte> packets, Span<PacketAddress> addresses, out int length);

    bool Send(ReadOnlySpan<byte> packets, ReadOnlySpan<PacketAddress> addresses);

    // paket baru langsung lewat, yang sudah antre masih bisa dibaca
    void StopReceiving();
}
