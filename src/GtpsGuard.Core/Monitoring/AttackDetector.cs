using GtpsGuard.Configuration;

namespace GtpsGuard.Monitoring;

public abstract record AttackEvent
{
    public sealed record Started(double PacketsPerSecond) : AttackEvent;

    public sealed record Ended(TimeSpan Duration, double PeakPacketsPerSecond) : AttackEvent;
}

/// <summary>Menentukan kapan serangan dimulai dan selesai, tanpa terpancing lonjakan sesaat.</summary>
public sealed class AttackDetector
{
    private TimeSpan _overLimit;
    private TimeSpan _calm;
    private TimeSpan _duration;
    private double _peak;

    public bool IsUnderAttack { get; private set; }

    public AttackEvent? Observe(double packetsPerSecond, TimeSpan elapsed, UdpAttackConfig limits)
    {
        var isOver = packetsPerSecond > limits.PacketsPerSecond;
        _duration += elapsed;
        _peak = Math.Max(_peak, packetsPerSecond);

        return IsUnderAttack
            ? ObserveAttack(isOver, elapsed, limits)
            : ObserveNormal(packetsPerSecond, isOver, elapsed, limits);
    }

    private AttackEvent.Started? ObserveNormal(
        double packetsPerSecond, bool isOver, TimeSpan elapsed, UdpAttackConfig limits)
    {
        // Saat tenang berkurang pelan, bukan langsung nol, supaya serangan yang hidup-mati tetap ketahuan.
        _overLimit += isOver ? elapsed : -elapsed;
        if (_overLimit <= TimeSpan.Zero)
        {
            Reset();
            return null;
        }

        if (!isOver || _overLimit < TimeSpan.FromSeconds(limits.StartAfterSeconds))
            return null;

        IsUnderAttack = true;
        return new AttackEvent.Started(packetsPerSecond);
    }

    private AttackEvent.Ended? ObserveAttack(bool isOver, TimeSpan elapsed, UdpAttackConfig limits)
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
