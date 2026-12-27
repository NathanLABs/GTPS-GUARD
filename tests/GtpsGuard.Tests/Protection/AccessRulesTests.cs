using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Protection;

public sealed class AccessRulesTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new();
    private readonly StateStore _state;
    private readonly BanList _bans;
    private readonly AccessRules _access;

    private GuardConfig _config = new()
    {
        Access = new AccessConfig { Whitelist = [Range("203.0.113.7")], Blacklist = [Range("203.0.113.0/24")] }
    };

    public AccessRulesTests()
    {
        _state = StateStore.Open(_folder.PathOf("config.state.json"), out _);
        _bans = new BanList(() => _config.Ban, _time);
        _access = new AccessRules(() => _config, _state, _bans);
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Lists_from_the_config_apply_from_the_start()
    {
        Assert.True(IsBlocked("203.0.113.8"));
        Assert.False(IsBlocked("203.0.113.7"));
        Assert.True(IsAllowed("203.0.113.7"));
    }

    [Fact]
    public void Ban_for_the_web_does_not_count_for_the_game()
    {
        _bans.Add(Range("198.51.100.1"), "web", isWebOnly: true);
        _access.Refresh();

        Assert.False(IsBlocked("198.51.100.1"));
        Assert.True(_access.Current.BlockedFromWeb.Covers(Range("198.51.100.1")));
        Assert.True(_access.Current.BlockedFromWeb.Covers(Range("203.0.113.8")));
        Assert.False(_access.Current.BlockedFromWeb.Covers(Range("203.0.113.7")));
    }

    [Fact]
    public void Ban_applies_until_it_runs_out()
    {
        _bans.Add(Range("198.51.100.1"), "coba");
        _access.Refresh();
        Assert.True(IsBlocked("198.51.100.1"));

        _time.Advance(TimeSpan.FromMinutes(10));
        _access.Refresh();

        Assert.False(IsBlocked("198.51.100.1"));
        Assert.True(IsBlocked("203.0.113.8"));
    }

    [Fact]
    public void Address_allowed_by_command_wins_over_every_block()
    {
        _bans.Add(Range("203.0.113.9"), "coba");
        _state.Change(s => s with { Whitelist = [Range("203.0.113.9")] });
        _access.Refresh();

        Assert.False(IsBlocked("203.0.113.9"));
        Assert.True(IsAllowed("203.0.113.9"));
        Assert.True(IsAllowed("203.0.113.7"));
    }

    [Fact]
    public void Reloaded_lists_replace_the_old_ones()
    {
        _config = new GuardConfig { Access = new AccessConfig { Blacklist = [Range("192.0.2.1")] } };
        _access.Refresh();

        Assert.False(IsBlocked("203.0.113.8"));
        Assert.False(IsAllowed("203.0.113.7"));
        Assert.True(IsBlocked("192.0.2.1"));
    }

    [Fact]
    public void Nothing_is_rebuilt_while_nothing_changes()
    {
        var before = _access.Current;

        _time.Advance(TimeSpan.FromHours(1));
        _access.Refresh();

        Assert.Same(before, _access.Current);
    }

    private bool IsBlocked(string address) => _access.Current.Blocked.Contains(Range(address).First);

    private bool IsAllowed(string address) => _access.Current.Allowed.Contains(Range(address).First);

    private static AddressRange Range(string text)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return range;
    }
}
