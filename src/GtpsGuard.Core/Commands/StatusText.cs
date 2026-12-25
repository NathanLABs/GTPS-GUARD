using GtpsGuard.Configuration;
using GtpsGuard.Monitoring;

namespace GtpsGuard.Commands;

/// <summary>Keadaan aplikasi pada satu saat.</summary>
/// <param name="Config">Config yang sedang berlaku.</param>
/// <param name="Snapshot">Hasil pemantauan terakhir, atau null bila belum ada.</param>
/// <param name="OpenUdpPorts">Port UDP yang sedang dibuka program mana pun di server ini.</param>
/// <param name="Uptime">Lama GTPS-GUARD berjalan.</param>
/// <param name="ConfigPath">Lokasi config.json.</param>
/// <param name="LogFolder">Lokasi folder log.</param>
public sealed record GuardStatus(
    GuardConfig Config, MonitorSnapshot? Snapshot, IReadOnlySet<int> OpenUdpPorts, TimeSpan Uptime,
    string ConfigPath, string LogFolder);

public static class StatusText
{
    public static string Mode(GuardMode mode) => mode switch
    {
        GuardMode.Protect => "protect (memblokir)",
        _ => "monitor (hanya mencatat, tidak ada yang diblokir)"
    };

    /// <summary>Untuk judul jendela dan baris status berkala.</summary>
    public static string OneLine(GuardConfig config, MonitorSnapshot? snapshot)
    {
        var mode = config.Mode.ToString().ToUpperInvariant();
        if (snapshot is null)
            return $"{mode} | belum ada data trafik";

        var rates = snapshot.Rates;
        return $"{mode} | UDP {Wording.Whole(rates.UdpPacketsPerSecond)} paket/dtk"
            + $" | masuk {Wording.OneDecimal(rates.InboundMbps)} Mbps"
            + $" | TCP {Wording.Whole(rates.TcpConnections)}"
            + $" | {DescribeAttack(snapshot)}";
    }

    public static string Full(GuardStatus status)
    {
        var rows = new List<(string Label, string Value)> { ("Mode", Mode(status.Config.Mode)) };

        if (status.Snapshot is { } snapshot)
        {
            rows.Add(("Serangan", DescribeAttack(snapshot)));
            rows.Add(("UDP masuk", $"{Wording.Whole(snapshot.Rates.UdpPacketsPerSecond)} paket per detik (seluruh server)"));
            rows.Add(("Bandwidth masuk", $"{Wording.OneDecimal(snapshot.Rates.InboundMbps)} Mbps (seluruh server)"));
            rows.Add(("Koneksi TCP", $"{Wording.Whole(snapshot.Rates.TcpConnections)} (seluruh server)"));
        }
        else
        {
            rows.Add(("Trafik", "belum ada data"));
        }

        rows.AddRange(status.Config.Game.UdpPorts.Select(port => ("Server game", status.OpenUdpPorts.Contains(port)
            ? $"aktif di UDP {port}"
            : $"belum ada program yang membuka UDP {port}")));

        rows.Add(("Berjalan selama", Wording.Duration(status.Uptime)));
        rows.Add(("Config", status.ConfigPath));
        rows.Add(("Log", status.LogFolder));

        var width = rows.Max(r => r.Label.Length);
        return string.Join(Environment.NewLine, rows.Select(r => $"{r.Label.PadRight(width)}  {r.Value}"));
    }

    private static string DescribeAttack(MonitorSnapshot snapshot) =>
        snapshot.IsUnderAttack ? "ADA SERANGAN" : "tidak ada serangan";
}
