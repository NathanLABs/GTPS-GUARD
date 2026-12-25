using System.Globalization;

namespace GtpsGuard;

/// <summary>Angka dan lama waktu untuk ditampilkan ke pemilik server.</summary>
public static class Wording
{
    // Dibuat sendiri supaya tampilannya sama di semua Windows, apa pun pengaturan bahasanya.
    private static readonly NumberFormatInfo Indonesian = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ","
    };

    public static string Whole(double value) => value.ToString("N0", Indonesian);

    public static string OneDecimal(double value) => value.ToString("N1", Indonesian);

    /// <summary>Paling banyak dua satuan, contoh "3 menit 20 detik".</summary>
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
