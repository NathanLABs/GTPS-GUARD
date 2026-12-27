using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Net;

namespace GtpsGuard.Web;

// kuncinya per pengunjung, jadi yang lain gak ikut nunggu
public sealed class Visitor
{
    private const int BurstSeconds = 10;

    private readonly Lock _lock = new();
    private readonly double _secondsPerTick;

    private TokenBucket _connections;
    private TokenBucket _pages;
    private TokenBucket _logins;
    private TokenBucket _assets;
    private TokenBucket _patience;
    private int _open;
    private int _running;
    private int _holds;
    private long _seenAt;
    private bool _isGone;

    internal Visitor(ClientAddress address, double secondsPerTick)
    {
        Address = address;
        _secondsPerTick = secondsPerTick;
    }

    public ClientAddress Address { get; }

    public bool TryRequest(RequestKind kind, WebLimitsConfig limits, long now)
    {
        lock (_lock)
        {
            _seenAt = now;
            return kind switch
            {
                RequestKind.Login => TryTake(ref _logins, limits.LoginsPerSecondPerIp, now),
                RequestKind.Asset => TryTake(ref _assets, limits.AssetsPerSecondPerIp, now),
                _ => TryTake(ref _pages, limits.RequestsPerSecondPerIp, now)
            };
        }
    }

    // berapa request yang lagi dikerjain server game buat alamat ini
    public bool TryStart(int most)
    {
        lock (_lock)
        {
            if (_running >= most)
                return false;

            _running++;
            return true;
        }
    }

    public void Finish()
    {
        lock (_lock)
            _running--;
    }

    // true = sudah keterlaluan, waktunya diban
    public bool NoteRefusal(int perMinute, long now)
    {
        if (perMinute == 0)
            return false;

        lock (_lock)
        {
            if (_patience.TryTake(perMinute / 60.0, perMinute, now, _secondsPerTick))
                return false;

            _patience = default;
            return true;
        }
    }

    internal WebVerdict Open(int most, int perSecond, bool isEnforcing, long now)
    {
        lock (_lock)
        {
            _seenAt = now;
            var verdict = _open >= most ? WebVerdict.TooManyConnections
                : TryTake(ref _connections, perSecond, now) ? WebVerdict.Passed
                : WebVerdict.ConnectionsTooFast;

            if (verdict == WebVerdict.Passed || !isEnforcing)
                _open++;
            return verdict;
        }
    }

    internal void Close()
    {
        lock (_lock)
            _open--;
    }

    internal bool TryHold(long now)
    {
        lock (_lock)
        {
            if (_isGone)
                return false;

            _holds++;
            _seenAt = now;
            return true;
        }
    }

    internal void Release()
    {
        lock (_lock)
            _holds--;
    }

    internal bool TryRetire(long quietSince)
    {
        lock (_lock)
            return _isGone = _holds == 0 && _seenAt <= quietSince;
    }

    private bool TryTake(ref TokenBucket bucket, int perSecond, long now) =>
        bucket.TryTake(perSecond, perSecond * BurstSeconds, now, _secondsPerTick);
}
