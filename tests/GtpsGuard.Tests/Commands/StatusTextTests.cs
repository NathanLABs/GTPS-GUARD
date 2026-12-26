using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Firewall;
using GtpsGuard.Monitoring;
using GtpsGuard.Net;
using GtpsGuard.Protection;

namespace GtpsGuard.Tests.Commands;

public class StatusTextTests
{
    private static readonly GuardConfig Config = new() { Game = new GameConfig { UdpPorts = [17091, 17092] } };
    private static readonly MonitorSnapshot Busy = new(new TrafficRates(35_250.4, 12.34, 45), IsUnderAttack: true);

    private static readonly ProtectionSnapshot Watching = new(
        GuardMode.Monitor, ConfirmTimeLeft: null, new FilterStatus(FilterState.Watching), FilterCounts.None,
        DroppedPerSecond: 0, QueueDelay: TimeSpan.Zero, Players: 12, Loudest: [], Bans: 0, new FirewallStatus(Rules: 0, IsEffective: true));

    private static readonly ProtectionSnapshot Blocking = Watching with
    {
        Mode = GuardMode.Protect,
        Filter = new FilterStatus(FilterState.Blocking),
        DroppedPerSecond = 33_900,
        Counts = Counts((Verdict.Player, 1_000), (Verdict.NotAPlayer, 5_000), (Verdict.TooFast, 250_000)),
        Bans = 3,
        Firewall = new FirewallStatus(Rules: 2, IsEffective: true)
    };

    private static readonly GuardStatus Status = new(
        Config, Watching, Busy, OpenUdpPorts: new HashSet<int> { 17091 }, Uptime: TimeSpan.FromMinutes(133),
        ConfigPath: @"C:\guard\config.json", CopyInUse: null, LogFolder: @"C:\guard\logs", LogIsFailing: false);

    [Fact]
    public void One_line_status_fits_a_console_and_carries_the_live_figures()
    {
        Assert.Equal(
            "MONITOR | UDP 35.250 paket/dtk | masuk 12,3 Mbps | TCP 45 | pemain 12 | ADA SERANGAN",
            StatusText.OneLine(Watching, Busy));
        Assert.Equal(
            "PROTECT | UDP 35.250 paket/dtk | dibuang 33.900/dtk | masuk 12,3 Mbps | TCP 45 | pemain 12 | ADA SERANGAN",
            StatusText.OneLine(Blocking, Busy));
    }

    [Fact]
    public void One_line_status_puts_what_needs_attention_first()
    {
        Assert.StartsWith(
            "PROTECT (ketik confirm, sisa 4 menit) |",
            StatusText.OneLine(Blocking with { ConfirmTimeLeft = TimeSpan.FromMinutes(4) }, Busy));
        Assert.StartsWith(
            "PROTECT (filter UDP tidak jalan) |",
            StatusText.OneLine(Blocking with
            {
                Filter = new FilterStatus(FilterState.Failed, "rusak"),
                ConfirmTimeLeft = TimeSpan.FromMinutes(4)
            }, Busy));
        Assert.StartsWith(
            "MONITOR |", StatusText.OneLine(Watching with { Filter = new FilterStatus(FilterState.Failed, "rusak") }, Busy));
    }

    [Fact]
    public void One_line_status_without_measurements_does_not_invent_zeros()
    {
        Assert.Equal("MONITOR | belum ada data trafik", StatusText.OneLine(Watching, null));
        Assert.DoesNotContain("pemain", StatusText.OneLine(Watching with { Players = null }, Busy));
    }

    [Fact]
    public void Calm_traffic_is_named_as_such()
    {
        Assert.EndsWith("| tidak ada serangan", StatusText.OneLine(Watching, Busy with { IsUnderAttack = false }));
    }

