using GtpsGuard.Net;
using GtpsGuard.Web;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Web;

public class UpstreamGateTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly FakeTimeProvider _time = new();
    private readonly UpstreamGate _gate;
    private readonly VisitorTable _visitors;
    private readonly Queue<Visitor> _inside = [];
    private int _lastVisitor;

    public UpstreamGateTests()
    {
        _gate = new UpstreamGate(_time);
        _visitors = new VisitorTable(_time);
    }

    [Fact]
    public async Task Strangers_leave_a_quarter_of_the_places_to_people_who_play_here()
    {
        for (var i = 0; i < 6; i++)
            Assert.True(await Enter());

        var stranger = Enter();
        Assert.False(stranger.IsCompleted);
        Assert.True(await Enter(isRegular: true));
        Assert.True(await Enter(isRegular: true));
        Assert.False(Enter(isRegular: true).IsCompleted);
    }

    [Fact]
    public async Task Freed_place_goes_to_a_regular_first_and_then_in_order()
    {
        for (var i = 0; i < 6; i++)
            await Enter();
        for (var i = 0; i < 2; i++)
            await Enter(isRegular: true);
        var first = Enter();
        var second = Enter();
        var regular = Enter(isRegular: true);

        Leave();
        Assert.True(await regular);
        Assert.False(first.IsCompleted);

        Leave();
        Leave();
        Assert.False(first.IsCompleted);
        Leave();
        Assert.True(await first);
        Assert.False(second.IsCompleted);
    }

    [Fact]
    public async Task Waiting_ends_when_patience_runs_out_and_the_place_is_not_lost()
    {
        for (var i = 0; i < 6; i++)
            await Enter();
        var impatient = Enter();

        _time.Advance(Patience);
        Assert.False(await impatient);

        var next = Enter();
        Leave();
        Assert.True(await next);
    }

    [Fact]
    public async Task Visitor_who_leaves_while_waiting_does_not_take_a_place()
    {
        for (var i = 0; i < 6; i++)
            await Enter();
        using var left = new CancellationTokenSource();
        var waiting = _gate.EnterAsync(NewVisitor(), isRegular: false, 8, Patience, left.Token);
        await left.CancelAsync();
        Assert.False(await waiting);

        Leave();
        Assert.True(await Enter());
        Assert.Equal(6, _gate.Active);
    }

    [Fact]
    public async Task Queue_has_an_end()
    {
        for (var i = 0; i < 6; i++)
            await Enter();
        var waiting = Enumerable.Range(0, 32).Select(_ => Enter()).ToList();

        Assert.All(waiting, w => Assert.False(w.IsCompleted));
        Assert.False(await Enter());
    }

    [Fact]
    public async Task Larger_limit_counts_at_once()
    {
        for (var i = 0; i < 6; i++)
            await Enter();

        Assert.True(await _gate.EnterAsync(NewVisitor(), isRegular: false, 100, Patience, CancellationToken.None));
    }

    [Fact]
    public async Task Nobody_is_counted_twice_or_lost_under_pressure()
    {
        var most = 0;
        var visitors = Enumerable.Range(0, 30).Select(_ => NewVisitor()).ToList();
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(async () =>
        {
            for (var round = 0; round < 50; round++)
            {
                if (!await _gate.EnterAsync(visitors[i % 30], isRegular: i % 5 == 0, 40, Patience, CancellationToken.None))
                    continue;

                InterlockedMax(ref most, _gate.Active);
                await Task.Yield();
                _gate.Leave(visitors[i % 30], 40);
            }
        })));

        Assert.Equal(0, _gate.Active);
        Assert.InRange(most, 2, 40);
    }

    [Fact]
    public async Task One_visitor_waits_for_his_own_requests_without_holding_up_the_others()
    {
        var greedy = NewVisitor();
        Task<bool> EnterGreedy() => _gate.EnterAsync(greedy, isRegular: false, 100, Patience, CancellationToken.None);

        for (var i = 0; i < 25; i++)
            Assert.True(await EnterGreedy());
        var waiting = Enumerable.Range(0, 100).Select(_ => EnterGreedy()).ToList();
        Assert.All(waiting, w => Assert.False(w.IsCompleted));
        Assert.False(await EnterGreedy());

        Assert.True(await _gate.EnterAsync(NewVisitor(), isRegular: false, 100, Patience, CancellationToken.None));
        _gate.Leave(greedy, 100);
        Assert.True(await waiting[0]);
        Assert.False(waiting[1].IsCompleted);
        Assert.Equal(26, _gate.Active);
    }

    [Fact]
    public async Task Someone_behind_a_visitor_who_must_wait_is_let_in_first()
    {
        var greedy = NewVisitor();
        for (var i = 0; i < 4; i++)
            await _gate.EnterAsync(greedy, isRegular: false, 8, Patience, CancellationToken.None);
        var others = new[] { NewVisitor(), NewVisitor() };
        foreach (var other in others)
            await _gate.EnterAsync(other, isRegular: false, 8, Patience, CancellationToken.None);
        var stuck = _gate.EnterAsync(greedy, isRegular: false, 8, Patience, CancellationToken.None);
        var next = Enter();

        _gate.Leave(others[0], 8);

        Assert.True(await next);
        Assert.False(stuck.IsCompleted);
    }

    private Visitor NewVisitor() => _visitors.Hold(new ClientAddress((UInt128)(++_lastVisitor) << 64));

    private async Task<bool> Enter(bool isRegular = false)
    {
        var visitor = NewVisitor();
        if (!await _gate.EnterAsync(visitor, isRegular, 8, Patience, CancellationToken.None))
            return false;

        _inside.Enqueue(visitor);
        return true;
    }

    private void Leave() => _gate.Leave(_inside.Dequeue(), 8);

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }
}
