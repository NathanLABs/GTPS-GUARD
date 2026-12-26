using System.Runtime.InteropServices;

namespace GtpsGuard.Windows;

internal static partial class CrashDialogs
{
    private const uint FailCriticalErrors = 0x0001;
    private const uint NoGeneralProtectionFaultBox = 0x0002;

    // kotak pesan crash bikin proses gantung, paket yang ketahan ikut gantung
    public static void Disable() => SetErrorMode(FailCriticalErrors | NoGeneralProtectionFaultBox);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SetErrorMode(uint mode);
}
