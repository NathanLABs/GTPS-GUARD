using System.Text.RegularExpressions;
using GtpsGuard.Tests.App.Filtering;
using GtpsGuard.Tests.Support;
using GtpsGuard.Windows;

namespace GtpsGuard.Tests.App;

// GTPS-GUARD.exe yang asli, driver asli, Windows Firewall asli
[Collection(nameof(RealDriverTests))]
public sealed class ProtectedServerTests : IDisposable
{
    private const string Player = "198.18.0.1";
    private const string Stranger = "198.18.0.2";

    private readonly TempFolder _folder = new();
    private readonly WindowsFirewall _firewall = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public async Task Owner_can_protect_ban_and_panic()
    {
        using var game = new GameTraffic();
        using var app = Start("""{ "mode": "monitor", "game": { "udpPorts": [27091] } }""");
        await app.WaitForOutput("help");

        app.Type("mode protect");
        await app.WaitForOutput("ketik confirm");
        await WaitForStatus(game, app, new Regex("menyaring"));
        app.Type("confirm");
        await app.WaitForOutput("Dikonfirmasi");

        // aturan "bukan pemain" baru dipakai setelah 10 detik mengamati dan ada balasan server yang terbaca
        await Task.Delay(TimeSpan.FromSeconds(11), TestContext.Current.CancellationToken);
        await game.Join(Player);
        await WaitForStatus(game, app, new Regex(@"Pemain +1\b"));
        game.Send(Stranger, EnetPackets.Data(), count: 20);
        await PlayUntil(game, isArriving: true);
        Assert.Equal(0, game.ReceivedFrom(Stranger));

        app.Type($"ban {Player}");
        await app.WaitForOutput("diban 10 menit");
        await PlayUntil(game, isArriving: false);
        await game.Until(() => _firewall.ListNames().Count == 2, "aturan firewall tidak terpasang", seconds: 15);

        app.Type($"unban {Player}");
        await app.WaitForOutput("dicabut");
        await PlayUntil(game, isArriving: true);

        app.Type($"ban {Player}");
        await PlayUntil(game, isArriving: false);
        app.Type("panic");
        await app.WaitForOutput("sudah dimatikan");
        await PlayUntil(game, isArriving: true);
        Assert.Empty(_firewall.ListNames());

        app.Type("exit");
        Assert.Equal(0, await app.WaitForExit());
    }

    [Fact(Skip = Machine.NeedsDriver, SkipUnless = nameof(Machine.HasDriver), SkipType = typeof(Machine))]
    public async Task Killed_program_frees_the_game_and_the_next_start_cleans_the_firewall()
    {
        const string Config = """
            { "mode": "protect", "game": { "udpPorts": [27091] }, "access": { "blacklist": ["198.18.0.0/24"] } }
            """;

        using var game = new GameTraffic();
        using (var app = Start(Config))
        {
            await WaitForStatus(game, app, new Regex("menyaring"));
            await game.Until(() => _firewall.ListNames().Count == 2, "aturan firewall tidak terpasang", seconds: 15);
            await PlayUntil(game, isArriving: false);

            app.Kill();
            await app.WaitForExit();
        }

        Assert.Equal(2, _firewall.ListNames().Count);

        using var next = Start("""{ "mode": "monitor", "game": { "udpPorts": [27091] } }""");
        await next.WaitForOutput("aturan firewall sisa");
        Assert.Empty(_firewall.ListNames());
        await PlayUntil(game, isArriving: true);

        next.Type("exit");
        Assert.Equal(0, await next.WaitForExit());
    }

    private RunningApp Start(string config)
    {
        File.WriteAllText(_folder.PathOf("config.json"), config);
        return new RunningApp("--config", _folder.PathOf("config.json"));
    }

    private static async Task WaitForStatus(GameTraffic game, RunningApp app, Regex text)
    {
        await game.Until(
            () =>
            {
                // yang dihitung pemain harus aktif, jadi sambil nunggu dia tetap main
                game.Send(Player, EnetPackets.Data());
                app.Type("status");
                Thread.Sleep(200);
                return text.IsMatch(app.Output);
            },
            $"status tidak pernah berisi \"{text}\"", seconds: 20);
    }

    private static async Task PlayUntil(GameTraffic game, bool isArriving) => await game.Until(
        () =>
        {
            var before = game.ReceivedFrom(Player);
            game.Send(Player, EnetPackets.Data(), count: 5);
            Thread.Sleep(150);
            return isArriving ? game.ReceivedFrom(Player) == before + 5 : game.ReceivedFrom(Player) == before;
        },
        isArriving ? "paket pemain tidak sampai" : "paket pemain masih sampai", seconds: 15);
}
