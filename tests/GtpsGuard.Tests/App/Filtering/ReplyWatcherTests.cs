using System.ComponentModel;
using GtpsGuard.Filtering;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.App.Filtering;

public class ReplyWatcherTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly FakePort _port = new();
    private readonly FlowTable _flows;

    public ReplyWatcherTests()
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        _flows = new FlowTable(_time);
    }

    [Fact]
    public void Everyone_the_game_server_replies_to_becomes_known()
    {
        _port.Deliver(_time.GetTimestamp(), Reply("203.0.113.1", 5000), Reply("203.0.113.2", 6000), Reply("2001:db8::7", 7000));

        RunToEnd();

        Assert.NotNull(_flows.Find(Key("203.0.113.1", 5000)));
        Assert.NotNull(_flows.Find(Key("203.0.113.2", 6000)));
        Assert.NotNull(_flows.Find(Key("2001:db8::7", 7000)));
    }

    [Fact]
    public void Traffic_of_other_programs_is_ignored()
    {
        _port.Deliver(
            _time.GetTimestamp(),
            Packets.Udp("198.51.100.1", 53, new byte[20], to: "203.0.113.1", toPort: 5000),
            new byte[24]);

        RunToEnd();

        Assert.Null(_flows.Find(new FlowKey(Address("203.0.113.1"), 5000, 53)));
    }

    [Fact]
    public async Task Knowledge_is_only_trusted_while_someone_is_watching()
    {
        var running = Task.Run(Watcher().Run, TestContext.Current.CancellationToken);
        await Until(() => _flows.Players is not null);
        _time.Advance(TimeSpan.FromSeconds(11));
        _flows.Sweep(_time.GetTimestamp());
        _port.Deliver(_time.GetTimestamp(), Reply("203.0.113.1", 5000));
        await Until(() => _flows.IsReliable(_time.GetTimestamp()));

        _port.StopReceiving();
        await running;

        Assert.False(_flows.IsReliable(_time.GetTimestamp()));
    }

    [Fact]
    public async Task Falling_behind_is_noticed()
    {
        var running = Task.Run(Watcher().Run, TestContext.Current.CancellationToken);
        await Until(() => _flows.Players is not null);
        _time.Advance(TimeSpan.FromSeconds(11));
        _flows.Sweep(_time.GetTimestamp());
        var old = _time.GetTimestamp() - _time.TimestampFrequency / 2;

        _port.Deliver(_time.GetTimestamp(), Reply("203.0.113.1", 5000));
        await Until(() => _flows.IsReliable(_time.GetTimestamp()));
        _port.Deliver(old, Reply("203.0.113.1", 5000));
        await Until(() => !_flows.IsReliable(_time.GetTimestamp()));
        _port.Deliver(_time.GetTimestamp(), Reply("203.0.113.1", 5000));
        await Until(() => _flows.IsReliable(_time.GetTimestamp()));

        _port.StopReceiving();
        await running;
    }

    [Fact]
    public void Short_hiccups_do_not_end_the_watch()
    {
        for (var i = 0; i < 99; i++)
            _port.Fail(new Win32Exception(1450));
        _port.Deliver(_time.GetTimestamp(), Reply("203.0.113.1", 5000));

        RunToEnd();

        Assert.NotNull(_flows.Find(Key("203.0.113.1", 5000)));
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

    private void RunToEnd()
    {
        _port.StopReceiving();
        Watcher().Run();
    }

    private ReplyWatcher Watcher() => new(_port, _flows, [17091], _time);

    private static byte[] Reply(string player, int port) =>
        Packets.Udp(player.Contains(':') ? "2001:db8::1" : "198.51.100.1", 17091, new byte[20], to: player, toPort: port);

    private static FlowKey Key(string address, ushort port) => new(Address(address), port, 17091);

    private static ClientAddress Address(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));
        return address;
    }
}
