using System.ComponentModel;

namespace GtpsGuard.Filtering;

internal sealed class PacketReader(IPacketPort port)
{
    public const int BufferSize = 512 * 1024;

    private const int MostFailuresInARow = 100;

    public byte[] Packets { get; } = GC.AllocateUninitializedArray<byte>(BufferSize, pinned: true);

    public PacketAddress[] Addresses { get; } = GC.AllocateArray<PacketAddress>(PacketSieve.MostPackets, pinned: true);

    // 0 = port-nya sudah ditutup. gangguan sesaat langsung dicoba lagi
    public int Read(out int length)
    {
        for (var failures = 0; ; failures++)
        {
            try
            {
                return port.Receive(Packets, Addresses, out length);
            }
            catch (Win32Exception) when (failures < MostFailuresInARow)
            {
            }
            catch (ObjectDisposedException)
            {
                length = 0;
                return 0;
            }
        }
    }
}
