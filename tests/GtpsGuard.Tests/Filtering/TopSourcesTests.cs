using GtpsGuard.Filtering;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Filtering;

public class TopSourcesTests
{
    private readonly TopSources _sources = new();

    [Fact]
    public void Loud_senders_are_found_between_countless_made_up_ones()
    {
        for (var i = 0; i < 200_000; i++)
        {
            _sources.Note(MadeUp(i));
            if (i % 5 == 0)
                _sources.Note(Loud(1));
            if (i % 10 == 0)
                _sources.Note(Loud(2));
        }

        var top = _sources.List(3);

        Assert.Equal([Loud(1), Loud(2)], top.Select(t => t.Address));
        Assert.InRange(top[0].Packets, 30_000, 40_000);
        Assert.InRange(top[1].Packets, 13_000, 20_000);
    }

    [Fact]
    public void Made_up_senders_alone_leave_the_list_empty()
    {
        for (var i = 0; i < 200_000; i++)
            _sources.Note(MadeUp(i));

        Assert.Empty(_sources.List(5));
    }

    [Fact]
    public void Handful_of_refused_packets_is_not_worth_a_name()
    {
        for (var i = 0; i < 99; i++)
            _sources.Note(Loud(1));
        Assert.Empty(_sources.List(5));

        _sources.Note(Loud(1));
        Assert.Equal(100, Assert.Single(_sources.List(5)).Packets);
    }

    [Fact]
    public void Sender_that_stopped_fades_away()
    {
        for (var i = 0; i < 10_000; i++)
            _sources.Note(Loud(1));

        for (var minute = 0; minute < 7; minute++)
            _sources.Fade();

        Assert.Empty(_sources.List(5));
    }

    [Fact]
    public void Fading_halves_the_count_even_after_a_flood_of_made_up_senders()
    {
        for (var i = 0; i < 200_000; i++)
            _sources.Note(MadeUp(i));
        for (var i = 0; i < 10_000; i++)
            _sources.Note(Loud(1));

        _sources.Fade();

        Assert.InRange(_sources.List(1)[0].Packets, 4_900, 5_100);
    }

    [Fact]
    public void Noting_a_sender_does_not_allocate()
    {
        Assert.Equal(0, Allocation.Of(() =>
        {
            for (var i = 0; i < 10_000; i++)
                _sources.Note(MadeUp(i));
        }));
    }

    private static ClientAddress Loud(int number) => new((UInt128)number);

    private static ClientAddress MadeUp(int number) => new((UInt128)(number + 1_000) * 7_919);
}
