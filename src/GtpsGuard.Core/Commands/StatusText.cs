using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Monitoring;
using GtpsGuard.Protection;
using GtpsGuard.Web;

namespace GtpsGuard.Commands;

public sealed record GuardStatus(
    GuardConfig Config, ProtectionSnapshot Protection, MonitorSnapshot? Traffic, IReadOnlySet<int> OpenUdpPorts,
    TimeSpan Uptime, string ConfigPath, string? CopyInUse, string LogFolder, bool LogIsFailing)
{
    public string Storage { get; init; } = "";
}

public static class StatusText
{
    public static string Mode(GuardMode mode) => mode switch
    {
        GuardMode.Protect => "protect (memblokir)",
        _ => "monitor (hanya mencatat, tidak ada yang diblokir)"
    };

    public static string Attack(AttackSetting setting, bool isDetected) => (setting, isDetected) switch
    {
        (AttackSetting.On, _) => "menyala terus, sesuai pilihan Anda",
        (AttackSetting.Off, _) => "dimatikan",
        (_, true) => "MENYALA karena web sedang diserang",
        _ => "mati, dan menyala sendiri saat web diserang"
    };

    public static string OneLine(ProtectionSnapshot protection, MonitorSnapshot? traffic)
    {
        var isProtecting = protection.Mode == GuardMode.Protect;
        var parts = new List<string>
        {
            protection.Mode.ToString().ToUpperInvariant() + (protection switch
            {
                { Filter.State: FilterState.Failed } when isProtecting => " (filter UDP tidak jalan)",
                { ConfirmTimeLeft: { } left } => $" (ketik confirm, sisa {Wording.TimeLeft(left)})",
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
        if (protection.Web.Status.State != WebState.TurnedOff)
            parts.Add(DescribeWebInShort(protection.Web, isProtecting));
        parts.Add($"masuk {Wording.OneDecimal(traffic.Rates.InboundMbps)} Mbps");
        parts.Add($"TCP {Wording.Whole(traffic.Rates.TcpConnections)}");
        if (protection.Players is { } players)
            parts.Add($"pemain {Wording.Whole(players)}");
        if (protection.Web.ActiveAddresses > 0)
            parts.Add($"IP aktif {Wording.Whole(protection.Web.ActiveAddresses)}");
        parts.Add(DescribeAttack(traffic, protection.Web));
        return string.Join(" | ", parts);
    }

    public static string Full(GuardStatus status)
    {
        var rows = new List<(string Label, string Value)>();
        AddProtection(rows, status.Protection);
        AddWeb(rows, status.Protection, status.Config.Web);
        AddTraffic(rows, status.Traffic, status.Protection.Web);

        rows.AddRange(status.Config.Game.UdpPorts.Select(port => ("Server game", status.OpenUdpPorts.Contains(port)
            ? $"aktif di UDP {port}"
            : $"belum ada program yang membuka UDP {port}")));

        rows.Add(("Penyimpanan", status.Storage));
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
            rows.Add(("Konfirmasi", $"ketik confirm dalam {Wording.TimeLeft(left)}, kalau tidak kembali ke monitor"));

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

    private static void AddWeb(List<(string Label, string Value)> rows, ProtectionSnapshot protection, WebConfig config)
    {
        var web = protection.Web;
        rows.Add(("Proxy web", web.Status.State switch
        {
            WebState.Running =>
                $"jalan di port {string.Join(", ", config.Ports)}, diteruskan ke {config.Upstream.GetLeftPart(UriPartial.Authority)}",
            WebState.Failed => $"TIDAK JALAN, {web.Status.Problem}. {web.Status.Solution}".TrimEnd(),
            WebState.Starting => "sedang disiapkan",
            _ => "dimatikan di pengaturan (web.enabled)"
        }));
        if (web.Status.State != WebState.Running)
            return;

        rows.Add(("Request web", $"{Wording.OneDecimal(web.RequestsPerSecond)} per detik, {Wording.Whole(web.Counts.Refused)} "
            + (protection.Mode == GuardMode.Protect ? "ditolak" : "akan ditolak kalau protect menyala")));
        if (web.Counts.Refused > 0)
            rows.Add(("Alasan ditolak", web.Counts.RefusalDetails));
        rows.Add(("Koneksi web", Wording.Whole(web.Connections)));
        rows.Add(("Under Attack", Attack(web.Attack, web.IsUnderAttack)
            + (web.Counts.Solved > 0 ? $", {Wording.Whole(web.Counts.Solved)} puzzle berhasil" : "")
            + (web.IsPuzzleOn || protection.Mode == GuardMode.Protect ? "" : " (baru berlaku di mode protect)")));
        if (protection.Firewall.Problem.Length > 0)
            rows.Add(("Izin port web", $"belum tentu terpasang di Windows Firewall: {protection.Firewall.Problem}"));
        if (web.CertificateWarning.Length > 0)
            rows.Add(("Sertifikat", web.CertificateWarning));
    }

    private static string DescribeWebInShort(WebSnapshot web, bool isProtecting) => web.Status.State != WebState.Running
        ? "web TIDAK JALAN"
        : $"web {Wording.Whole(web.RequestsPerSecond)} req/dtk"
            + (isProtecting && web.RefusedPerSecond >= 0.5 ? $" (ditolak {Wording.Whole(web.RefusedPerSecond)}/dtk)" : "");

    private static void AddTraffic(List<(string Label, string Value)> rows, MonitorSnapshot? traffic, WebSnapshot web)
    {
        if (traffic is null)
        {
            rows.Add(("Trafik", "belum ada data"));
            return;
        }

        rows.Add(("Serangan", DescribeAttack(traffic, web)));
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

    private static string DescribeAttack(MonitorSnapshot traffic, WebSnapshot web) => (traffic.IsUnderAttack, web.IsUnderAttack) switch
    {
        (true, true) => "ADA SERANGAN KE GAME DAN WEB",
        (true, _) => "ADA SERANGAN",
        (_, true) => "ADA SERANGAN KE WEB",
        _ => "tidak ada serangan"
    };
}
