using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Firewall;

namespace GtpsGuard.Protection;

internal sealed class ProtectionChecks(
    ConfigStore config, IPacketDriver driver, IFirewall firewall, Func<bool> isAdministrator,
    Func<IReadOnlySet<int>> readOpenUdpPorts, Func<IReadOnlySet<int>> readRdpPorts, Func<IReadOnlyList<CheckResult>> checkOthers)
{
    public IReadOnlyList<CheckResult> Run() =>
        [CheckAdministrator(), CheckConfig(), CheckRdp(), CheckDriver(), CheckFirewall(), .. CheckGamePorts(), .. checkOthers()];

    private CheckResult CheckAdministrator() => isAdministrator()
        ? new("Administrator", CheckOutcome.Passed, "GTPS-GUARD jalan sebagai Administrator", IsRequired: true)
        : new(
            "Administrator", CheckOutcome.Failed, "GTPS-GUARD tidak jalan sebagai Administrator",
            "Klik kanan GTPS-GUARD.exe, lalu pilih Run as administrator", IsRequired: true);

    private CheckResult CheckConfig() => config.UsesLastGoodCopy
        ? new(
            "Pengaturan", CheckOutcome.Warning, $"{Path.GetFileName(config.FilePath)} bermasalah, yang dipakai {config.LastGoodName}",
            "Perbaiki filenya, lalu ketik reload untuk melihat letak kesalahannya")
        : new("Pengaturan", CheckOutcome.Passed, $"{Path.GetFileName(config.FilePath)} bisa dipakai");

    // config sudah nolak port rdp, ini jaga-jaga kalau port rdp-nya diganti belakangan
    private CheckResult CheckRdp()
    {
        var rdpPorts = readRdpPorts();
        var conflicts = config.Current.Game.UdpPorts.Concat(config.Current.Web.Ports).Where(rdpPorts.Contains).ToList();
        return conflicts.Count == 0
            ? new("Remote Desktop", CheckOutcome.Passed, $"port {string.Join(", ", rdpPorts.Order())} tidak disentuh", IsRequired: true)
            : new(
                "Remote Desktop", CheckOutcome.Failed, $"port {string.Join(", ", conflicts)} dipakai Remote Desktop",
                "Hapus port itu dari game.udpPorts, web.httpPorts, dan web.httpsPorts, lalu ketik reload", IsRequired: true);
    }

    private CheckResult CheckDriver()
    {
        if (!config.Current.UdpFilter.Enabled)
        {
            return new(
                "Filter UDP", CheckOutcome.Warning, "dimatikan, jadi paket game tidak disaring",
                "Isi udpFilter.enabled dengan true kalau drivernya bisa dipakai di server ini");
        }

        try
        {
            using var port = driver.Open("false", PortFlags.Sniff | PortFlags.ReceiveOnly);
            return new("Filter UDP", CheckOutcome.Passed, "driver WinDivert bisa dipakai", IsRequired: true);
        }
        catch (DriverException error)
        {
            return new("Filter UDP", CheckOutcome.Failed, error.Message, error.Solution, IsRequired: true);
        }
    }

    private CheckResult CheckFirewall()
    {
        // tanpa filter udp, firewall satu-satunya yang bisa memblokir
        var isRequired = !config.Current.UdpFilter.Enabled;
        var trouble = isRequired ? CheckOutcome.Failed : CheckOutcome.Warning;
        try
        {
            var state = firewall.ReadState();
            if (state.IsEffective)
                return new("Windows Firewall", CheckOutcome.Passed, "menyala dan bisa diatur", IsRequired: isRequired);

            return state.IsManagedByPolicy
                ? new(
                    "Windows Firewall", trouble, "diatur Group Policy, jadi ban untuk web tidak berlaku",
                    "Tanyakan ke admin yang memasang Group Policy itu", isRequired)
                : new(
                    "Windows Firewall", trouble, "mati, jadi ban untuk web tidak berlaku",
                    "Sebelum menyalakannya, pastikan sudah ada aturan yang mengizinkan port Remote Desktop Anda, supaya Anda tidak terkunci",
                    isRequired);
        }
        catch (Exception error)
        {
            return new(
                "Windows Firewall", trouble, $"tidak bisa dibaca: {Wording.Reason(error)}",
                "Buka services.msc dan periksa layanan Windows Defender Firewall", isRequired);
        }
    }

    private IEnumerable<CheckResult> CheckGamePorts()
    {
        var open = readOpenUdpPorts();
        return config.Current.Game.UdpPorts.Select(port => open.Contains(port)
            ? new CheckResult("Server game", CheckOutcome.Passed, $"aktif di UDP {port}")
            : new CheckResult(
                "Server game", CheckOutcome.Warning, $"belum ada program yang membuka UDP {port}",
                "Nyalakan server game, atau betulkan game.udpPorts"));
    }
}
