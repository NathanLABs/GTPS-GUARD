using System.Security.Cryptography;
using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Storage;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Storage;

public class SharedMemoryTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly FlowKey Player = new(Addresses.One("203.0.113.50"), 5000, 17091);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 27, 8, 0, 0, TimeSpan.Zero));
    private readonly MemoryStore _store = new();
    private readonly Server _first;
    private readonly Server _second;

    public SharedMemoryTests()
    {
        _time.Advance(TimeSpan.FromHours(1));
        _first = new Server(_time, _store);
        _second = new Server(_time, _store);
    }

    [Fact]
    public async Task Ban_on_one_server_arrives_on_the_other_with_the_time_that_is_left()
    {
        _first.Bans.Add(Addresses.Range("203.0.113.7"), "perintah ban", TimeSpan.FromMinutes(30));
        _first.Bans.Add(Addresses.Range("2001:db8::/64"), "web", TimeSpan.FromMinutes(10), isWebOnly: true);
        await _first.SyncAsync();
        _time.Advance(TimeSpan.FromMinutes(4));

        await _second.SyncAsync();

        var bans = _second.Bans.Active.OrderBy(b => b.Left).ToList();
        Assert.Equal(["2001:db8::/64", "203.0.113.7"], bans.Select(b => b.Target.ToString()));
        Assert.Equal([6, 26], bans.Select(b => b.Left.TotalMinutes));
        Assert.Equal([true, false], bans.Select(b => b.IsWebOnly));
        Assert.Equal("perintah ban", bans[1].Reason);
    }

    [Fact]
    public async Task Lifted_ban_does_not_come_back_from_the_other_server()
    {
        _first.Bans.Add(Addresses.Range("203.0.113.7"), "coba", TimeSpan.FromHours(5));
        await SyncBothAsync();
        _time.Advance(TimeSpan.FromMinutes(1));

        _second.Bans.Remove(Addresses.Range("203.0.113.7"));
        await SyncBothAsync();
        await SyncBothAsync();

        Assert.Empty(_first.Bans.Active);
        Assert.Empty(_second.Bans.Active);

        _time.Advance(TimeSpan.FromMinutes(1));
        _first.Bans.Add(Addresses.Range("203.0.113.7"), "lagi", TimeSpan.FromHours(1));
        await SyncBothAsync();
        Assert.Equal("lagi", Assert.Single(_second.Bans.Active).Reason);
    }

    [Fact]
    public async Task Repeated_offender_gets_a_longer_ban_on_the_other_server_too()
    {
        _first.Bans.Add(Addresses.Range("203.0.113.7"), "coba");
        await SyncBothAsync();
        _time.Advance(TimeSpan.FromMinutes(11));

        Assert.Equal(TimeSpan.FromHours(1), _second.Bans.Add(Addresses.Range("203.0.113.7"), "lagi").Left);
    }

    [Fact]
    public async Task Regular_player_is_still_known_after_a_restart()
    {
        _first.PlayForAMinute(Player);
        await _first.SyncAsync();

        var restarted = new Server(_time, _store);
        Assert.False(restarted.Flows.IsRegular(Player.Address));
        await restarted.SyncAsync();

        Assert.True(restarted.Flows.IsRegular(Player.Address));
    }

    [Fact]
    public async Task Player_who_stayed_away_for_more_than_a_week_is_forgotten()
    {
        _first.PlayForAMinute(Player);
        await _first.SyncAsync();
        _time.Advance(TimeSpan.FromDays(7.1));

        await _second.SyncAsync();

        Assert.False(_second.Flows.IsRegular(Player.Address));
    }

    [Fact]
    public async Task Nothing_is_written_when_nothing_changed()
    {
        Assert.Equal(0, (await _first.SyncAsync()).Written);
        _first.Bans.Add(Addresses.Range("203.0.113.7"), "coba");
        _first.PlayForAMinute(Player);
        Assert.InRange((await _first.SyncAsync()).Written, 1, 2);

        for (var i = 0; i < 5; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(15));
            _first.KeepPlaying(Player);
            Assert.Equal(0, (await _first.SyncAsync()).Written);
            Assert.Equal(0, (await _second.SyncAsync()).Written);
        }
    }

    [Fact]
    public async Task Change_that_was_overwritten_by_another_server_is_written_again()
    {
        _first.Bans.Add(Addresses.Range("203.0.113.7"), "coba", TimeSpan.FromHours(1));
        await _first.SyncAsync();
        _store.Pages.Clear();

        await _second.SyncAsync();
        await _first.SyncAsync();
        await _second.SyncAsync();

        Assert.Single(_second.Bans.Active);
    }

    [Fact]
    public async Task Damaged_page_is_ignored_and_replaced()
    {
        _first.Bans.Add(Addresses.Range("203.0.113.7"), "coba", TimeSpan.FromHours(1));
        await _first.SyncAsync();
        foreach (var name in _store.Pages.Keys)
            _store.Pages[name] = RandomNumberGenerator.GetBytes(100);

        var result = await _second.SyncAsync();
        Assert.Equal(1, result.Damaged);
        Assert.Empty(_second.Bans.Active);

        await _first.SyncAsync();
        Assert.Equal(0, (await _second.SyncAsync()).Damaged);
        Assert.Single(_second.Bans.Active);
    }

    [Fact]
    public async Task Servers_with_different_keys_do_not_see_each_other()
    {
        var stranger = new Server(_time, _store, RandomNumberGenerator.GetBytes(32));
        _first.Bans.Add(Addresses.Range("203.0.113.7"), "coba");
        await _first.SyncAsync();

        Assert.Equal(new SyncResult(0, 0), await stranger.SyncAsync());
        Assert.Empty(stranger.Bans.Active);
    }

    [Fact]
    public async Task Ban_list_from_outside_cannot_block_everyone_or_this_computer()
    {
        _first.Bans.Merge(
        [
            new BanRecord(Addresses.Range("0.0.0.0/1"), _time.GetUtcNow(), _time.GetUtcNow().AddHours(1), 0, "jahat", false, false),
            new BanRecord(Addresses.Range("127.0.0.1"), _time.GetUtcNow(), _time.GetUtcNow().AddHours(1), 0, "jahat", false, false)
        ]);
        await _first.SyncAsync();

        Assert.Empty(_first.Bans.Active);
    }

    [Fact]
    public async Task Thousands_of_entries_fit_and_arrive()
    {
        for (var i = 0; i < 8_000; i++)
            _first.Bans.Add(Addresses.Range($"10.0.{i / 256}.{i % 256}"), "kebanyakan request web", TimeSpan.FromHours(1));

        await SyncBothAsync();

        Assert.Equal(8_000, _second.Bans.Active.Count);
        Assert.All(_store.Pages.Values, page => Assert.InRange(page.Length, 1, 900_000));
    }

    private async Task SyncBothAsync()
    {
        await _first.SyncAsync();
        await _second.SyncAsync();
        await _first.SyncAsync();
    }

    private sealed class MemoryStore : IRemoteStore
    {
        public Dictionary<string, byte[]> Pages { get; } = [];

        public Task<IReadOnlyList<byte[]?>> ReadAsync(IReadOnlyList<string> names, CancellationToken cancellation) =>
            Task.FromResult<IReadOnlyList<byte[]?>>([.. names.Select(name => Pages.GetValueOrDefault(name))]);

        public Task WriteAsync(string name, byte[] value, TimeSpan lifetime, CancellationToken cancellation)
        {
            Pages[name] = value;
            return Task.CompletedTask;
        }
    }

    private sealed class Server
    {
        private readonly FakeTimeProvider _time;
        private readonly MemoryStore _store;
        private readonly SharedMemory _memory;

        public Server(FakeTimeProvider time, MemoryStore store, byte[]? key = null)
        {
            _time = time;
            _store = store;
            Bans = new BanList(() => new BanConfig(), time);
            Flows = new FlowTable(time);
            _memory = new SharedMemory(Bans, Flows, new SharedCodec(key ?? Key, "gtpsguard", CompressionKind.Brotli));
        }

        public BanList Bans { get; }

        public FlowTable Flows { get; }

        public Task<SyncResult> SyncAsync() => _memory.SyncAsync(_store, TestContext.Current.CancellationToken);

        public void PlayForAMinute(FlowKey player)
        {
            Flows.StartWatching(_time.GetTimestamp());
            for (var i = 0; i < 70; i++)
            {
                _time.Advance(TimeSpan.FromSeconds(1));
                KeepPlaying(player);
            }
        }

        public void KeepPlaying(FlowKey player)
        {
            Flows.NoteReply(player, _time.GetTimestamp());
            Flows.Sweep(_time.GetTimestamp());
        }
    }
}
