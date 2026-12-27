using GtpsGuard.Web;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Web;

public class UpstreamGateTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly FakeTimeProvider _time = new();
    private readonly UpstreamGate _gate;

    public UpstreamGateTests() => _gate = new UpstreamGate(_time);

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

        _gate.Leave(8);
        Assert.True(await regular);
        Assert.False(first.IsCompleted);

        _gate.Leave(8);
        _gate.Leave(8);
        Assert.False(first.IsCompleted);
        _gate.Leave(8);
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
        _gate.Leave(8);
        Assert.True(await next);
    }

    [Fact]
    public async Task Visitor_who_leaves_while_waiting_does_not_take_a_place()
    {
        for (var i = 0; i < 6; i++)
            await Enter();
        using var left = new CancellationTokenSource();
        var waiting = _gate.EnterAsync(isRegular: false, 8, Patience, left.Token);
        await left.CancelAsync();
        Assert.False(await waiting);

        _gate.Leave(8);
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

        Assert.True(await _gate.EnterAsync(isRegular: false, 100, Patience, CancellationToken.None));
    }

    [Fact]
    public async Task Nobody_is_counted_twice_or_lost_under_pressure()
    {
        var most = 0;
        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(async () =>
        {
            for (var round = 0; round < 50; round++)
            {
                if (!await _gate.EnterAsync(isRegular: i % 5 == 0, 40, Patience, CancellationToken.None))
                    continue;

                InterlockedMax(ref most, _gate.Active);
                await Task.Yield();
                _gate.Leave(40);
            }
        })));

        Assert.Equal(0, _gate.Active);
        Assert.InRange(most, 2, 40);
    }

    private Task<bool> Enter(bool isRegular = false) => _gate.EnterAsync(isRegular, 8, Patience, CancellationToken.None);

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }
}
