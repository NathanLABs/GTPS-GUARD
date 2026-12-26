using GtpsGuard.Configuration;
using GtpsGuard.Monitoring;

namespace GtpsGuard.Tests.Monitoring;

public class AttackDetectorTests
{
    private static readonly UdpAttackConfig Limits = new()
    {
        PacketsPerSecond = 1_000,
        StartAfterSeconds = 5,
        StopAfterSeconds = 60
    };

    private readonly AttackDetector _detector = new();

    [Fact]
    public void Traffic_at_the_limit_is_normal()
    {
        Assert.Empty(Observe(1_000, seconds: 600));
        Assert.False(_detector.IsUnderAttack);
    }

    [Fact]
    public void Short_spike_is_ignored()
    {
        Assert.Empty(Observe(50_000, seconds: 4));
        Assert.Empty(Observe(10, seconds: 60));
        Assert.Empty(Observe(50_000, seconds: 4));
    }

    [Fact]
    public void Attack_starts_after_the_configured_time_above_the_limit()
    {
        Assert.Empty(Observe(5_000, seconds: 4));

        var started = Assert.IsType<AttackEvent.Started>(Assert.Single(Observe(6_000, seconds: 1)));

        Assert.Equal(6_000, started.PacketsPerSecond);
        Assert.True(_detector.IsUnderAttack);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(4, 4)]
    [InlineData(3, 6)]
    public void Pulsing_attack_is_reported_once_and_stays_active(int on, int off)
    {
        var events = new List<AttackEvent>();
        for (var pulse = 0; pulse < 60; pulse++)
        {
            events.AddRange(Observe(50_000, on));
            events.AddRange(Observe(10, off));
        }

        Assert.IsType<AttackEvent.Started>(Assert.Single(events));
        Assert.True(_detector.IsUnderAttack);
    }

    [Fact]
    public void Rare_short_peaks_are_not_an_attack()
    {
        for (var peak = 0; peak < 60; peak++)
        {
            Assert.Empty(Observe(50_000, seconds: 1));
            Assert.Empty(Observe(10, seconds: 9));
        }
    }

    [Fact]
    public void Attack_ends_only_after_an_uninterrupted_calm_period()
    {
        Observe(5_000, seconds: 5);

        Assert.Empty(Observe(10, seconds: 59));
        Assert.Empty(Observe(5_000, seconds: 1));
        Assert.Empty(Observe(10, seconds: 59));
        Assert.IsType<AttackEvent.Ended>(Assert.Single(Observe(10, seconds: 1)));

        Assert.False(_detector.IsUnderAttack);
    }

    [Fact]
    public void End_report_covers_the_attack_itself_without_the_calm_period()
    {
        Observe(5_000, seconds: 5);
        Observe(90_000, seconds: 10);
        Observe(3_000, seconds: 15);

        var ended = Assert.IsType<AttackEvent.Ended>(Assert.Single(Observe(10, seconds: 60)));

        Assert.Equal(TimeSpan.FromSeconds(30), ended.Duration);
        Assert.Equal(90_000, ended.PeakPacketsPerSecond);
    }

    [Fact]
    public void Second_attack_is_reported_separately()
    {
        Observe(90_000, seconds: 5);
        Observe(10, seconds: 60);

        Assert.IsType<AttackEvent.Started>(Assert.Single(Observe(5_000, seconds: 5)));
        var ended = Assert.IsType<AttackEvent.Ended>(Assert.Single(Observe(10, seconds: 60)));

        Assert.Equal(5_000, ended.PeakPacketsPerSecond);
        Assert.Equal(TimeSpan.FromSeconds(5), ended.Duration);
    }

    [Fact]
    public void Raising_the_limit_during_an_attack_takes_effect_at_once()
    {
        Observe(5_000, seconds: 5);
        var higher = Limits with { PacketsPerSecond = 10_000 };

        var events = Observe(5_000, seconds: 60, higher);

        Assert.IsType<AttackEvent.Ended>(Assert.Single(events));
    }

    private List<AttackEvent> Observe(double packetsPerSecond, int seconds, UdpAttackConfig? limits = null)
    {
        var events = new List<AttackEvent>();
        for (var second = 0; second < seconds; second++)
        {
            if (_detector.Observe(packetsPerSecond, TimeSpan.FromSeconds(1), limits ?? Limits) is { } happened)
                events.Add(happened);
        }

        return events;
    }
}
