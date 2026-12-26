using GtpsGuard.Filtering;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Filtering;

public class AttackSimulationTests
{
    private const int Slots = 128;
    private const int Visitors = 20;

    public enum Attack
    {
        None,
        AlwaysSomeoneElse,
        BurstsEveryHalfMinute,
        BurstsThatImitateEnet,
        BurstsEveryTwelveSeconds,
        FiftyThatRepeat,
        HundredThatRepeat,
        ThousandThatRepeat,
        FewImitatorsPerSecond,
        ManyImitatorsPerSecond,
        GarbageThatLooksLikeRequests,
        FloodWhileTheServerHangs
    }

    public static TheoryData<Attack, int> EveryAttack
    {
        get
        {
            var data = new TheoryData<Attack, int>();
            foreach (var attack in Enum.GetValues<Attack>())
            {
                data.Add(attack, 0);
                data.Add(attack, 70);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryAttack))]
    public void People_who_played_before_get_in_during_every_attack(Attack attack, int online)
    {
        var server = StartServer(online, isProtected: true);
        for (var i = 0; i < Visitors; i++)
            server.PlayerArrives(GameServerSimulation.Sender(500 + i), after: i * 0.1);
        server.Run(75);
        for (var i = 0; i < Visitors; i++)
            server.PlayerLeaves(GameServerSimulation.Sender(500 + i));

        Assert.InRange(CountLogins(server, attack, firstVisitor: 500), Visitors - 1, Visitors);
        Assert.Equal(0, server.DroppedFromPlayers);
    }

    [Theory]
    [InlineData(Attack.None, 0, 20)]
    [InlineData(Attack.None, 70, 20)]
    [InlineData(Attack.AlwaysSomeoneElse, 0, 19)]
    [InlineData(Attack.AlwaysSomeoneElse, 70, 19)]
    [InlineData(Attack.BurstsEveryHalfMinute, 0, 19)]
    [InlineData(Attack.BurstsEveryHalfMinute, 70, 19)]
    [InlineData(Attack.BurstsThatImitateEnet, 70, 19)]
    [InlineData(Attack.BurstsEveryTwelveSeconds, 0, 19)]
    [InlineData(Attack.BurstsEveryTwelveSeconds, 70, 19)]
    [InlineData(Attack.FiftyThatRepeat, 0, 19)]
    [InlineData(Attack.HundredThatRepeat, 0, 14)]
    [InlineData(Attack.FewImitatorsPerSecond, 0, 18)]
    [InlineData(Attack.GarbageThatLooksLikeRequests, 0, 18)]
    [InlineData(Attack.GarbageThatLooksLikeRequests, 70, 18)]
    public void Newcomers_get_in_too_unless_the_attack_fills_all_free_slots(Attack attack, int online, int atLeast)
    {
        Assert.InRange(CountLogins(StartServer(online, isProtected: true), attack, firstVisitor: 700), atLeast, Visitors);
    }

    [Theory]
    [InlineData(Attack.AlwaysSomeoneElse)]
    [InlineData(Attack.BurstsEveryHalfMinute)]
    [InlineData(Attack.BurstsThatImitateEnet)]
    [InlineData(Attack.ThousandThatRepeat)]
    public void Same_attacks_lock_nearly_everyone_out_without_the_filter(Attack attack)
    {
        Assert.InRange(CountLogins(StartServer(online: 10, isProtected: false), attack, firstVisitor: 700), 0, 4);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(1_024)]
    public void Small_and_large_servers_are_protected_as_well(int slots)
    {
        var server = new GameServerSimulation(slots);
        server.Run(15);
        server.Attack(3_000, seconds: 45, AlwaysNew);
        for (var i = 0; i < 10; i++)
            server.PlayerArrives(GameServerSimulation.Sender(i), after: 5 + i * 3);

        server.Run(70);

        Assert.InRange(server.Connected, 9, 10);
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
        var server = new GameServerSimulation(Slots);
        server.Run(15);
        for (ushort port = 5000; port < 5025; port++)
            server.PlayerArrives(GameServerSimulation.Sender(1, port));

        server.Run(20);

        Assert.Equal(25, server.Connected);
    }

    private static GameServerSimulation StartServer(int online, bool isProtected)
    {
        var server = new GameServerSimulation(Slots, isProtected);
        for (var i = 0; i < online; i++)
            server.PlayerArrives(GameServerSimulation.Sender(i), after: i * 0.05);
        server.Run(15);
        Assert.Equal(online, server.Connected);
        return server;
    }

    // serangan 45 detik, pengunjungnya datang satu-satu di tengahnya
    private static int CountLogins(GameServerSimulation server, Attack attack, int firstVisitor)
    {
        var random = new Random(2026);
        var before = server.Connected;
        Start(server, attack, random);
        for (var i = 0; i < Visitors; i++)
            server.PlayerArrives(GameServerSimulation.Sender(firstVisitor + i, port: 7000), after: 5 + random.NextDouble() * 28);

        server.Run(70);
        return server.Connected - before;
    }

    private static void Start(GameServerSimulation server, Attack attack, Random random)
    {
        switch (attack)
        {
            case Attack.AlwaysSomeoneElse:
                server.Attack(3_000, seconds: 45, AlwaysNew);
                break;

            case Attack.BurstsEveryHalfMinute:
                foreach (var start in new[] { 0, 0.5, 32, 32.5 })
                    server.Attack(120_000, seconds: 0.005, AlwaysNew, after: start);
                break;

            case Attack.BurstsThatImitateEnet:
                for (var i = 0; i < 1_200; i++)
                    server.Imitate(AlwaysNew(i % 600), after: i / 600 * 32);
                break;

            case Attack.BurstsEveryTwelveSeconds:
                for (var burst = 0; burst < 4; burst++)
                {
                    var first = burst * 1_000;
                    server.Attack(120_000, seconds: 0.005, i => AlwaysNew(first + i), after: burst * 12.6);
                    server.Attack(120_000, seconds: 0.005, i => AlwaysNew(first + i), after: burst * 12.6 + 0.5);
                }

                break;

            case Attack.FiftyThatRepeat:
                server.Attack(50, seconds: 45, i => AlwaysNew(i % 50));
                break;

            case Attack.HundredThatRepeat:
                server.Attack(100, seconds: 45, i => AlwaysNew(i % 100));
                break;

            case Attack.ThousandThatRepeat:
                server.Attack(1_000, seconds: 45, i => AlwaysNew(i % 1_000));
                break;

            case Attack.FewImitatorsPerSecond or Attack.ManyImitatorsPerSecond:
                for (var i = 0; i < 45 * (attack == Attack.FewImitatorsPerSecond ? 3 : 50); i++)
                    server.Imitate(AlwaysNew(i), after: random.NextDouble() * 45);
                break;

            case Attack.GarbageThatLooksLikeRequests:
                server.Attack(3_000, seconds: 45, i => AlwaysNew(i % 6_000), isGarbage: true);
                break;

            case Attack.FloodWhileTheServerHangs:
                server.Attack(500, seconds: 45, i => AlwaysNew(i % 1_000));
                server.Stall(seconds: 6, after: 15);
                break;
        }
    }

    private static FlowKey AlwaysNew(int number) => GameServerSimulation.Sender(1_000_000 + number);
}
