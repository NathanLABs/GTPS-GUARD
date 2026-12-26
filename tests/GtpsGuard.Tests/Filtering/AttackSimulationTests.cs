using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Filtering;

public class AttackSimulationTests
{
    private static readonly Func<int, GtpsGuard.Filtering.FlowKey> AlwaysSomeoneElse =
        i => GameServerSimulation.Sender(1_000_000 + i);

    [Theory]
    [InlineData(50, 30)]
    [InlineData(50, 3_000)]
    [InlineData(128, 30)]
    [InlineData(128, 3_000)]
    [InlineData(1_024, 300)]
    [InlineData(1_024, 3_000)]
    public void Players_get_in_while_made_up_senders_ask_for_connections(int slots, int perSecond)
    {
        var server = new GameServerSimulation(slots);
        PlayersWhileAttacked(
            server, () => server.Attack(perSecond, seconds: 50, AlwaysSomeoneElse), newPlayers: Math.Min(40, slots / 2));

        Assert.InRange(server.Connected, server.Arrived * 0.97, server.Arrived);
        Assert.Equal(0, server.DroppedFromPlayers);
    }

    [Fact]
    public void Most_players_get_in_between_bursts_that_outrun_the_answers_of_the_server()
    {
        var server = new GameServerSimulation(slots: 128);
        PlayersWhileAttacked(server, () =>
        {
            // 600 permintaan dalam 5 ms, diulang setengah detik kemudian, lalu lagi begitu slotnya lepas
            foreach (var start in new[] { 0, 0.5, 32, 32.5 })
                server.Attack(120_000, seconds: 0.005, i => GameServerSimulation.Sender(1_000_000 + i), after: start);
        });

        Assert.InRange(server.Connected, server.Arrived * 0.9, server.Arrived);
    }

    [Fact]
    public void Same_attack_locks_players_out_without_the_filter()
    {
        var server = new GameServerSimulation(slots: 128, isProtected: false);
        PlayersWhileAttacked(server, () => server.Attack(3_000, seconds: 50, AlwaysSomeoneElse));

        Assert.InRange(server.Connected, 10, server.Arrived / 2);
    }

    [Fact]
    public void Garbage_that_only_looks_like_a_connection_request_locks_nobody_out()
    {
        var server = new GameServerSimulation(slots: 128);
        PlayersWhileAttacked(server, () => server.Attack(
            500, seconds: 50, i => GameServerSimulation.Sender(1_000_000 + i % 1_000), isGarbage: true));

        Assert.InRange(server.Connected, server.Arrived * 0.97, server.Arrived);
    }

    [Fact]
    public void People_who_played_before_still_get_in_when_senders_repeat_themselves()
    {
        var server = new GameServerSimulation(slots: 128);
        for (var i = 0; i < 20; i++)
            server.PlayerArrives(GameServerSimulation.Sender(i), after: i * 0.1);
        server.Run(70);
        Assert.Equal(20, server.Connected);

        server.Attack(500, seconds: 60, i => GameServerSimulation.Sender(1_000_000 + i % 1_000));
        server.Run(10);
        for (var i = 0; i < 20; i++)
            server.PlayerArrives(GameServerSimulation.Sender(i, port: 6000), after: i);
        server.Run(60);

        Assert.Equal(40, server.Connected);
        Assert.Equal(0, server.DroppedFromPlayers);
    }

    [Theory]
    [InlineData(100, 128)]
    [InlineData(500, 1_024)]
    public void Everyone_returns_after_a_server_restart(int players, int slots)
    {
        var server = new GameServerSimulation(slots);
        server.Run(15);
        for (var i = 0; i < players; i++)
            server.PlayerArrives(GameServerSimulation.Sender(i), after: i * 5.0 / players);

        server.Run(25);

        Assert.Equal(players, server.Connected);
        Assert.Equal(0, server.DroppedFromPlayers);
    }

    [Fact]
    public void Friends_behind_one_address_all_get_in_at_the_same_time()
    {
        var server = new GameServerSimulation(slots: 128);
        server.Run(15);
        for (ushort port = 5000; port < 5025; port++)
            server.PlayerArrives(GameServerSimulation.Sender(1, port));

        server.Run(20);

        Assert.Equal(25, server.Connected);
    }

    // 10 pemain sudah main, sisanya datang di tengah serangan
    private static void PlayersWhileAttacked(GameServerSimulation server, Action attack, int newPlayers = 40)
    {
        for (var i = 0; i < 10; i++)
            server.PlayerArrives(GameServerSimulation.Sender(i), after: i * 0.2);
        server.Run(15);
        Assert.Equal(10, server.Connected);

        attack();
        for (var i = 0; i < newPlayers; i++)
            server.PlayerArrives(GameServerSimulation.Sender(10 + i), after: 5 + i * 30.0 / newPlayers);
        server.Run(70);
    }
}
