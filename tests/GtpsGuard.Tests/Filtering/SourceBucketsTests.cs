using GtpsGuard.Filtering;
using GtpsGuard.Net;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Filtering;

public class SourceBucketsTests
{
    private static readonly SourceLimits Limits = new(
        PacketsPerSecond: 100, BytesPerSecond: 50_000, ConnectionsPerSecond: 5);

    private readonly FakeTimeProvider _time = new();
    private readonly SourceBuckets _buckets;

    public SourceBucketsTests()
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        _buckets = new SourceBuckets(_time);
    }

    [Fact]
    public void Short_burst_passes_and_the_rest_has_to_wait()
    {
        Assert.Equal(200, CountPassed("192.0.2.1", attempts: 500));

        _time.Advance(TimeSpan.FromMilliseconds(100));

        Assert.Equal(10, CountPassed("192.0.2.1", attempts: 500));
    }

    [Fact]
    public void Traffic_right_at_the_limit_is_never_refused()
    {
        for (var i = 0; i < 100 * 120; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(10));
            Assert.True(TryTake("192.0.2.1"), $"paket ke-{i}");
        }
    }

    [Fact]
    public void Silence_does_not_save_up_more_than_one_burst()
    {
        CountPassed("192.0.2.1", attempts: 500);
        _time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(200, CountPassed("192.0.2.1", attempts: 500));
    }

    [Fact]
    public void One_noisy_address_does_not_use_up_the_share_of_another()
    {
        CountPassed("192.0.2.1", attempts: 5_000);

        Assert.True(TryTake("192.0.2.2"));
    }

    [Fact]
    public void Large_packets_run_into_the_byte_limit_first()
    {
        Assert.Equal(100, CountPassed("192.0.2.1", attempts: 500, bytes: 1_000));
        Assert.False(TryTake("192.0.2.1", bytes: 1_000));

        _time.Advance(TimeSpan.FromMilliseconds(20));

        Assert.True(TryTake("192.0.2.1", bytes: 1_000));
    }

    [Fact]
    public void New_connections_have_their_own_smaller_share()
    {
        var connections = Enumerable.Range(0, 50).Count(_ => TryTake("192.0.2.1", isNewConnection: true));

        Assert.Equal(10, connections);
        Assert.True(TryTake("192.0.2.1"));
    }

    [Fact]
    public void Refused_packets_cost_nothing()
    {
        CountPassed("192.0.2.1", attempts: 100_000);
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(100, CountPassed("192.0.2.1", attempts: 500));
    }

    [Fact]
    public void Changed_limits_apply_at_once()
    {
        CountPassed("192.0.2.1", attempts: 500);
        _time.Advance(TimeSpan.FromSeconds(1));

        var stricter = Limits with { PacketsPerSecond = 20 };
        var passed = Enumerable.Range(0, 500).Count(_ => TryTake("192.0.2.1", limits: stricter));

        Assert.Equal(20, passed);
    }

    [Fact]
    public void Flood_of_made_up_addresses_needs_no_extra_memory()
    {
        var limits = Limits;
        var now = _time.GetTimestamp();
        _buckets.TryTake(new ClientAddress(1), 60, isNewConnection: false, now, limits);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 300_000; i++)
            _buckets.TryTake(new ClientAddress((UInt128)i * 7_919), 60, isNewConnection: false, now, limits);

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void Address_pushed_out_by_a_flood_starts_over_with_a_full_share()
    {
        var buckets = new SourceBuckets(_time, capacity: 8);
        for (var i = 0; i < 200; i++)
            buckets.TryTake(Address("192.0.2.1"), 60, isNewConnection: false, _time.GetTimestamp(), Limits);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        for (var i = 10; i < 18; i++)
            buckets.TryTake(Address($"192.0.2.{i}"), 60, isNewConnection: false, _time.GetTimestamp(), Limits);

        Assert.True(buckets.TryTake(Address("192.0.2.1"), 60, isNewConnection: false, _time.GetTimestamp(), Limits));
    }

    [Fact]
    public void Address_that_keeps_sending_is_not_pushed_out_by_quiet_ones()
    {
        var buckets = new SourceBuckets(_time, capacity: 8);
        var passed = 0;
        for (var i = 0; i < 1_000; i++)
        {
            if (buckets.TryTake(Address("192.0.2.1"), 60, isNewConnection: false, _time.GetTimestamp(), Limits))
                passed++;
            _time.Advance(TimeSpan.FromMicroseconds(10));
            buckets.TryTake(new ClientAddress((UInt128)i + 50), 60, isNewConnection: false, _time.GetTimestamp(), Limits);
        }

        Assert.Equal(201, passed, tolerance: 1.0);
    }

    [Fact]
    public void Most_refused_addresses_are_listed_once()
    {
        CountPassed("192.0.2.1", attempts: 1_200);
        CountPassed("192.0.2.2", attempts: 5_200);
        CountPassed("192.0.2.3", attempts: 10);
        CountPassed("192.0.2.4", attempts: 201);

        var top = _buckets.TakeMostRefused(2);

        Assert.Equal([("192.0.2.2", 5_000L), ("192.0.2.1", 1_000L)], top.Select(t => (t.Address.ToString(), t.Packets)));
        Assert.Empty(_buckets.TakeMostRefused(2));
    }

    private int CountPassed(string address, int attempts, int bytes = 60) =>
        Enumerable.Range(0, attempts).Count(_ => TryTake(address, bytes));

    private bool TryTake(string address, int bytes = 60, bool isNewConnection = false, SourceLimits? limits = null) =>
        _buckets.TryTake(Address(address), bytes, isNewConnection, _time.GetTimestamp(), limits ?? Limits);

    private static ClientAddress Address(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));
        return address;
    }
}
