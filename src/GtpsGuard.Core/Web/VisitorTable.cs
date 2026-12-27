using System.Collections.Concurrent;
using GtpsGuard.Configuration;
using GtpsGuard.Net;

namespace GtpsGuard.Web;

public sealed class VisitorTable
{
    private const int FewestPerIp = 10;

    // paling lama itu jatah nebak password, 5 kali 3 menit
    private static readonly TimeSpan QuietTime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RecentTime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan QuietTimeWhenFull = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<ClientAddress, Visitor> _visitors = new();
    private readonly TimeProvider _time;
    private readonly int _capacity;
    private readonly double _secondsPerTick;
    private readonly Visitor _crowd;
    private readonly Lock _roomLock = new();

    private long? _madeRoomAt;
    private int _count;
    private int _open;

    public VisitorTable(TimeProvider time, int capacity = 50_000)
    {
        _time = time;
        _capacity = capacity;
        _secondsPerTick = 1.0 / time.TimestampFrequency;
        _crowd = new Visitor(default, _secondsPerTick, isShared: true);
    }

    public int Count => Volatile.Read(ref _count);

    public int OpenConnections => Volatile.Read(ref _open);

    // selama dipegang, catatannya gak bakal dibuang
    public Visitor Hold(ClientAddress address)
    {
        var key = address.Network;
        while (true)
        {
            if (!_visitors.TryGetValue(key, out var visitor))
            {
                // tabel penuh: yang gak kebagian tempat berbagi satu jatah
                if (Count >= _capacity && !TryMakeRoom())
                    visitor = _crowd;
                else if (_visitors.TryAdd(key, visitor = new Visitor(key, _secondsPerTick)))
                    Interlocked.Increment(ref _count);
                else
                    continue;
            }

            if (visitor.TryHold(_time.GetTimestamp()))
                return visitor;
        }
    }

    public void Release(Visitor visitor) => visitor.Release();

    public WebVerdict Open(Visitor visitor, WebLimitsConfig limits, bool isRegular, bool isEnforcing, long now)
    {
        // makin penuh makin kecil jatahnya, jadi segelintir alamat gak bisa ngabisin semua tempat
        var free = limits.Connections - OpenConnections;
        var verdict = free <= (isRegular ? 0 : limits.Connections / 16)
            ? WebVerdict.ServerFull
            : visitor.Open(
                Math.Min(limits.ConnectionsPerIp, Math.Max(FewestPerIp, free / 8)),
                limits.NewConnectionsPerSecondPerIp, isEnforcing, now);

        if (verdict == WebVerdict.ServerFull && !isEnforcing)
            visitor.Open(int.MaxValue, limits.NewConnectionsPerSecondPerIp, isEnforcing: false, now);

        if (verdict == WebVerdict.Passed || !isEnforcing)
            Interlocked.Increment(ref _open);
        return verdict;
    }

    public void Close(Visitor visitor)
    {
        visitor.Close();
        Interlocked.Decrement(ref _open);
    }

    public void Sweep() => Sweep(QuietTime);

    public int CountRecent(Func<ClientAddress, bool> condition)
    {
        var quietSince = Before(RecentTime);
        return _visitors.Count(visitor => !visitor.Value.IsQuiet(quietSince) && condition(visitor.Key));
    }

    private bool TryMakeRoom()
    {
        lock (_roomLock)
        {
            // nyapu tabel penuh itu mahal, jadi paling sering sedetik sekali
            if (_madeRoomAt is not { } madeAt || _time.GetElapsedTime(madeAt) >= TimeSpan.FromSeconds(1))
            {
                Sweep(QuietTimeWhenFull);
                _madeRoomAt = _time.GetTimestamp();
            }

            return Count < _capacity;
        }
    }

    private long Before(TimeSpan time) => _time.GetTimestamp() - (long)(time.TotalSeconds / _secondsPerTick);

    private void Sweep(TimeSpan quietTime)
    {
        var quietSince = Before(quietTime);
        foreach (var (key, visitor) in _visitors)
        {
            if (visitor.TryRetire(quietSince) && _visitors.TryRemove(key, out _))
                Interlocked.Decrement(ref _count);
        }
    }
}
