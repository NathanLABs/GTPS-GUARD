using GtpsGuard.Bans;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Bans;

public class BanListTests
{
    private static readonly AddressRange Visitor = Range("203.0.113.7");

    private readonly FakeTimeProvider _time = new();
    private readonly BanList _bans;

    public BanListTests() => _bans = new BanList(() => new BanConfig(), _time);

    [Fact]
    public void Each_new_ban_lasts_longer_up_to_a_day()
    {
        double[] minutes = [.. Enumerable.Range(0, 5).Select(_ =>
        {
            var ban = _bans.Add(Visitor, "coba");
            _time.Advance(ban.Left);
            _bans.RemoveExpired();
            return ban.Left.TotalMinutes;
        })];

        Assert.Equal([10, 60, 1440, 1440, 1440], minutes);
    }

    [Fact]
    public void Ban_for_the_web_never_weakens_a_full_ban()
    {
        _bans.Add(Visitor, "perintah ban", TimeSpan.FromHours(5));

        var ban = _bans.Add(Visitor, "web", isWebOnly: true);

        Assert.False(ban.IsWebOnly);
        Assert.Equal(TimeSpan.FromHours(5), Assert.Single(_bans.Active).Left);
    }

    [Fact]
    public void Full_ban_takes_over_from_a_ban_for_the_web()
    {
        Assert.True(_bans.Add(Visitor, "web", isWebOnly: true).IsWebOnly);

        _bans.Add(Visitor, "perintah ban");

        Assert.False(Assert.Single(_bans.Active).IsWebOnly);
    }

    [Fact]
    public void Ban_ends_by_itself()
    {
        _bans.Add(Visitor, "coba");
        _time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.Single(_bans.Active);

        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Empty(_bans.Active);
    }

    [Fact]
    public void Version_moves_only_when_the_active_bans_change()
    {
        var versions = new List<int> { _bans.Version };
        void Step(Action action)
        {
            action();
            _bans.RemoveExpired();
            versions.Add(_bans.Version);
        }

        Step(() => _bans.Add(Visitor, "coba"));
        Step(() => _time.Advance(TimeSpan.FromMinutes(9)));
        Step(() => _time.Advance(TimeSpan.FromMinutes(1)));
        Step(() => _time.Advance(TimeSpan.FromHours(30)));
        Step(() => _bans.Remove(Visitor));

        Assert.Equal([0, 1, 1, 2, 2, 2], versions);
    }

    [Fact]
    public void A_clean_day_starts_the_ladder_over()
    {
        _bans.Add(Visitor, "coba");
        _time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromHours(24));
        _bans.RemoveExpired();

        Assert.Equal(10, _bans.Add(Visitor, "coba").Left.TotalMinutes);
    }

    [Fact]
    public void Almost_a_clean_day_does_not()
    {
        _bans.Add(Visitor, "coba");
        _time.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromHours(24));
        _bans.RemoveExpired();

        Assert.Equal(60, _bans.Add(Visitor, "coba").Left.TotalMinutes);
    }

    [Fact]
    public void Repeating_a_running_ban_moves_it_to_the_next_step()
    {
        _bans.Add(Visitor, "coba");
        _time.Advance(TimeSpan.FromMinutes(4));

        Assert.Equal(60, _bans.Add(Visitor, "coba lagi").Left.TotalMinutes);
        Assert.Equal("coba lagi", Assert.Single(_bans.Active).Reason);
    }

    [Fact]
    public void A_chosen_duration_is_used_as_is()
    {
        Assert.Equal(45, _bans.Add(Visitor, "coba", TimeSpan.FromMinutes(45)).Left.TotalMinutes);
    }

    [Fact]
    public void Remaining_time_shrinks_while_the_ban_runs()
    {
        _bans.Add(Visitor, "coba");
        _time.Advance(TimeSpan.FromMinutes(3));

        Assert.Equal(7, Assert.Single(_bans.Active).Left.TotalMinutes);
    }

    [Fact]
    public void Lifting_a_ban_also_forgets_the_history()
    {
        _bans.Add(Visitor, "coba");

        Assert.True(_bans.Remove(Visitor));

        Assert.Empty(_bans.Active);
        Assert.False(_bans.Remove(Visitor));
        Assert.Equal(10, _bans.Add(Visitor, "coba").Left.TotalMinutes);
    }

    [Fact]
    public void An_ended_ban_can_no_longer_be_lifted()
    {
        _bans.Add(Visitor, "coba");
        _time.Advance(TimeSpan.FromMinutes(10));

        Assert.False(_bans.Remove(Visitor));
    }

    [Fact]
    public void Lifting_a_ban_that_ended_a_moment_ago_still_counts_as_a_change()
    {
        _bans.Add(Visitor, "coba");
        _time.Advance(TimeSpan.FromMinutes(10));
        var before = _bans.Version;

        Assert.False(_bans.Remove(Visitor));

        Assert.NotEqual(before, _bans.Version);
    }

    [Fact]
    public void Bans_that_cover_an_address_can_be_looked_up()
    {
        _bans.Add(Range("203.0.113.0/24"), "satu jaringan");
        _bans.Add(Range("198.51.100.0/24"), "jaringan lain");

        Assert.Equal("203.0.113.0/24", Assert.Single(_bans.Covering(Visitor)).Target.ToString());
        Assert.Empty(_bans.Covering(Range("192.0.2.1")));
    }

    [Fact]
    public void Full_list_gives_up_history_first_and_then_the_ban_that_ends_soonest()
    {
        var bans = new BanList(() => new BanConfig(), _time, capacity: 3);
        bans.Add(Range("192.0.2.1"), "sudah selesai", TimeSpan.FromMinutes(1));
        _time.Advance(TimeSpan.FromMinutes(2));
        bans.Add(Range("192.0.2.2"), "sebentar", TimeSpan.FromMinutes(5));
        bans.Add(Range("192.0.2.3"), "lama", TimeSpan.FromMinutes(50));

        bans.Add(Range("192.0.2.4"), "baru", TimeSpan.FromMinutes(20));
        Assert.Equal(3, bans.Active.Count);

        bans.Add(Range("192.0.2.5"), "baru", TimeSpan.FromMinutes(20));
        Assert.Equal(
            ["192.0.2.3", "192.0.2.4", "192.0.2.5"], bans.Active.Select(b => b.Target.ToString()).Order());
    }

    [Fact]
    public void Repeating_a_ban_in_a_full_list_pushes_nobody_out()
    {
        var bans = new BanList(() => new BanConfig(), _time, capacity: 2);
        bans.Add(Range("192.0.2.1"), "coba");
        bans.Add(Range("192.0.2.2"), "coba");

        bans.Add(Range("192.0.2.2"), "coba lagi");

        Assert.Equal(2, bans.Active.Count);
    }

    [Fact]
    public void Steps_come_from_the_configuration_of_that_moment()
    {
        var config = new BanConfig { Minutes = [1] };
        var bans = new BanList(() => config, _time);
        Assert.Equal(1, bans.Add(Visitor, "coba").Left.TotalMinutes);

        config = new BanConfig { Minutes = [5, 30] };

        Assert.Equal(30, bans.Add(Visitor, "coba").Left.TotalMinutes);
    }

    private static AddressRange Range(string text)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return range;
    }
}
