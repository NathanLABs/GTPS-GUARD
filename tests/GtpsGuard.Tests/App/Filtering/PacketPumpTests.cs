using System.ComponentModel;
using GtpsGuard.Filtering;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.App.Filtering;

public class PacketPumpTests
{
    private static readonly byte[] Newcomer = Packets.Udp("203.0.113.1", 5000, EnetPackets.Connect());
    private static readonly byte[] Empty = Packets.Udp("203.0.113.2", 5000, []);
    private static readonly byte[] Unclear = new byte[24];

    private readonly FakeTimeProvider _time = new();
    private readonly FakePort _port = new();
    private readonly UdpFilterHost _host;

    static PacketPumpTests()
    {
        Unclear[0] = 0x45;
        Unclear[3] = 24;
        Unclear[9] = 1;
    }

    public PacketPumpTests()
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        _host = new UdpFilterHost(_time);
    }

    [Fact]
    public void Only_packets_worth_keeping_are_sent_on_with_their_own_address()
    {
        _port.Deliver(Empty, Newcomer, Empty, Unclear);

        RunToEnd(isEnforcing: true);

        var sent = Assert.Single(_port.Sent);
        Assert.Equal([.. Newcomer, .. Unclear], sent.Packets);
        Assert.Equal([1u, 3u], sent.Interfaces);
    }

    [Fact]
    public void Nothing_is_sent_when_every_packet_is_dropped()
    {
        _port.Deliver(Empty, Empty, Empty);

        RunToEnd(isEnforcing: true);

        Assert.Empty(_port.Sent);
        Assert.Equal(3, _host.Filter.ReadCounts().Dropped);
    }

    [Fact]
    public void Watching_counts_what_would_be_dropped_but_never_sends()
    {
        _port.Deliver(Empty, Newcomer);

        RunToEnd(isEnforcing: false);

        Assert.Empty(_port.Sent);
        Assert.Equal(1, _host.Filter.ReadCounts().Dropped);
        Assert.Equal(2, _host.Filter.ReadCounts().Seen);
    }

    [Fact]
    public void Batch_with_broken_borders_goes_on_untouched()
    {
        byte[] broken = [.. Empty, 1, 2, 3];
        _port.Deliver(broken, Empty);

        RunToEnd(isEnforcing: true);

        Assert.Equal([.. broken, .. Empty], Assert.Single(_port.Sent).Packets);
    }

    [Fact]
    public void Short_hiccups_while_reading_are_tried_again_at_once()
    {
        for (var i = 0; i < 50; i++)
            _port.Fail(new Win32Exception(1450));
        _port.Deliver(Unclear);
        for (var i = 0; i < 99; i++)
            _port.Fail(new Win32Exception(1450));
        _port.Deliver(Unclear);

        RunToEnd(isEnforcing: true);

        Assert.Equal(2, _port.Sent.Count);
    }

    [Fact]
    public void Reading_that_keeps_failing_gives_up()
    {
        for (var i = 0; i < 101; i++)
            _port.Fail(new Win32Exception(1450));

        Assert.Throws<Win32Exception>(() => RunToEnd(isEnforcing: true));
    }

    [Fact]
    public void Failed_send_is_counted_and_never_repeated()
    {
        _port.OnSend = () => false;
        for (var i = 0; i < 5; i++)
            _port.Deliver(Unclear);

        RunToEnd(isEnforcing: true);

        Assert.Equal(5, _port.Sent.Count);
        Assert.Equal(5, _host.SendFailures);
    }

    [Fact]
    public void Now_and_then_a_failed_send_is_no_reason_to_give_up()
    {
        var sent = 0;
        _port.OnSend = () => ++sent % 100 == 0;
        for (var i = 0; i < 250; i++)
            _port.Deliver(Unclear);

        RunToEnd(isEnforcing: true);

        Assert.Equal(250, _port.Sent.Count);
    }

    [Fact]
    public void Clock_moves_on_with_every_batch()
    {
        _port.OnSend = () =>
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            return true;
        };
        _port.Deliver(Newcomer);
        _port.Deliver(Newcomer);

        RunToEnd(isEnforcing: true);

        Assert.Equal(2, _port.Sent.Count);
    }

    [Fact]
    public void Sending_that_keeps_failing_gives_up()
    {
        _port.OnSend = () => false;
        for (var i = 0; i < 101; i++)
            _port.Deliver(Unclear);

        Assert.Throws<IOException>(() => RunToEnd(isEnforcing: true));
    }

    [Fact]
    public void Longest_wait_in_the_driver_queue_is_reported_once()
    {
        var now = _time.GetTimestamp();
        _port.Deliver(now - _time.TimestampFrequency / 100, Unclear);
        _port.Deliver(now - _time.TimestampFrequency / 2, Unclear);
        _port.Deliver(now, Unclear);

        RunToEnd(isEnforcing: true);

        Assert.Equal(TimeSpan.FromMilliseconds(500), _host.TakeLongestDelay());
        Assert.Equal(TimeSpan.Zero, _host.TakeLongestDelay());
    }

    [Fact]
    public void Closed_port_ends_the_loop_quietly()
    {
        _port.Dispose();

        RunToEnd(isEnforcing: true);
    }

    [Fact]
    public async Task Time_away_from_the_port_is_only_counted_while_not_waiting_for_packets()
    {
        using var isSending = new ManualResetEventSlim();
        using var mayGoOn = new ManualResetEventSlim();
        _port.OnSend = () =>
        {
            isSending.Set();
            mayGoOn.Wait(TimeSpan.FromSeconds(20));
            return true;
        };
        var pump = NewPump(isEnforcing: true);
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(TimeSpan.FromSeconds(3), pump.TimeAway);

        var running = Task.Run(pump.Run, TestContext.Current.CancellationToken);
        await Until(() => pump.TimeAway == TimeSpan.Zero);
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(TimeSpan.Zero, pump.TimeAway);

        _port.Deliver(Newcomer);
        Assert.True(isSending.Wait(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.FromSeconds(2), pump.TimeAway);

        mayGoOn.Set();
        await Until(() => pump.TimeAway == TimeSpan.Zero);
        _port.StopReceiving();
        await running;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Kondisi tidak tercapai dalam 20 detik.");
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    private void RunToEnd(bool isEnforcing)
    {
        if (!_port.IsStopped)
            _port.StopReceiving();

        NewPump(isEnforcing).Run();
    }

    private PacketPump NewPump(bool isEnforcing) => new(_port, _host, isEnforcing, _time);
}
