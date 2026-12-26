using System.ComponentModel;
using System.Runtime.InteropServices;

namespace GtpsGuard.Filtering;

internal sealed class DriverException(string reason, string solution) : Exception(reason)
{
    public string Solution => solution;
}

internal sealed class WinDivertDriver : IPacketDriver
{
    private const int NetworkLayer = 0;
    private const int QueueLength = 0;
    private const int QueueTime = 1;
    private const int QueueSize = 2;
    private const int VersionMajor = 3;
    private const int VersionMinor = 4;

    // dua kali buka barengan pas driver baru dimuat bisa bluescreen, WinDivert issue 408
    private static readonly Lock OpenLock = new();

    public IPacketPort Open(string filter, PortFlags flags, short priority = 0)
    {
        lock (OpenLock)
        {
            WinDivertHandle handle;
            try
            {
                handle = WinDivert.Open(filter, NetworkLayer, priority, flags);
            }
            catch (Exception error) when (error is DllNotFoundException or BadImageFormatException)
            {
                throw Explain(2);
            }

            if (handle.IsInvalid)
                throw Explain(Marshal.GetLastPInvokeError());

            // versi 1.x bisa dibuka tapi gak bisa dibaca, paketnya jadi ketahan semua
            if (!IsUsableVersion(handle))
            {
                handle.Dispose();
                throw new DriverException(
                    "WinDivert di folder ini bukan versi 2.2",
                    "Ambil lagi WinDivert.dll dan WinDivert64.sys versi 2.2.2, caranya ada di README");
            }

            if (!flags.HasFlag(PortFlags.SendOnly))
            {
                WinDivert.SetParameter(handle, QueueLength, 16_384);
                WinDivert.SetParameter(handle, QueueTime, 2_000);
                WinDivert.SetParameter(handle, QueueSize, 32 * 1024 * 1024);
            }

            return new WinDivertPort(handle);
        }
    }

    private static bool IsUsableVersion(WinDivertHandle handle)
    {
        try
        {
            return WinDivert.GetParameter(handle, VersionMajor, out var major) && major == 2
                && WinDivert.GetParameter(handle, VersionMinor, out var minor) && minor >= 2;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static DriverException Explain(int code) => code switch
    {
        2 or 3 => new(
            $"WinDivert.dll atau WinDivert64.sys tidak ada di {AppContext.BaseDirectory}",
            "Salin kedua file itu ke folder .exe, cara mendapatkannya ada di README. Kalau hilang sendiri, periksa karantina antivirus"),
        5 => new(
            "driver WinDivert butuh hak Administrator",
            "Klik kanan GTPS-GUARD.exe, lalu pilih Run as administrator"),
        577 => new(
            "Windows menolak tanda tangan driver WinDivert, biasanya karena Secure Boot aktif di VPS",
            "Tanyakan ke penyedia VPS soal Secure Boot, atau isi udpFilter.enabled dengan false supaya protect jalan tanpa filter UDP"),
        654 => new(
            "versi WinDivert yang berbeda sedang dipakai program lain",
            "Tutup program itu, atau restart server"),
        1058 => new(
            "layanan driver WinDivert dinonaktifkan di Windows",
            "Jalankan perintah ini sebagai Administrator, lalu coba lagi: sc.exe delete WinDivert"),
        1275 => new(
            "driver WinDivert diblokir Windows atau antivirus",
            "Periksa riwayat perlindungan di Windows Security atau antivirus Anda"),
        1753 => new(
            "layanan Base Filtering Engine di Windows mati",
            "Buka services.msc, nyalakan Base Filtering Engine, lalu coba lagi"),
        _ => new(
            $"driver WinDivert tidak bisa dibuka: {new Win32Exception(code).Message} (kode {code})",
            "Restart server. Kalau tetap gagal, isi udpFilter.enabled dengan false supaya protect jalan tanpa filter UDP")
    };
}
