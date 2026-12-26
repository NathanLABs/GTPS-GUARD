using System.Globalization;

namespace GtpsGuard;

public static class Wording
{
    // kode error windows, dari winerror.h
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int HandleDiskFull = 39;
    private const int FileExists = 80;
    private const int DiskFull = 112;
    private const int AlreadyExists = 183;

    private static readonly NumberFormatInfo Indonesian = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ","
    };

    public static string Whole(double value) => value.ToString("N0", Indonesian);

    public static string OneDecimal(double value) => value.ToString("N1", Indonesian);

    public static string Reason(Exception error) => error switch
    {
        DirectoryNotFoundException => "drive atau foldernya tidak ada",
        UnauthorizedAccessException => "aksesnya ditolak Windows",
        IOException => (error.HResult & 0xFFFF) switch
        {
            SharingViolation or LockViolation => "sedang dibuka program lain",
            HandleDiskFull or DiskFull => "disk penuh",
            FileExists or AlreadyExists => "sudah ada file dengan nama itu",
            _ => error.Message
        },
        _ => error.Message
    };

    // sisa 4:59,98 itu buat orang ya 5 menit
    public static string TimeLeft(TimeSpan left) => Duration(TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds)));

    public static string Duration(TimeSpan duration)
    {
        (int Count, string Unit)[] parts =
        [
            (duration.Days, "hari"), (duration.Hours, "jam"), (duration.Minutes, "menit"), (duration.Seconds, "detik")
        ];

        var shown = parts.SkipWhile(p => p.Count == 0).Take(2).Where(p => p.Count > 0).ToList();
        return shown.Count == 0 ? "0 detik" : string.Join(' ', shown.Select(p => $"{p.Count} {p.Unit}"));
    }
}
