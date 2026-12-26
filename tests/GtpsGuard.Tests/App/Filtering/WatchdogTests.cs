using GtpsGuard.Filtering;

namespace GtpsGuard.Tests.App.Filtering;

public class WatchdogTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(200);

    private readonly FakePort _port = new();
    private volatile bool _isStuck;
    private TimeSpan _timeAway;
    private int _rescues;
    private int _kills;

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task Healthy_loop_is_left_alone(int busyMilliseconds)
    {
        _timeAway = TimeSpan.FromMilliseconds(busyMilliseconds);
        using var watchdog = Start();

        await Task.Delay(Patience * 3, TestContext.Current.CancellationToken);

        Assert.False(_port.IsStopped);
        Assert.Equal(0, _rescues);
    }

    [Fact]
    public async Task Stuck_loop_loses_its_port_so_players_can_go_on()
    {
        using var watchdog = Start();

        _isStuck = true;
        await Until(() => _rescues == 1);

        Assert.True(_port.IsStopped);
        Assert.True(_port.IsReleased);
        Assert.Equal(0, _kills);
    }

    [Fact]
    public async Task Port_that_cannot_be_closed_ends_the_program()
    {
        _port.RefusesToClose = true;
        using var watchdog = Start();

        _isStuck = true;
        await Until(() => _kills == 1);

        Assert.True(_port.IsStopped);
    }

    [Fact]
    public async Task Port_that_was_closed_normally_needs_no_rescue()
    {
        using var watchdog = Start();
        _port.Dispose();

        _isStuck = true;
        await Task.Delay(Patience * 3, TestContext.Current.CancellationToken);

        Assert.Equal(0, _rescues);
    }

    [Fact]
    public async Task Watching_ends_with_the_session()
    {
        Start().Dispose();

        _isStuck = true;
        await Task.Delay(Patience * 3, TestContext.Current.CancellationToken);

        Assert.False(_port.IsStopped);
    }

    private Watchdog Start() => new(
        _port,
        () => _isStuck ? TimeSpan.FromSeconds(5) : _timeAway,
        onRescued: () => Interlocked.Increment(ref _rescues),
        kill: () => Interlocked.Increment(ref _kills),
        Patience);

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Kondisi tidak tercapai dalam 20 detik.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
