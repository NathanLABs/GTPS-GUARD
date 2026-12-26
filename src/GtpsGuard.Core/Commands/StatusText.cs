using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Monitoring;
using GtpsGuard.Protection;

namespace GtpsGuard.Commands;

public sealed record GuardStatus(
    GuardConfig Config, ProtectionSnapshot Protection, MonitorSnapshot? Traffic, IReadOnlySet<int> OpenUdpPorts,
    TimeSpan Uptime, string ConfigPath, string? CopyInUse, string LogFolder, bool LogIsFailing);

public static class StatusText
{
    public static string Mode(GuardMode mode) => mode switch
    {
        GuardMode.Protect => "protect (memblokir)",
        _ => "monitor (hanya mencatat, tidak ada yang diblokir)"
    };

    public static string OneLine(ProtectionSnapshot protection, MonitorSnapshot? traffic)
    {
        var isProtecting = protection.Mode == GuardMode.Protect;
        var parts = new List<string>
        {
            protection.Mode.ToString().ToUpperInvariant() + (protection switch
            {
                { ConfirmTimeLeft: { } left } => $" (ketik confirm, sisa {Wording.Duration(left)})",
                { Filter.State: FilterState.Failed } when isProtecting => " (filter UDP tidak jalan)",
                _ => ""
            })
        };

        if (traffic is null)
        {
            parts.Add("belum ada data trafik");
            return string.Join(" | ", parts);
        }

        parts.Add($"UDP {Wording.Whole(traffic.Rates.UdpPacketsPerSecond)} paket/dtk");
        if (isProtecting)
            parts.Add($"dibuang {Wording.Whole(protection.DroppedPerSecond)}/dtk");
        parts.Add($"masuk {Wording.OneDecimal(traffic.Rates.InboundMbps)} Mbps");
        parts.Add($"TCP {Wording.Whole(traffic.Rates.TcpConnections)}");
        if (protection.Players is { } players)
            parts.Add($"pemain {Wording.Whole(players)}");
        parts.Add(DescribeAttack(traffic));
        return string.Join(" | ", parts);
    }

    public static string Full(GuardStatus status)
    {
        var rows = new List<(string Label, string Value)>();
        AddProtection(rows, status.Protection);
        AddTraffic(rows, status.Traffic);

        rows.AddRange(status.Config.Game.UdpPorts.Select(port => ("Server game", status.OpenUdpPorts.Contains(port)
            ? $"aktif di UDP {port}"
            : $"belum ada program yang membuka UDP {port}")));

        rows.Add(("Berjalan selama", Wording.Duration(status.Uptime)));
        rows.Add(("Config", status.CopyInUse is { } copy
            ? $"{status.ConfigPath} bermasalah, yang dipakai {copy}"
            : status.ConfigPath));
        rows.Add(("Log", status.LogIsFailing ? $"{status.LogFolder} (catatan terakhir gagal disimpan)" : status.LogFolder));

        var width = rows.Max(r => r.Label.Length);
        return string.Join(Environment.NewLine, rows.Select(r => $"{r.Label.PadRight(width)}  {r.Value}"));
    }

    private static void AddProtection(List<(string Label, string Value)> rows, ProtectionSnapshot protection)
    {
        rows.Add(("Mode", Mode(protection.Mode)));
        if (protection.ConfirmTimeLeft is { } left)
            rows.Add(("Konfirmasi", $"ketik confirm dalam {Wording.Duration(left)}, kalau tidak kembali ke monitor"));

        rows.Add(("Filter UDP", DescribeFilter(protection)));
        if (protection.QueueDelay >= TimeSpan.FromMilliseconds(100))
            rows.Add(("Beban filter", $"tertinggal {protection.QueueDelay.TotalMilliseconds:F0} ms, CPU server kewalahan"));
        if (protection.Counts.Dropped > 0)
            rows.Add(("Alasan dibuang", protection.Counts.DropDetails));
        if (protection.Loudest.Count > 0)
        {
            rows.Add(("Paling sering dibuang", string.Join(", ",
                protection.Loudest.Select(source => $"{source.Address} ({Wording.Whole(source.Packets)} paket)"))));
        }

        rows.Add(("Pemain", protection.Players is { } players ? Wording.Whole(players) : "belum diketahui"));
        rows.Add(("Ban", DescribeBans(protection)));
    }

    private static void AddTraffic(List<(string Label, string Value)> rows, MonitorSnapshot? traffic)
    {
        if (traffic is null)
        {
            rows.Add(("Trafik", "belum ada data"));
            return;
        }

        rows.Add(("Serangan", DescribeAttack(traffic)));
        rows.Add(("UDP masuk", $"{Wording.Whole(traffic.Rates.UdpPacketsPerSecond)} paket per detik (seluruh server)"));
        rows.Add(("Bandwidth masuk", $"{Wording.OneDecimal(traffic.Rates.InboundMbps)} Mbps (seluruh server)"));
        rows.Add(("Koneksi TCP", $"{Wording.Whole(traffic.Rates.TcpConnections)} (seluruh server)"));
    }

    private static string DescribeFilter(ProtectionSnapshot protection)
    {
        var counts = $"{Wording.Whole(protection.Counts.Dropped)} dari {Wording.Whole(protection.Counts.Seen)} paket";
        return protection.Filter.State switch
        {
            FilterState.Blocking => $"menyaring, {counts} dibuang",
            FilterState.Watching => $"mengamati, {counts} akan dibuang kalau protect menyala",
            FilterState.TurnedOff => "dimatikan di pengaturan (udpFilter.enabled)",
            FilterState.Failed => $"TIDAK JALAN, {protection.Filter.Problem}. {protection.Filter.Solution}".TrimEnd(),
            _ => "sedang disiapkan"
        };
    }

    private static string DescribeBans(ProtectionSnapshot protection)
    {
        var bans = protection.Bans == 0 ? "tidak ada" : $"{Wording.Whole(protection.Bans)} alamat";
        if (protection.Mode == GuardMode.Monitor)
            return protection.Firewall.Rules == 0 ? bans : $"{bans}, {protection.Firewall.Problem}";

        if (protection.Firewall.Problem.Length > 0)
            return $"{bans}. Windows Firewall bermasalah: {protection.Firewall.Problem}";

        return protection.Firewall.IsEffective
            ? $"{bans}, {protection.Firewall.Rules} aturan firewall"
            : $"{bans}. Windows Firewall mati atau diatur Group Policy, jadi ban untuk web TIDAK berlaku";
    }

    private static string DescribeAttack(MonitorSnapshot traffic) =>
        traffic.IsUnderAttack ? "ADA SERANGAN" : "tidak ada serangan";
}
