using System.ComponentModel;
using System.Runtime.InteropServices;

namespace GtpsGuard.Filtering;

internal sealed unsafe class WinDivertPort(WinDivertHandle handle) : IPacketPort
{
    private const int StopReceive = 1;

    // kode error windows, dari winerror.h
    private const int InvalidHandle = 6;
    private const int NoData = 232;
    private const int OperationAborted = 995;

    public bool IsReleased => handle.IsReleased;

    public int Receive(Span<byte> packets, Span<PacketAddress> addresses, out int length)
    {
        uint received = 0;
        var addressBytes = (uint)(addresses.Length * sizeof(PacketAddress));
        fixed (byte* packetStart = packets)
        fixed (PacketAddress* addressStart = addresses)
        {
            if (WinDivert.Receive(
                handle, packetStart, (uint)packets.Length, &received, 0, addressStart, &addressBytes, 0))
            {
                length = (int)received;
                return (int)(addressBytes / sizeof(PacketAddress));
            }
        }

        length = 0;
        var error = Marshal.GetLastPInvokeError();
        return error is NoData or InvalidHandle or OperationAborted ? 0 : throw new Win32Exception(error);
    }

    public bool Send(ReadOnlySpan<byte> packets, ReadOnlySpan<PacketAddress> addresses)
    {
        uint sent = 0;
        fixed (byte* packetStart = packets)
        fixed (PacketAddress* addressStart = addresses)
        {
            return WinDivert.Send(
                handle, packetStart, (uint)packets.Length, &sent, 0,
                addressStart, (uint)(addresses.Length * sizeof(PacketAddress)), 0);
        }
    }

    public void StopReceiving()
    {
        try
        {
            WinDivert.Shutdown(handle, StopReceive);
        }
        catch (ObjectDisposedException)
        {
            // sudah keburu ditutup
        }
    }

    public void Dispose() => handle.Dispose();
}
