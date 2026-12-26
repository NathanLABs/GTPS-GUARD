namespace GtpsGuard.Filtering;

public delegate bool KeepPacket(ReadOnlySpan<byte> packet, int index);

// sekelompok paket nempel rapat di satu buffer, yang dibuang dilewati terus sisanya dirapatkan
public sealed class PacketSieve
{
    public const int MostPackets = 255;

    private readonly int[] _lengths = new int[MostPackets];
    private readonly bool[] _keep = new bool[MostPackets];

    public long Unreadable { get; private set; }

    public int Sift<T>(Span<byte> batch, Span<T> tags, int count, KeepPacket keep, out int length)
    {
        length = batch.Length;
        if (!TryMeasure(batch, count))
        {
            Unreadable++;
            return count;
        }

        // putuskan semuanya dulu, baru ada yang digeser
        for (int i = 0, start = 0; i < count; start += _lengths[i++])
            _keep[i] = keep(batch.Slice(start, _lengths[i]), i);

        length = 0;
        var kept = 0;
        for (int i = 0, start = 0; i < count; start += _lengths[i++])
        {
            if (!_keep[i])
                continue;

            if (kept != i)
            {
                batch.Slice(start, _lengths[i]).CopyTo(batch[length..]);
                tags[kept] = tags[i];
            }

            length += _lengths[i];
            kept++;
        }

        return kept;
    }

    private bool TryMeasure(ReadOnlySpan<byte> batch, int count)
    {
        for (var i = 0; i < count; i++)
        {
            _lengths[i] = UdpPacket.LengthOf(batch);
            if (_lengths[i] == 0)
                return false;

            batch = batch[_lengths[i]..];
        }

        return batch.IsEmpty;
    }
}
