namespace GtpsGuard.Filtering;

internal struct TokenBucket
{
    private double _tokens;
    private long _filledAt;

    public bool TryTake(double perSecond, double most, long now, double secondsPerTick)
    {
        _tokens = _filledAt == 0 ? most : Math.Min(most, _tokens + (now - _filledAt) * secondsPerTick * perSecond);
        _filledAt = now;
        if (_tokens < 1)
            return false;

        _tokens--;
        return true;
    }
}
