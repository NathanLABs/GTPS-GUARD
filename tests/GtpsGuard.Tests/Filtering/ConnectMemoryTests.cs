using GtpsGuard.Filtering;
using GtpsGuard.Net;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Filtering;

public class ConnectMemoryTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly ConnectMemory _memory;

    public ConnectMemoryTests() => _memory = new ConnectMemory(_time);

    [Fact]
    public void Enet_resend_schedule_is_recognised_every_time()
    {
        Assert.Equal(ConnectAttempt.New, Note(Player(1)));
        foreach (var pause in new[] { 0.5, 1, 2, 4, 8 })
        {
            _time.Advance(TimeSpan.FromSeconds(pause));
            Assert.Equal(ConnectAttempt.Repeated, Note(Player(1)));
        }
    }

    [Fact]
    public void Sender_that_was_let_through_but_never_answered_is_recognised()
    {
        Note(Player(1));
        _memory.NotePassed(Player(1));

        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            Assert.Equal(ConnectAttempt.Unanswered, Note(Player(1)));
        }

        Assert.Equal(ConnectAttempt.New, Note(Player(2)));
        _time.Advance(TimeSpan.FromSeconds(11));
        Assert.Equal(ConnectAttempt.New, Note(Player(1)));
    }

    [Fact]
    public void Copy_that_follows_too_quickly_is_no_resend()
    {
        Note(Player(1));
        _time.Advance(TimeSpan.FromMilliseconds(199));

        Assert.Equal(ConnectAttempt.TooSoon, Note(Player(1)));
    }

    [Fact]
    public void After_a_long_silence_the_sender_is_new_again()
    {
        Note(Player(1));
        _time.Advance(TimeSpan.FromSeconds(10.1));

        Assert.Equal(ConnectAttempt.New, Note(Player(1)));
    }

    [Fact]
    public void Another_port_or_another_server_port_is_another_sender()
    {
        var address = new ClientAddress(77);
        Note(new FlowKey(address, 5000, 17091));
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(ConnectAttempt.New, Note(new FlowKey(address, 5001, 17091)));
        Assert.Equal(ConnectAttempt.New, Note(new FlowKey(address, 5000, 17092)));
        Assert.Equal(ConnectAttempt.Repeated, Note(new FlowKey(address, 5000, 17091)));
    }

    [Fact]
    public void Most_players_are_remembered_during_a_flood_of_made_up_senders()
    {
        for (var i = 0; i < 1_000; i++)
            Note(Player(i));

        // 100 ribu per detik selama jeda kirim ulang yang pertama
        for (var i = 0; i < 50_000; i++)
            Note(Player(1_000_000 + i));
        _time.Advance(TimeSpan.FromMilliseconds(500));

        var remembered = Enumerable.Range(0, 1_000).Count(i => Note(Player(i)) == ConnectAttempt.Repeated);
        Assert.InRange(remembered, 850, 1_000);
    }

    [Fact]
    public void Made_up_senders_are_practically_never_taken_for_a_resend()
    {
        for (var i = 0; i < 300_000; i++)
            Note(Player(i));
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.InRange(
            Enumerable.Range(1_000_000, 300_000).Count(i => Note(Player(i)) == ConnectAttempt.Repeated), 0, 3);
    }

    [Fact]
    public void Still_works_after_months_without_a_restart()
    {
        _time.Advance(TimeSpan.FromDays(24.855));
        for (var i = 0; i < 40; i++)
        {
            Note(Player(i));
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(ConnectAttempt.Repeated, Note(Player(i)));
        }
    }

    private static FlowKey Player(int number) => new(new ClientAddress((UInt128)number * 104_729), 5000, 17091);

    private ConnectAttempt Note(FlowKey key) => _memory.Note(key, _time.GetTimestamp());
}
