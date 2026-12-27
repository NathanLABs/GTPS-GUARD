using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Net;

namespace GtpsGuard.Web;

// kuncinya per pengunjung, jadi yang lain gak ikut nunggu
public sealed class Visitor
{
    private const int BurstSeconds = 10;
    private const int PuzzlesPerMinute = 10;
    private const int GuessesAtOnce = 5;
    private const int SecondsPerGuess = 180;

    private readonly Lock _lock = new();
    private readonly double _secondsPerTick;
    private readonly bool _isShared;

    private TokenBucket _connections;
    private TokenBucket _pages;
    private TokenBucket _logins;
    private TokenBucket _assets;
    private TokenBucket _patience;
    private TokenBucket _puzzles;
    private TokenBucket _guesses;
    private int _open;
    private int _holds;
    private long _seenAt;
    private bool _isGone;

    internal Visitor(ClientAddress address, double secondsPerTick, bool isShared = false)
    {
        Address = address;
        _secondsPerTick = secondsPerTick;
        _isShared = isShared;
    }

    public ClientAddress Address { get; }

    // dua ini cuma boleh disentuh UpstreamGate, di dalam kuncinya
    internal int Running { get; set; }

    internal int Waiting { get; set; }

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

    // false = minta puzzle terus tapi gak pernah dikerjain
    public bool TryAskPuzzle(long now)
    {
        lock (_lock)
            return _puzzles.TryTake(PuzzlesPerMinute / 60.0, PuzzlesPerMinute, now, _secondsPerTick);
    }

    public void NoteSolved()
    {
        lock (_lock)
            _puzzles = default;
    }

    // lima kali nebak password, habis itu sekali tiap tiga menit
    public bool TryGuess(long now)
    {
        lock (_lock)
            return _guesses.TryTake(1.0 / SecondsPerGuess, GuessesAtOnce, now, _secondsPerTick);
    }

    public void ForgiveGuesses()
    {
        lock (_lock)
            _guesses = default;
    }

    // true = sudah keterlaluan, waktunya diban
    public bool NoteRefusal(int perMinute, long now)
    {
        if (perMinute == 0 || _isShared)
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

    internal bool IsQuiet(long quietSince)
    {
        lock (_lock)
            return _holds == 0 && _seenAt <= quietSince;
    }

    internal bool TryRetire(long quietSince)
    {
        lock (_lock)
            return _isGone = _holds == 0 && _seenAt <= quietSince;
    }

    private bool TryTake(ref TokenBucket bucket, int perSecond, long now) =>
        bucket.TryTake(perSecond, perSecond * BurstSeconds, now, _secondsPerTick);
}
