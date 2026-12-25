namespace GtpsGuard.Logging;

/// <summary>Tujuan akhir baris log. Hanya dipanggil dari satu thread.</summary>
public interface ILineOutput
{
    void WriteLine(string line);

    void Flush();

    /// <summary>Melepas file atau console. <see cref="WriteLine"/> berikutnya membukanya lagi dari awal.</summary>
    void Close();
}
