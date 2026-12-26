using GtpsGuard.Net;

namespace GtpsGuard.Filtering;

public readonly record struct SourceLimits(double PacketsPerSecond, double BytesPerSecond, double ConnectionsPerSecond);

public readonly record struct RefusedSource(ClientAddress Address, long Packets);

// dipakai satu thread saja, makanya gak ada lock
public sealed class SourceBuckets
{
    private const int SlotsPerSet = 8;
    private const double BurstSeconds = 2;

    private readonly Slot[] _slots;
    private readonly double _secondsPerTick;

    public SourceBuckets(TimeProvider time, int capacity = 65_536)
    {
        _slots = new Slot[Math.Max(SlotsPerSet, capacity / SlotsPerSet * SlotsPerSet)];
        _secondsPerTick = 1.0 / time.TimestampFrequency;
    }

    public bool TryTake(ClientAddress address, int bytes, bool isNewConnection, long now, in SourceLimits limits)
    {
        ref var slot = ref Find(address);

        // slot baru diisi penuh, jadi alamat yang kegusur gak pernah dirugikan
        var seconds = slot.SeenAt == 0 ? BurstSeconds : (now - slot.SeenAt) * _secondsPerTick;
        slot.SeenAt = now;
        slot.Packets = Refill(slot.Packets, limits.PacketsPerSecond, seconds);
        slot.Bytes = Refill(slot.Bytes, limits.BytesPerSecond, seconds);
        slot.Connections = Refill(slot.Connections, limits.ConnectionsPerSecond, seconds);

        if (slot.Packets < 1 || slot.Bytes < bytes || (isNewConnection && slot.Connections < 1))
        {
            slot.Refused++;
            return false;
        }

        slot.Packets--;
        slot.Bytes -= bytes;
        if (isNewConnection)
            slot.Connections--;
        return true;
    }

    public IReadOnlyList<RefusedSource> TakeMostRefused(int count)
    {
        var top = new List<RefusedSource>();
        foreach (ref var slot in _slots.AsSpan())
        {
            if (slot.Refused == 0)
                continue;

            top.Add(new RefusedSource(slot.Address, slot.Refused));
            slot.Refused = 0;
        }

        return [.. top.OrderByDescending(t => t.Packets).Take(count)];
    }

    private static double Refill(double tokens, double perSecond, double seconds) =>
        Math.Min(perSecond * BurstSeconds, tokens + perSecond * seconds);

    private ref Slot Find(ClientAddress address)
    {
        var sets = (uint)(_slots.Length / SlotsPerSet);
        var set = _slots.AsSpan((int)((uint)address.GetHashCode() % sets) * SlotsPerSet, SlotsPerSet);

        var oldest = 0;
        for (var i = 0; i < set.Length; i++)
        {
            if (set[i].Address == address && set[i].SeenAt != 0)
                return ref set[i];

            if (set[i].SeenAt < set[oldest].SeenAt)
                oldest = i;
        }

        set[oldest] = new Slot { Address = address };
        return ref set[oldest];
    }

    private struct Slot
    {
        public ClientAddress Address;
        public long SeenAt;
        public double Packets;
        public double Bytes;
        public double Connections;
        public long Refused;
    }
}
