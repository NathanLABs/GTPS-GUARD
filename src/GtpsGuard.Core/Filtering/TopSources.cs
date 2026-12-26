using GtpsGuard.Net;

namespace GtpsGuard.Filtering;

public readonly record struct TopSource(ClientAddress Address, long Packets);

// cuma ingat 32 pengirim. yang acak saling gusur, yang ngotot nyangkut
public sealed class TopSources
{
    private const int FewestPackets = 100;

    private readonly Entry[] _entries = new Entry[32];

    public void Note(ClientAddress address)
    {
        var quietest = 0;
        for (var i = 0; i < _entries.Length; i++)
        {
            ref var entry = ref _entries[i];
            if (entry.Count > 0 && entry.Address == address)
            {
                entry.Count++;
                return;
            }

            if (entry.Count < _entries[quietest].Count)
                quietest = i;
        }

        ref var replaced = ref _entries[quietest];
        replaced.Address = address;
        replaced.Inherited = replaced.Count;
        replaced.Count++;
    }

    public void Fade()
    {
        foreach (ref var entry in _entries.AsSpan())
        {
            entry.Count /= 2;
            entry.Inherited /= 2;
        }
    }

    public IReadOnlyList<TopSource> List(int count) =>
    [
        .. _entries
            .Select(e => new TopSource(e.Address, e.Count - e.Inherited))
            .Where(s => s.Packets >= FewestPackets)
            .OrderByDescending(s => s.Packets)
            .Take(count)
    ];

    private struct Entry
    {
        public ClientAddress Address;
        public long Count;

        // hitungan bekas pengirim yang digusur, bukan punya alamat ini
        public long Inherited;
    }
}
