using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Monitoring;

namespace GtpsGuard.Tests.Commands;

public class StatusTextTests
{
    private static readonly GuardConfig Config = new() { Game = new GameConfig { UdpPorts = [17091, 17092] } };
    private static readonly MonitorSnapshot Busy = new(new TrafficRates(35_250.4, 12.34, 45), IsUnderAttack: true);

    private static readonly GuardStatus Status = new(
        Config, Busy, OpenUdpPorts: new HashSet<int> { 17091 }, Uptime: TimeSpan.FromMinutes(133),
        ConfigPath: @"C:\guard\config.json", CopyInUse: null, LogFolder: @"C:\guard\logs", LogIsFailing: false);

    [Fact]
    public void One_line_status_fits_a_console_and_carries_the_live_figures()
    {
        var line = StatusText.OneLine(Config, Busy);

        Assert.Equal("MONITOR | UDP 35.250 paket/dtk | masuk 12,3 Mbps | TCP 45 | ADA SERANGAN", line);
    }

    [Fact]
    public void One_line_status_without_measurements_does_not_invent_zeros()
    {
        Assert.Equal("MONITOR | belum ada data trafik", StatusText.OneLine(Config, null));
    }

    [Fact]
    public void Calm_traffic_is_named_as_such()
    {
        Assert.EndsWith("| tidak ada serangan", StatusText.OneLine(Config, Busy with { IsUnderAttack = false }));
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
        var text = StatusText.Full(Status with { Snapshot = null });

        Assert.Contains("belum ada data", text);
        Assert.DoesNotContain("0 paket", text);
    }
}
