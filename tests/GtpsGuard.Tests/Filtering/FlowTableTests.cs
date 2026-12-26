using GtpsGuard.Filtering;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Filtering;

public class FlowTableTests
{
    private const int GamePort = 17091;

    // server enet ngulang jawabannya di jam segini kalau pemainnya gak nyaut
    private static readonly double[] UnansweredReplies = [0, 0.5, 1.5, 3.5, 7.5, 15.5];

    private readonly FakeTimeProvider _time = new();
    private readonly FlowTable _flows;

    public FlowTableTests()
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        _flows = new FlowTable(_time);
    }

    [Fact]
    public void Sender_is_unknown_until_the_server_replies()
    {
        Assert.Null(_flows.Find(Player(1)));

        Reply(Player(1));

        Assert.NotNull(_flows.Find(Player(1)));
        Assert.Null(_flows.Find(Player(1) with { PlayerPort = 6000 }));
        Assert.Null(_flows.Find(Player(1) with { GamePort = 17092 }));
    }

    [Fact]
    public void Made_up_sender_is_never_proven_and_is_forgotten_with_the_server_slot()
    {
        for (var second = 0.0; second < 31.5; second += 0.1)
        {
            if (UnansweredReplies.Any(at => Math.Abs(at - second) < 0.01))
                Reply(Player(1));

            Advance(0.1);
            Assert.False(_flows.Find(Player(1))!.IsProven, $"detik {second:F1}");
            Assert.Equal(1, _flows.HalfOpenOn(GamePort));
        }

        Advance(1);

        Assert.Null(_flows.Find(Player(1)));
        Assert.Equal(0, _flows.HalfOpenOn(GamePort));
        Assert.Null(_flows.UsageOf(Player(1).Address));
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.4)]
    public void Player_that_answers_is_proven_at_the_next_reply(double pause)
    {
        Reply(Player(1));
        Assert.False(_flows.Find(Player(1))!.IsProven);

        Advance(pause);
        Reply(Player(1));

        Assert.True(_flows.Find(Player(1))!.IsProven);
        Assert.Equal(0, _flows.HalfOpenOn(GamePort));
        Assert.Equal(0, _flows.UsageOf(Player(1).Address)!.HalfOpen);
        Assert.Equal(1, _flows.UsageOf(Player(1).Address)!.Connections);
    }

    [Fact]
    public void Quiet_player_that_only_gets_pings_is_proven_within_seconds()
    {
        for (var i = 0; i < 4; i++)
        {
            Reply(Player(1));
            Advance(0.5);
        }

        Assert.True(_flows.Find(Player(1))!.IsProven);
    }

    [Fact]
    public void Player_stays_known_for_a_minute_but_stops_counting_as_a_connection_earlier()
    {
        Connect(Player(1));
        Connect(Player(1) with { PlayerPort = 6000 });

        for (var i = 0; i < 8; i++)
        {
            Advance(1);
            Reply(Player(1));
        }

        Assert.Equal(1, _flows.UsageOf(Player(1).Address)!.Connections);
        Assert.NotNull(_flows.Find(Player(1) with { PlayerPort = 6000 }));

        Advance(61);
        Assert.Null(_flows.Find(Player(1)));
        Assert.Null(_flows.UsageOf(Player(1).Address));
    }

    [Fact]
    public void Connection_counts_again_when_the_server_wakes_up()
    {
        Connect(Player(1));
        Advance(20);
        Assert.Equal(0, _flows.UsageOf(Player(1).Address)!.Connections);

        Reply(Player(1));

        Assert.Equal(1, _flows.UsageOf(Player(1).Address)!.Connections);
    }

    [Fact]
    public void Connections_are_counted_per_address_and_per_ipv6_network()
    {
        Assert.True(ClientAddress.TryParse("2001:db8::1", out var first));
        Assert.True(ClientAddress.TryParse("2001:db8::2", out var second));

        Reply(new FlowKey(first, 5000, GamePort));
        Reply(new FlowKey(second, 5000, GamePort));
        Reply(Player(1));

        Assert.Equal(2, _flows.UsageOf(first)!.HalfOpen);
        Assert.Equal(1, _flows.UsageOf(Player(1).Address)!.HalfOpen);
        Assert.Equal(3, _flows.HalfOpenOn(GamePort));
        Assert.Equal(0, _flows.HalfOpenOn(17092));
    }

    [Fact]
    public void Only_proven_senders_that_talk_both_ways_are_players()
    {
        StartWatching();
        Connect(Player(1));
        Connect(Player(2));
        Reply(Player(3));
        _flows.Find(Player(1))!.NoteHeard(_time.GetTimestamp());
        _flows.Find(Player(3))!.NoteHeard(_time.GetTimestamp());
        Sweep();
        Assert.Equal(1, _flows.Players);

        Advance(6);

        Assert.Equal(0, _flows.Players);
    }

    [Fact]
    public void Number_of_players_is_unknown_while_nobody_watches_the_server()
    {
        Sweep();
        Assert.Null(_flows.Players);

        StartWatching();
        Sweep();
        Assert.Equal(0, _flows.Players);

        _flows.StopWatching();
        Assert.Null(_flows.Players);
    }

    [Fact]
    public void Knowledge_is_trusted_after_ten_seconds_of_watching()
    {
        Assert.False(IsReliable());

        _flows.StartWatching(_time.GetTimestamp());
        Advance(9.9);
        Reply(Player(1));
        Assert.False(IsReliable());
        Advance(0.2);
        Assert.True(IsReliable());

        _flows.StopWatching();
        Assert.False(IsReliable());
    }

    [Fact]
    public void Server_that_is_never_seen_replying_makes_the_knowledge_worthless()
    {
        _flows.StartWatching(_time.GetTimestamp());
        for (var second = 0; second < 60; second++)
            Advance(1);
        Assert.False(IsReliable());

        Reply(Player(1));
        Assert.True(IsReliable());

        for (var second = 0; second < 6; second++)
            Advance(1);
        Assert.False(IsReliable());
        Assert.True(_flows.CanCount(_time.GetTimestamp()));
    }

    [Fact]
    public void Slots_in_use_are_counted_per_server_port()
    {
        Connect(Player(1));
        Reply(Player(2));
        Reply(Player(3) with { GamePort = 17092 });
        Assert.Equal((2, 1), (_flows.SlotsUsedOn(GamePort), _flows.HalfOpenOn(GamePort)));
        Assert.Equal((1, 1), (_flows.SlotsUsedOn(17092), _flows.HalfOpenOn(17092)));

        Advance(6);
        Assert.Equal(1, _flows.SlotsUsedOn(GamePort));

        Advance(30);
        Assert.Equal(0, _flows.SlotsUsedOn(GamePort));
        Assert.Equal(0, _flows.SlotsUsedOn(17092));
    }

    [Fact]
    public void Counting_starts_after_three_seconds_of_watching()
    {
        _flows.StartWatching(_time.GetTimestamp());
        Advance(2.9);
        Assert.False(_flows.CanCount(_time.GetTimestamp()));

        Advance(0.2);
        Assert.True(_flows.CanCount(_time.GetTimestamp()));

        _flows.StopWatching();
        Assert.False(_flows.CanCount(_time.GetTimestamp()));
    }

    [Fact]
    public void Knowledge_that_lags_behind_is_not_trusted()
    {
        StartWatching();

        _flows.NoteLag(TimeSpan.FromMilliseconds(300));
        Assert.False(IsReliable());

        _flows.NoteLag(TimeSpan.FromMilliseconds(5));
        Assert.True(IsReliable());
    }

    [Fact]
    public void Counts_that_are_no_longer_cleaned_up_are_not_trusted()
    {
        StartWatching();
        Assert.True(IsReliable());

        _time.Advance(TimeSpan.FromSeconds(6));
        Reply(Player(1));
        Assert.False(IsReliable());

        Sweep();
        Assert.True(IsReliable());
    }

    [Fact]
    public void Full_table_is_not_trusted_until_there_is_room_again()
    {
        var flows = new FlowTable(_time, capacity: 5);
        flows.StartWatching(_time.GetTimestamp());
        _time.Advance(TimeSpan.FromSeconds(20));
        flows.Sweep(_time.GetTimestamp());
        flows.NoteReply(Player(0), _time.GetTimestamp());
        Assert.True(flows.IsReliable(_time.GetTimestamp()));
        for (var i = 0; i < 9; i++)
            flows.NoteReply(Player(i), _time.GetTimestamp());

        Assert.False(flows.IsReliable(_time.GetTimestamp()));
        Assert.Null(flows.Find(Player(7)));

        _time.Advance(TimeSpan.FromSeconds(40));
        flows.Sweep(_time.GetTimestamp());
        flows.NoteReply(Player(7), _time.GetTimestamp());

        Assert.True(flows.IsReliable(_time.GetTimestamp()));
        Assert.NotNull(flows.Find(Player(7)));
    }

    [Fact]
    public void Address_that_played_for_a_minute_is_remembered_for_a_week()
    {
        Connect(Player(1));
        Reply(Player(2));
        for (var i = 0; i < 59; i++)
        {
            Advance(1);
            Reply(Player(1));
        }

        Assert.False(_flows.IsRegular(Player(1).Address));
        Advance(1);
        Reply(Player(1));
        Advance(1);
        Assert.True(_flows.IsRegular(Player(1).Address));
        Assert.False(_flows.IsRegular(Player(2).Address));

        _time.Advance(TimeSpan.FromDays(6.9));
        Sweep();
        Assert.True(_flows.IsRegular(Player(1).Address));

        _time.Advance(TimeSpan.FromDays(0.2));
        Sweep();
        Assert.False(_flows.IsRegular(Player(1).Address));
    }

    [Fact]
    public void Ipv6_player_is_remembered_and_forgotten_by_network()
    {
        Assert.True(ClientAddress.TryParse("2001:db8::7", out var address));
        Assert.True(ClientAddress.TryParse("2001:db8::8", out var neighbour));
        for (var i = 0; i < 70; i++)
        {
            Reply(new FlowKey(address, 5000, GamePort));
            Advance(1);
        }

        Assert.True(_flows.IsRegular(address));
        Assert.True(_flows.IsRegular(neighbour));

        Advance(61);
        Assert.Null(_flows.UsageOf(address));
    }

    [Fact]
    public void Oldest_remembered_address_makes_room_for_new_ones()
    {
        var flows = new FlowTable(_time, capacity: 1_000, mostRegulars: 10);
        void Play(int from, int to)
        {
            for (var second = 0; second < 63; second++)
            {
                for (var i = from; i < to; i++)
                {
                    flows.NoteReply(Player(i), _time.GetTimestamp());
                    flows.NoteReply(Player(i), _time.GetTimestamp());
                }

                _time.Advance(TimeSpan.FromSeconds(1));
                flows.Sweep(_time.GetTimestamp());
            }
        }

        Play(0, 1);
        Assert.True(flows.IsRegular(Player(0).Address));

        Play(1, 11);
        Assert.False(flows.IsRegular(Player(0).Address));
        Assert.All(Enumerable.Range(1, 10), i => Assert.True(flows.IsRegular(Player(i).Address)));
    }

    [Fact]
    public void Remembered_addresses_have_a_limit()
    {
        var flows = new FlowTable(_time, capacity: 1_000, mostRegulars: 50);
        for (var i = 0; i < 80; i++)
        {
            flows.NoteReply(Player(i), _time.GetTimestamp());
            flows.NoteReply(Player(i), _time.GetTimestamp());
        }

        for (var second = 0; second < 62; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            for (var i = 0; i < 80; i++)
                flows.NoteReply(Player(i), _time.GetTimestamp());
            flows.Sweep(_time.GetTimestamp());
        }

        Assert.InRange(Enumerable.Range(0, 80).Count(i => flows.IsRegular(Player(i).Address)), 1, 50);
    }

    [Fact]
    public async Task Counts_stay_right_when_replies_and_cleaning_run_at_the_same_time()
    {
        var clock = TimeProvider.System;
        var flows = new FlowTable(clock);
        var second = clock.TimestampFrequency;
        var start = clock.GetTimestamp();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        // jamnya dimajuin sendiri-sendiri biar buang dan tambah terus berebut
        var replies = Task.Run(() =>
        {
            for (var i = 0; !stop.IsCancellationRequested; i++)
                flows.NoteReply(Player(i % 500), start + i * (second / 1_000));
        }, TestContext.Current.CancellationToken);
        var cleaning = Task.Run(() =>
        {
            for (var i = 0; !stop.IsCancellationRequested; i++)
                flows.Sweep(start + i * (second / 10));
        }, TestContext.Current.CancellationToken);
        await Task.WhenAll(replies, cleaning);

        flows.Sweep(long.MaxValue / 2);

        Assert.Equal(0, flows.HalfOpenOn(GamePort));
        Assert.All(Enumerable.Range(0, 500), i => Assert.Null(flows.UsageOf(Player(i).Address)));
    }

    [Fact]
    public void Looking_up_and_updating_a_known_sender_does_not_allocate()
    {
        Connect(Player(1));
        var now = _time.GetTimestamp();

        Assert.Equal(0, Allocation.Of(() =>
        {
            for (var i = 0; i < 10_000; i++)
            {
                _flows.NoteReply(Player(1), now);
                _flows.Find(Player(1))!.NoteHeard(now);
            }
        }));
    }

    private static FlowKey Player(int number) => new(new ClientAddress((UInt128)(number + 1) << 70), 5000, GamePort);

    private void Connect(FlowKey key)
    {
        Reply(key);
        Reply(key);
    }

    private void Reply(FlowKey key) => _flows.NoteReply(key, _time.GetTimestamp());

    private void Sweep() => _flows.Sweep(_time.GetTimestamp());

    private bool IsReliable() => _flows.IsReliable(_time.GetTimestamp());

    private void StartWatching()
    {
        _flows.StartWatching(_time.GetTimestamp());
        _time.Advance(TimeSpan.FromSeconds(11));
        Reply(Player(99));
        Sweep();
    }

    private void Advance(double seconds)
    {
        _time.Advance(TimeSpan.FromSeconds(seconds));
        Sweep();
    }
}
