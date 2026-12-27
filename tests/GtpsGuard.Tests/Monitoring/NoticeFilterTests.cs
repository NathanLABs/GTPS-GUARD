using GtpsGuard.Monitoring;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Monitoring;

public class NoticeFilterTests
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    private readonly FakeTimeProvider _time = new();
    private readonly NoticeFilter _filter;

    public NoticeFilterTests() => _filter = new NoticeFilter(_time);

    [Fact]
    public void Start_and_end_of_an_attack_are_both_announced()
    {
        Assert.True(Start());
        Pass(1);
        Assert.True(End());
    }

    [Fact]
    public void Attack_that_keeps_coming_back_is_announced_once_per_pause()
    {
        var sent = 0;
        for (var minute = 0; minute < 60; minute += 2)
        {
            sent += Start() ? 1 : 0;
            Pass(1);
            sent += End() ? 1 : 0;
            Pass(1);
        }

        Assert.InRange(sent, 16, 20);
    }

    [Fact]
    public void End_is_kept_quiet_when_the_start_was()
    {
        Start();
        End();
        Pass(1);

        Assert.False(Start());
        Assert.False(End());
        Pass(5);
        Assert.True(Start());
    }

    [Fact]
    public void Game_and_web_have_their_own_pause()
    {
        Assert.True(Start());
        Assert.True(Start(AttackTarget.Web));
    }

    private bool Start(AttackTarget target = AttackTarget.Game) =>
        _filter.ShouldSend(new AttackNotice(target, new AttackEvent.Started(1), 1), Pause);

    private bool End() => _filter.ShouldSend(new AttackNotice(AttackTarget.Game, new AttackEvent.Ended(Pause, 1), 1), Pause);

    private void Pass(int minutes) => _time.Advance(TimeSpan.FromMinutes(minutes));
}
