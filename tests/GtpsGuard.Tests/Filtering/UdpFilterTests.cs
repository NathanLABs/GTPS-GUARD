using System.Net;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Net;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Filtering;

public class UdpFilterTests
{
    private const string Player = "203.0.113.7";

    private static readonly GuardConfig Config = new() { Game = new GameConfig { Slots = 100 } };

    private readonly FakeTimeProvider _time = new();
    private readonly FlowTable _flows;
    private readonly UdpFilter _filter;

    public UdpFilterTests()
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        _flows = new FlowTable(_time);
        _filter = new UdpFilter(_flows, _time) { Rules = FilterRules.From(Config, AddressSet.Empty, AddressSet.Empty) };
        _flows.StartWatching(_time.GetTimestamp());
        _time.Advance(TimeSpan.FromSeconds(11));
        KeepServerBusy();
    }

    [Fact]
    public void Connected_player_passes()
    {
        Join(Player);

        Assert.All(Enumerable.Range(0, 150), _ => Assert.Equal(Verdict.Player, Send(Player, EnetPackets.Data())));
    }

    [Fact]
    public void New_player_can_connect()
    {
        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect()));
        Assert.Equal(Verdict.Newcomer, Send("2001:db8::7", EnetPackets.Connect(isNewHeader: true)));
    }

    [Fact]
    public void Stranger_that_never_asked_to_connect_is_dropped()
    {
        Assert.Equal(Verdict.NotAPlayer, Send(Player, EnetPackets.Data()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4097)]
    [InlineData(20_000)]
    public void Impossible_sizes_are_dropped_even_from_a_player(int length)
    {
        Join(Player);

        Assert.Equal(Verdict.BadSize, Send(Player, new byte[length]));
    }

    [Fact]
    public void Largest_enet_packet_still_passes()
    {
        Join(Player);

        Assert.Equal(Verdict.Player, Send(Player, EnetPackets.Data(length: 4096)));
    }

    [Fact]
    public void Packets_that_cannot_be_understood_pass()
    {
        var address = IPAddress.Parse(Player);
        var tcp = Packets.IPv4(address, address, new byte[40], protocol: 6);
        var fragment = Packets.IPv4(address, address, new byte[40], fragment: 0x00B9);

        Assert.Equal(Verdict.Unsure, Decide(tcp));
        Assert.Equal(Verdict.Unsure, Decide(fragment));
        Assert.Equal(Verdict.Unsure, Decide([]));
        Assert.Equal(Verdict.Unsure, Decide([1, 2, 3]));
    }

    [Fact]
    public void Error_inside_the_filter_lets_the_packet_pass()
    {
        _filter.Rules = null!;

        Assert.Equal(Verdict.Unsure, Send(Player, EnetPackets.Data()));
        Assert.NotNull(_filter.LastError);
        Assert.Equal(0, _filter.Removed);
    }

    [Fact]
    public void Blocked_address_is_dropped_even_while_playing()
    {
        Join(Player);
        _filter.Rules = FilterRules.From(Config, AddressSet.Empty, Set("203.0.113.0/24"));

        Assert.Equal(Verdict.Blocked, Send(Player, EnetPackets.Data()));
        Assert.Equal(Verdict.Blocked, Send(Player, EnetPackets.Connect()));
        Assert.Equal(Verdict.Newcomer, Send("203.0.114.7", EnetPackets.Connect()));
    }

    [Fact]
    public void Allowed_address_wins_over_a_blocked_network_and_has_no_packet_limit()
    {
        Join(Player);
        _filter.Rules = FilterRules.From(Config, Set(Player), Set("203.0.113.0/24"));

        Assert.All(Enumerable.Range(0, 10_000), _ => Assert.Equal(Verdict.Player, Send(Player, EnetPackets.Data())));
    }

    [Fact]
    public void Someone_pretending_to_be_an_allowed_address_gets_no_free_pass()
    {
        _filter.Rules = FilterRules.From(Config, Set(Player), AddressSet.Empty);

        Assert.Equal(Verdict.NotAPlayer, Send(Player, EnetPackets.Data()));
        Assert.Equal(Verdict.BadSize, Send(Player, []));
    }

    [Fact]
    public void Flood_from_one_player_is_cut_to_the_limit_of_its_address()
    {
        Join(Player);
        _time.Advance(TimeSpan.FromSeconds(3));

        var passed = Enumerable.Range(0, 20_000).Count(_ => Send(Player, EnetPackets.Data()) == Verdict.Player);

        // 200 jatah sendiri + 2 detik x 2000 jatah satu ip
        Assert.Equal(4_200, passed);
        Assert.Equal(Verdict.TooFast, Send(Player, EnetPackets.Data()));
    }

    [Fact]
    public void Noisy_neighbour_on_the_same_address_does_not_hurt_a_normal_player()
    {
        Join(Player, port: 5000);
        Join(Player, port: 6000);

        for (var i = 0; i < 1_000; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(20));
            for (var j = 0; j < 100; j++)
                Send(Player, EnetPackets.Data(), port: 6000);

            Assert.Equal(Verdict.Player, Send(Player, EnetPackets.Data(), port: 5000));
        }
    }

    [Fact]
    public void Sender_that_was_only_answered_once_gets_very_little()
    {
        Send(Player, EnetPackets.Connect());
        Reply(Player);

        Assert.Equal(40, Enumerable.Range(0, 5_000).Count(_ => Send(Player, EnetPackets.Data()) == Verdict.Player));
    }

    [Fact]
    public void Share_of_a_sender_that_was_only_answered_once_refills_slowly()
    {
        Send(Player, EnetPackets.Connect());
        Reply(Player);
        for (var i = 0; i < 500; i++)
            Send(Player, EnetPackets.Data());

        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(20, Enumerable.Range(0, 500).Count(_ => Send(Player, EnetPackets.Data()) == Verdict.Player));
    }

    [Theory]
    [InlineData("203.0.113.7", false)]
    [InlineData("2001:db8::", true)]
    public void One_address_or_ipv6_network_may_only_ask_for_so_many_connections_at_once(string address, bool isNetwork)
    {
        _filter.Rules = FilterRules.From(
            new GuardConfig { Game = new GameConfig { Slots = 1_000 } }, AddressSet.Empty, AddressSet.Empty);

        var passed = Enumerable.Range(1, 90).Count(i => Verdict.Newcomer == (isNetwork
            ? Send($"{address}{i:x}", EnetPackets.Connect())
            : Send(address, EnetPackets.Connect(), port: 5000 + i)));

        Assert.Equal(20, passed);
    }

    [Fact]
    public void Copy_of_a_connection_request_that_follows_at_once_is_dropped()
    {
        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect()));
        _time.Advance(TimeSpan.FromMilliseconds(100));

        Assert.Equal(Verdict.MustRetry, Send(Player, EnetPackets.Connect()));
    }

    [Fact]
    public void Requests_in_the_name_of_an_allowed_address_cannot_fill_the_server_either()
    {
        _filter.Rules = FilterRules.From(Config, Set(Player), AddressSet.Empty);

        Assert.Equal(25, Enumerable.Range(5_000, 5_000)
            .Count(port => Send(Player, EnetPackets.Connect(), port) == Verdict.Newcomer));
    }

    [Fact]
    public void Allowed_address_has_no_packet_limit_while_the_filter_is_learning()
    {
        _flows.StopWatching();
        _filter.Rules = FilterRules.From(Config, Set(Player), AddressSet.Empty);

        Assert.All(Enumerable.Range(0, 10_000), _ => Assert.Equal(Verdict.Unsure, Send(Player, EnetPackets.Data())));
    }

    [Fact]
    public void Repeated_connection_request_costs_the_server_nothing_extra()
    {
        Send(Player, EnetPackets.Connect());
        Reply(Player);
        _time.Advance(TimeSpan.FromSeconds(0.5));

        Assert.Equal(Verdict.MustRetry, Send(Player, EnetPackets.Connect()));
    }

    [Fact]
    public void Player_may_reconnect_from_the_same_port_a_few_times()
    {
        Join(Player);

        Assert.Equal(3, Enumerable.Range(0, 50).Count(_ => Send(Player, EnetPackets.Connect()) == Verdict.Newcomer));

        for (var i = 0; i < 4; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(Verdict.MustRetry, Send(Player, EnetPackets.Connect()));
        }

        _time.Advance(TimeSpan.FromSeconds(1.1));
        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect()));
    }

    [Fact]
    public void One_address_cannot_hold_many_half_open_connections()
    {
        var passed = 0;
        for (var port = 5000; port < 5100; port++)
        {
            if (Send(Player, EnetPackets.Connect(), port) != Verdict.Newcomer)
                continue;

            passed++;
            Reply(Player, port);
        }

        Assert.Equal(10, passed);
    }

    [Fact]
    public void One_address_cannot_take_all_connections_even_when_it_answers()
    {
        for (var port = 5000; port < 5100; port++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(30));
            Join(Player, port);
        }

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(30, _flows.UsageOf(Address(Player))!.Connections);
        Assert.Equal(Verdict.TooManyConnections, Send(Player, EnetPackets.Connect(), port: 7000));
        Assert.Equal(Verdict.Newcomer, Send("203.0.113.8", EnetPackets.Connect()));
    }

    [Fact]
    public void Allowed_address_may_carry_all_players_of_a_proxy()
    {
        _filter.Rules = FilterRules.From(Config, Set(Player), AddressSet.Empty);
        for (var port = 5000; port < 5200; port++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(10));
            Join(Player, port);
        }

        Assert.Equal(200, _flows.UsageOf(Address(Player))!.Connections);
    }

    [Fact]
    public void Reconnecting_from_the_same_ports_does_not_get_around_the_limit_per_address()
    {
        for (var port = 5000; port < 5030; port++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(120));
            Join(Player, port);
        }

        var passed = 0;
        for (var second = 0; second < 600; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            for (var port = 5000; port < 5030; port++)
            {
                Reply(Player, port);
                if (Send(Player, EnetPackets.Connect(), port) == Verdict.Newcomer)
                    passed++;
            }

            KeepServerBusy();
        }

        // sekali jatah 30, lalu satu per menit
        Assert.InRange(passed, 30, 41);
    }

    [Fact]
    public void Burst_of_requests_is_stopped_before_the_server_has_answered_a_single_one()
    {
        var first = Enumerable.Range(0, 5_000).Count(i => Send(Nobody(i), EnetPackets.Connect()) == Verdict.Newcomer);
        _time.Advance(TimeSpan.FromSeconds(0.5));
        var second = Enumerable.Range(0, 5_000).Count(i => Send(Nobody(i), EnetPackets.Connect()) == Verdict.Newcomer);

        // yang kedua: 10 jatah tenang, 25 jatah mengulang, 10 yang tadi sudah lewat
        // bisa kurang satu dua kalau ada alamat yang kegusur dari ConnectMemory
        Assert.Equal(10, first);
        Assert.InRange(second, 40, 45);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Known_address_is_not_locked_out_by_ten_fake_requests_in_its_name(bool isAllowed)
    {
        if (isAllowed)
            _filter.Rules = FilterRules.From(Config, Set(Player), AddressSet.Empty);
        else
            PlayForAMinute(Player);

        for (var port = 6000; port < 6010; port++)
            Reply(Player, port);

        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect(), port: 7000));
        for (var port = 6010; port < 6030; port++)
            Reply(Player, port);
        Assert.Equal(Verdict.TooManyConnections, Send(Player, EnetPackets.Connect(), port: 7001));
    }

    [Fact]
    public void Known_address_on_a_small_server_is_not_held_to_less_than_a_stranger()
    {
        _filter.Rules = FilterRules.From(
            new GuardConfig { Game = new GameConfig { Slots = 20 } }, Set(Player), AddressSet.Empty);
        for (var port = 6000; port < 6009; port++)
            Reply(Player, port);

        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect(), port: 7000));
    }

    [Fact]
    public void Requests_the_server_never_answers_do_not_use_up_the_share_of_others()
    {
        // 1.500 per detik dari 3.000 pengirim yang sama, servernya gak pernah jawab
        void KeepAsking(double seconds)
        {
            for (var i = 0; i < seconds * 1_500; i++)
            {
                Send(Nobody(i % 3_000), EnetPackets.Connect());
                _time.Advance(TimeSpan.FromSeconds(1 / 1_500.0));
                if (i % 750 == 0)
                    KeepServerBusy();
            }
        }

        KeepAsking(10);

        for (var i = 0; i < 20; i++)
        {
            KeepAsking(0.1);
            Assert.Equal(Verdict.Newcomer, Send(Nobody(10_000 + i), EnetPackets.Connect()));
        }
    }

    [Fact]
    public void Newcomers_have_to_ask_twice_once_many_connections_hang_half_open()
    {
        OpenHalfway(10);

        Assert.Equal(Verdict.MustRetry, Send(Player, EnetPackets.Connect()));
        _time.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(Verdict.MustRetry, Send(Player, EnetPackets.Connect()));
        _time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect()));
    }

    [Fact]
    public void Newcomers_are_let_in_one_by_one_when_half_of_the_slots_is_gone()
    {
        OpenHalfway(50);
        for (var i = 1_000; i < 1_100; i++)
            Assert.Equal(Verdict.MustRetry, Send(Nobody(i), EnetPackets.Connect()));

        _time.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal(2, Enumerable.Range(1_000, 100).Count(i => Send(Nobody(i), EnetPackets.Connect()) == Verdict.Newcomer));

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, Enumerable.Range(1_050, 50).Count(i => Send(Nobody(i), EnetPackets.Connect()) == Verdict.Newcomer));
    }

    [Fact]
    public void Last_slots_are_kept_for_people_who_played_before()
    {
        PlayForAMinute(Player);
        OpenHalfway(88);

        Send("203.0.113.99", EnetPackets.Connect());
        _time.Advance(TimeSpan.FromMilliseconds(500));

        Assert.Equal(Verdict.ServerBusy, Send("203.0.113.99", EnetPackets.Connect()));
        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect(), port: 9000));
    }

    [Fact]
    public void Limits_hold_while_the_server_is_silent_for_a_few_seconds()
    {
        OpenHalfway(90);
        for (var second = 0; second < 8; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _flows.Sweep(_time.GetTimestamp());
        }

        Send(Player, EnetPackets.Connect());
        _time.Advance(TimeSpan.FromMilliseconds(500));

        Assert.Equal(Verdict.ServerBusy, Send(Player, EnetPackets.Connect()));
    }

    [Fact]
    public void Slots_setting_that_is_too_small_locks_nobody_out()
    {
        for (var i = 0; i < 300; i++)
        {
            Reply(Nobody(i));
            Reply(Nobody(i));
        }

        OpenHalfway(12, firstNumber: 1_000);
        Send(Player, EnetPackets.Connect());
        _time.Advance(TimeSpan.FromMilliseconds(500));

        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect()));
    }

    [Fact]
    public void Full_server_without_an_attack_turns_nobody_away()
    {
        for (var i = 0; i < 99; i++)
        {
            Reply(Nobody(i));
            Reply(Nobody(i));
        }

        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect()));
    }

    [Fact]
    public void Requests_while_the_server_is_down_do_not_use_up_the_share_of_an_address()
    {
        for (var port = 5000; port < 5020; port++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(50));
            Join(Player, port);
        }

        for (var second = 0; second < 20; second++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            _flows.Sweep(_time.GetTimestamp());
            for (var port = 5000; port < 5020; port++)
                Send(Player, EnetPackets.Connect(), port);
        }

        _time.Advance(TimeSpan.FromSeconds(5));
        KeepServerBusy();

        Assert.All(Enumerable.Range(5000, 20), port => Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect(), port)));
    }

    [Fact]
    public void Another_game_port_does_not_suffer_from_an_attack_on_the_first()
    {
        OpenHalfway(90);

        Assert.Equal(Verdict.Newcomer, Decide(Packets.Udp(Player, 5000, EnetPackets.Connect(), toPort: 17092)));
    }

    [Fact]
    public void Nobody_is_called_a_stranger_while_the_filter_is_still_learning()
    {
        _flows.StopWatching();

        Assert.Equal(Verdict.Unsure, Send(Player, EnetPackets.Data()));
        Assert.Equal(4_000, 1 + Enumerable.Range(0, 20_000).Count(_ => Send(Player, EnetPackets.Data()) == Verdict.Unsure));
    }

    [Fact]
    public void Connection_flood_is_slowed_down_even_while_the_filter_is_still_learning()
    {
        _flows.StopWatching();

        var passed = Enumerable.Range(0, 5_000).Count(i => Send(Nobody(i), EnetPackets.Connect()) == Verdict.Newcomer);

        Assert.Equal(10, passed);
        _time.Advance(TimeSpan.FromSeconds(0.5));
        Assert.Equal(Verdict.Newcomer, Send(Nobody(4_999), EnetPackets.Connect()));
    }

    [Fact]
    public void Counts_that_cannot_be_trusted_hold_nobody_back()
    {
        OpenHalfway(80);
        for (var port = 5000; port < 5010; port++)
            Reply(Player, port);
        Assert.Equal(Verdict.TooManyConnections, Send(Player, EnetPackets.Connect(), port: 7000));
        Assert.Equal(Verdict.MustRetry, Send("203.0.113.8", EnetPackets.Connect()));

        _flows.StopWatching();

        Assert.Equal(Verdict.Newcomer, Send(Player, EnetPackets.Connect(), port: 7001));
        Assert.Equal(Verdict.Newcomer, Send("203.0.113.9", EnetPackets.Connect()));
    }

    [Fact]
    public void Player_that_just_logged_in_is_not_worse_off_than_a_stranger_when_replies_cannot_be_read()
    {
        Send(Player, EnetPackets.Connect());
        Reply(Player);
        _flows.StopWatching();

        for (var i = 0; i < 1_000; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(10));
            Assert.Equal(Verdict.Player, Send(Player, EnetPackets.Data()));
        }
    }

    [Fact]
    public void Players_are_counted_by_what_reaches_the_server()
    {
        Join(Player);
        _filter.Rules = FilterRules.From(Config, AddressSet.Empty, Set(Player));

        Send(Player, EnetPackets.Data(), isEnforcing: false);
        _flows.Sweep(_time.GetTimestamp());
        Assert.Equal(1, _flows.Players);

        _time.Advance(TimeSpan.FromSeconds(6));
        Reply(Player);
        Send(Player, EnetPackets.Data(), isEnforcing: true);
        _flows.Sweep(_time.GetTimestamp());
        Assert.Equal(0, _flows.Players);
    }

    [Fact]
    public void Every_decision_is_counted()
    {
        Join(Player);
        var before = _filter.ReadCounts();

        Send(Player, EnetPackets.Data());
        Send(Player, []);
        Send("203.0.113.8", EnetPackets.Data());
        Send("203.0.113.9", EnetPackets.Data());

        var counts = _filter.ReadCounts();
        Assert.Equal(4, counts.Seen - before.Seen);
        Assert.Equal(3, counts.Dropped - before.Dropped);
        Assert.Equal(2, counts.Of(Verdict.NotAPlayer) - before.Of(Verdict.NotAPlayer));
        Assert.Equal(1, counts.Of(Verdict.BadSize) - before.Of(Verdict.BadSize));
    }

    [Fact]
    public void Only_packets_that_really_disappear_count_as_removed()
    {
        Send(Player, [], isEnforcing: false);
        Assert.Equal(0, _filter.Removed);

        Send(Player, [], isEnforcing: true);
        Send(Player, EnetPackets.Connect(), isEnforcing: true);

        Assert.Equal(1, _filter.Removed);
        Assert.Equal(2, _filter.ReadCounts().Dropped);
    }

    [Fact]
    public void Loudest_dropped_senders_are_listed()
    {
        for (var i = 0; i < 500; i++)
            Send(Player, EnetPackets.Data());
        _time.Advance(TimeSpan.FromSeconds(1));
        Send(Player, EnetPackets.Data());

        Assert.Equal(Address(Player), Assert.Single(_filter.LoudestDropped).Address);

        for (var i = 0; i < 300; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            Decide([]);
        }

        Assert.Empty(_filter.LoudestDropped);
    }

    [Fact]
    public void Fresh_filter_goes_on_with_the_rules_and_counts_of_the_stuck_one()
    {
        _filter.Rules = FilterRules.From(Config, AddressSet.Empty, Set(Player));
        Send(Player, EnetPackets.Data());

        var fresh = new UdpFilter(_flows, _time, _filter);
        var verdict = fresh.Decide(Packets.Udp(Player, 5000, EnetPackets.Data()), _time.GetTimestamp(), isEnforcing: true);

        Assert.Equal(Verdict.Blocked, verdict);
        Assert.Equal(2, fresh.Removed);
    }

    [Fact]
    public void Deciding_does_not_allocate()
    {
        Join(Player);
        byte[][] packets =
        [
            Packets.Udp(Player, 5000, EnetPackets.Data()),
            Packets.Udp("198.51.100.9", 5000, EnetPackets.Data()),
            Packets.Udp("198.51.100.8", 5000, EnetPackets.Connect()),
            Packets.Udp("2001:db8::9", 5000, EnetPackets.Data())
        ];
        var now = _time.GetTimestamp();

        Assert.Equal(0, Allocation.Of(() =>
        {
            for (var i = 0; i < 20_000; i++)
                _filter.Decide(packets[i % packets.Length], now, isEnforcing: true);
        }));
    }

    // server beneran selalu balas pemainnya tiap setengah detik
    private void KeepServerBusy()
    {
        Reply("198.51.100.200", port: 9999);
        Reply("198.51.100.200", port: 9999);
        _flows.Sweep(_time.GetTimestamp());
    }

    private void PlayForAMinute(string address)
    {
        for (var i = 0; i < 70; i++)
        {
            Reply(address);
            _time.Advance(TimeSpan.FromSeconds(1));
            _flows.Sweep(_time.GetTimestamp());
        }
    }

    private void OpenHalfway(int count, int firstNumber = 0)
    {
        for (var i = 0; i < count; i++)
            Reply(Nobody(firstNumber + i));
    }

    private void Join(string address, int port = 5000)
    {
        if (Send(address, EnetPackets.Connect(), port) != Verdict.Newcomer)
            return;

        Reply(address, port);
        Send(address, EnetPackets.Data(), port);
        Reply(address, port);
        _flows.Sweep(_time.GetTimestamp());
    }

    private void Reply(string address, int port = 5000) =>
        _flows.NoteReply(new FlowKey(Address(address), (ushort)port, Packets.GamePort), _time.GetTimestamp());

    private Verdict Send(string address, byte[] payload, int port = 5000, bool isEnforcing = true) =>
        Decide(Packets.Udp(address, port, payload), isEnforcing);

    private Verdict Decide(byte[] packet, bool isEnforcing = true) =>
        _filter.Decide(packet, _time.GetTimestamp(), isEnforcing);

    private static string Nobody(int number) => $"10.{number / 65536}.{number / 256 % 256}.{number % 256}";

    private static AddressSet Set(string text)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return AddressSet.From([range]);
    }

    private static ClientAddress Address(string text)
    {
        Assert.True(ClientAddress.TryParse(text, out var address));
        return address;
    }
}
