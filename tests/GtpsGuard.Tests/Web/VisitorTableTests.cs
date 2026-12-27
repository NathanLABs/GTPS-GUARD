using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Web;

public class VisitorTableTests
{
    private static readonly WebLimitsConfig Limits = new()
    {
        RequestsPerSecondPerIp = 5,
        LoginsPerSecondPerIp = 7,
        AssetsPerSecondPerIp = 20,
        NewConnectionsPerSecondPerIp = 4,
        ConnectionsPerIp = 30,
        Connections = 1_600
    };

    private readonly FakeTimeProvider _time = new();
    private readonly VisitorTable _table;

    public VisitorTableTests()
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        _table = new VisitorTable(_time, capacity: 100);
    }

    [Theory]
    [InlineData(RequestKind.Page, 50, 5)]
    [InlineData(RequestKind.Login, 70, 7)]
    [InlineData(RequestKind.Asset, 200, 20)]
    public void Requests_get_ten_seconds_worth_at_once_and_then_the_rate(RequestKind kind, int atOnce, int perSecond)
    {
        var visitor = _table.Hold(Address(1));

        Assert.Equal(atOnce, Enumerable.Range(0, 1_000).Count(_ => visitor.TryRequest(kind, Limits, Now)));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(perSecond, Enumerable.Range(0, 1_000).Count(_ => visitor.TryRequest(kind, Limits, Now)));
    }

    [Fact]
    public void Browsing_too_fast_does_not_use_up_the_share_for_logging_in()
    {
        var visitor = _table.Hold(Address(1));
        while (visitor.TryRequest(RequestKind.Page, Limits, Now))
        {
        }

        Assert.True(visitor.TryRequest(RequestKind.Login, Limits, Now));
        Assert.True(visitor.TryRequest(RequestKind.Asset, Limits, Now));
    }

    [Fact]
    public void Ipv6_network_counts_as_one_visitor_and_ipv4_addresses_do_not()
    {
        Assert.Same(_table.Hold(Addresses.One("2001:db8::1")), _table.Hold(Addresses.One("2001:db8::ffff:2")));
        Assert.NotSame(_table.Hold(Addresses.One("203.0.113.1")), _table.Hold(Addresses.One("203.0.113.2")));
    }

    [Fact]
    public void One_address_may_only_have_so_many_connections()
    {
        var visitor = _table.Hold(Address(1));

        Assert.Equal(30, OpenMany(visitor, 100));
        Assert.Equal(WebVerdict.TooManyConnections, Open(visitor));

        _table.Close(visitor);
        Assert.Equal(WebVerdict.Passed, Open(visitor));
        Assert.Equal(30, _table.OpenConnections);
    }

    [Fact]
    public void Connections_that_follow_each_other_too_fast_are_refused()
    {
        var visitor = _table.Hold(Address(1));
        var passed = 0;
        for (var i = 0; i < 200; i++)
        {
            if (Open(visitor) != WebVerdict.Passed)
                continue;

            passed++;
            _table.Close(visitor);
        }

        Assert.Equal(40, passed);
        Assert.Equal(WebVerdict.ConnectionsTooFast, Open(visitor));
    }

    [Fact]
    public void Few_addresses_cannot_take_all_connections()
    {
        var limits = Limits with { ConnectionsPerIp = 1_000, NewConnectionsPerSecondPerIp = 1_000 };
        for (var round = 0; round < 1_600; round++)
        {
            for (var i = 0; i < 25; i++)
                _table.Open(_table.Hold(Address(i)), limits, isRegular: false, isEnforcing: true, Now);
        }

        // 25 penyerang, 1.600 tempat: jatahnya makin kecil pas makin penuh
        Assert.InRange(_table.OpenConnections, 1_000, 1_300);
        Assert.Equal(10, OpenMany(_table.Hold(Address(99)), 10));
    }

    [Fact]
    public void Last_places_are_kept_for_people_who_play_here()
    {
        var table = new VisitorTable(_time);
        WebVerdict OpenFor(int number, bool isRegular = false) =>
            table.Open(table.Hold(Address(number)), Limits, isRegular, isEnforcing: true, Now);

        for (var i = 0; i < 1_500; i++)
            Assert.Equal(WebVerdict.Passed, OpenFor(i / 10));

        Assert.Equal(WebVerdict.ServerFull, OpenFor(1_000));
        Assert.Equal(WebVerdict.Passed, OpenFor(1_001, isRegular: true));
    }

    [Fact]
    public void Nothing_is_refused_while_only_watching_but_everything_is_counted()
    {
        var visitor = _table.Hold(Address(1));
        for (var i = 0; i < 60; i++)
            _table.Open(visitor, Limits, isRegular: false, isEnforcing: false, Now);

        Assert.Equal(60, _table.OpenConnections);
        Assert.Equal(WebVerdict.TooManyConnections, _table.Open(visitor, Limits, isRegular: false, isEnforcing: false, Now));
    }

    [Fact]
    public void Only_so_many_requests_of_one_address_are_passed_on_at_the_same_time()
    {
        var visitor = _table.Hold(Address(1));

        Assert.Equal(12, Enumerable.Range(0, 100).Count(_ => visitor.TryStart(most: 12)));
        visitor.Finish();
        Assert.True(visitor.TryStart(most: 12));
        Assert.False(visitor.TryStart(most: 12));
    }

    [Fact]
    public void Address_that_keeps_getting_refused_deserves_a_ban_once()
    {
        var visitor = _table.Hold(Address(1));

        Assert.Equal(1, Enumerable.Range(0, 61).Count(_ => visitor.NoteRefusal(perMinute: 60, Now)));
        Assert.Equal(1, Enumerable.Range(0, 61).Count(_ => visitor.NoteRefusal(perMinute: 60, Now)));
    }

    [Fact]
    public void Refusals_spread_over_time_do_not_lead_to_a_ban()
    {
        var visitor = _table.Hold(Address(1));
        for (var i = 0; i < 600; i++)
        {
            Assert.False(visitor.NoteRefusal(perMinute: 60, Now));
            _time.Advance(TimeSpan.FromSeconds(1.01));
        }

        Assert.False(visitor.NoteRefusal(perMinute: 0, Now));
    }

    [Fact]
    public void Visitors_who_left_are_forgotten_and_those_with_a_connection_are_not()
    {
        var gone = _table.Hold(Address(1));
        _table.Release(gone);
        _table.Hold(Address(2));

        _time.Advance(TimeSpan.FromSeconds(100));
        _table.Sweep();
        Assert.Equal(2, _table.Count);

        _time.Advance(TimeSpan.FromSeconds(30));
        _table.Sweep();
        Assert.Equal(1, _table.Count);
        Assert.NotSame(gone, _table.Hold(Address(1)));
    }

    [Fact]
    public void Table_never_outgrows_its_capacity()
    {
        for (var i = 0; i < 100; i++)
            _table.Hold(Address(i));

        var crowd = _table.Hold(Address(1_000));
        Assert.Same(crowd, _table.Hold(Address(2_000)));
        Assert.Equal(100, _table.Count);
        _table.Release(crowd);
        Assert.Equal(WebVerdict.Passed, Open(crowd));
    }

    [Fact]
    public void Full_table_makes_room_by_dropping_who_has_been_quiet()
    {
        for (var i = 0; i < 100; i++)
            _table.Release(_table.Hold(Address(i)));
        _time.Advance(TimeSpan.FromSeconds(20));

        Assert.Equal(Address(1_000), _table.Hold(Address(1_000)).Address);
        Assert.Equal(1, _table.Count);
    }

    [Fact]
    public async Task Holding_and_sweeping_at_the_same_time_loses_nobody()
    {
        var table = new VisitorTable(_time, capacity: 1_000);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var sweeping = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                _time.Advance(TimeSpan.FromMinutes(3));
                table.Sweep();
            }
        }, TestContext.Current.CancellationToken);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 20_000; i++)
            {
                var visitor = table.Hold(Address(i % 5));
                Assert.Same(visitor, table.Hold(Address(i % 5)));
                table.Release(visitor);
                table.Release(visitor);
            }
        })));

        await stop.CancelAsync();
        await sweeping;
        _time.Advance(TimeSpan.FromMinutes(3));
        table.Sweep();
        Assert.Equal(0, table.Count);
    }

    private long Now => _time.GetTimestamp();

    private int OpenMany(Visitor visitor, int times) => Enumerable.Range(0, times).Count(_ => Open(visitor) == WebVerdict.Passed);

    private WebVerdict Open(Visitor visitor) => _table.Open(visitor, Limits, isRegular: false, isEnforcing: true, Now);

    private static ClientAddress Address(int number) => ClientAddress.FromIPv4([10, 0, (byte)(number / 256), (byte)number]);
}