    [Fact]
    public void Full_status_shows_figures_uptime_and_locations()
    {
        var text = StatusText.Full(Status);

        Assert.Contains("ADA SERANGAN", text);
        Assert.Contains("45 (seluruh server)", text);
        Assert.Contains("35.250 paket", text);
        Assert.Contains("12,3 Mbps", text);
        Assert.Contains("2 jam 13 menit", text);
        Assert.Contains(@"C:\guard\config.json", text);
        Assert.Contains(@"C:\guard\logs", text);
        Assert.Contains("tidak ada yang diblokir", text);
    }

    [Fact]
    public void Full_status_shows_what_the_filter_does_and_why()
    {
        var text = StatusText.Full(Status with
        {
            Protection = Blocking with { Loudest = [new TopSource(ClientAddress.FromIPv4([203, 0, 113, 7]), 12_000)] }
        });

        Assert.Contains("menyaring, 255.000 dari 256.000 paket dibuang", text);
        Assert.Contains("terlalu cepat 250.000, bukan pemain 5.000", text);
        Assert.Contains("203.0.113.7 (12.000 paket)", text);
        Assert.Contains("3 alamat, 2 aturan firewall", text);
    }

    [Fact]
    public void Full_status_warns_when_the_filter_falls_behind()
    {
        Assert.DoesNotContain("tertinggal", StatusText.Full(Status with { Protection = Blocking }));
        Assert.Contains("tertinggal 350 ms", StatusText.Full(Status with
        {
            Protection = Blocking with { QueueDelay = TimeSpan.FromMilliseconds(350) }
        }));
    }

    [Fact]
    public void Full_status_in_monitor_mode_says_what_protect_would_do()
    {
        var text = StatusText.Full(Status with { Protection = Watching with { Counts = Blocking.Counts } });

        Assert.Contains("mengamati, 255.000 dari 256.000 paket akan dibuang kalau protect menyala", text);
    }

    [Fact]
    public void Full_status_never_hides_a_protection_that_does_not_work()
    {
        var text = StatusText.Full(Status with
        {
            Protection = Blocking with
            {
                ConfirmTimeLeft = TimeSpan.FromSeconds(90),
                Filter = new FilterStatus(FilterState.Failed, "driver tidak ada", "Salin drivernya"),
                Firewall = new FirewallStatus(Rules: 2, IsEffective: false)
            }
        });

        Assert.Contains("TIDAK JALAN, driver tidak ada. Salin drivernya", text);
        Assert.Contains("TIDAK berlaku", text);
        Assert.Contains("confirm dalam 1 menit 30 detik", text);
        Assert.Contains("aturan ditolak", StatusText.Full(Status with
        {
            Protection = Blocking with { Firewall = new FirewallStatus(1, true, "aturan ditolak") }
        }));
    }

    [Fact]
    public void Full_status_tells_which_game_port_nobody_listens_on()
    {
        var lines = StatusText.Full(Status).Split(Environment.NewLine);

        Assert.Contains(lines, line => line.Contains("17091") && line.Contains("aktif"));
        Assert.Contains(lines, line => line.Contains("17092") && line.Contains("belum ada program"));
    }

    [Fact]
    public void Full_status_admits_when_the_last_good_copy_is_used_or_the_log_fails()
    {
        var healthy = StatusText.Full(Status);
        var troubled = StatusText.Full(Status with { CopyInUse = "server2.lastgood.json", LogIsFailing = true });

        Assert.DoesNotContain("lastgood", healthy);
        Assert.DoesNotContain("gagal", healthy);
        Assert.Contains("yang dipakai server2.lastgood.json", troubled);
        Assert.Contains("catatan terakhir gagal disimpan", troubled);
    }

    [Fact]
    public void Full_status_without_measurements_says_so()
    {
        var text = StatusText.Full(Status with { Traffic = null, Protection = Watching with { Players = null } });

        Assert.Contains("belum ada data", text);
        Assert.Contains("belum diketahui", text);
        Assert.DoesNotContain("0 paket per detik", text);
    }

    private static FilterCounts Counts(params (Verdict Verdict, long Count)[] counts)
    {
        var all = new long[Enum.GetValues<Verdict>().Length];
        foreach (var (verdict, count) in counts)
            all[(int)verdict] = count;
        return new FilterCounts(all);
    }
}
