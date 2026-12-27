namespace GtpsGuard.Monitoring;

public readonly record struct AttackLimits(double PerSecond, int StartAfterSeconds, int StopAfterSeconds);

public abstract record AttackEvent
{
    public sealed record Started(double PerSecond) : AttackEvent;

    public sealed record Ended(TimeSpan Duration, double PeakPerSecond) : AttackEvent;
}

public sealed class AttackDetector
{
    private TimeSpan _overLimit;
    private TimeSpan _calm;
    private TimeSpan _duration;
    private double _peak;

    public bool IsUnderAttack { get; private set; }

    public AttackEvent? Observe(double perSecond, TimeSpan elapsed, AttackLimits limits)
    {
        var isOver = perSecond > limits.PerSecond;
        _duration += elapsed;
        _peak = Math.Max(_peak, perSecond);

        return IsUnderAttack
            ? ObserveAttack(isOver, elapsed, limits)
            : ObserveNormal(perSecond, isOver, elapsed, limits);
    }

    private AttackEvent.Started? ObserveNormal(
        double perSecond, bool isOver, TimeSpan elapsed, AttackLimits limits)
    {
        // turun pelan, biar serangan yang on-off tetap kena
        _overLimit += isOver ? elapsed : -elapsed / 4;
        if (_overLimit <= TimeSpan.Zero)
        {
            Reset();
            return null;
        }

        if (!isOver || _overLimit < TimeSpan.FromSeconds(limits.StartAfterSeconds))
            return null;

        IsUnderAttack = true;
        return new AttackEvent.Started(perSecond);
    }

    private AttackEvent.Ended? ObserveAttack(bool isOver, TimeSpan elapsed, AttackLimits limits)
    {
        _calm = isOver ? TimeSpan.Zero : _calm + elapsed;
        if (_calm < TimeSpan.FromSeconds(limits.StopAfterSeconds))
            return null;

        var ended = new AttackEvent.Ended(_duration - _calm, _peak);
        IsUnderAttack = false;
        Reset();
        return ended;
    }

    private void Reset()
    {
        _overLimit = _calm = _duration = TimeSpan.Zero;
        _peak = 0;
    }
}
