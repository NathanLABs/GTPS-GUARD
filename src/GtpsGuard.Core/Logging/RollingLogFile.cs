using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GtpsGuard.Logging;

/// <summary>
/// Satu file log per hari, dipecah bila terlalu besar. File lama dihapus menurut umur dan ukuran total.
/// </summary>
public sealed partial class RollingLogFile(Func<LogFileOptions> readOptions, TimeProvider time) : ILineOutput
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private StreamWriter? _writer;
    private string _folder = "";
    private DateOnly _date;
    private int _number;
    private long _length;

    public void WriteLine(string line)
    {
        var options = readOptions();
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var size = Utf8.GetByteCount(line) + Environment.NewLine.Length;

        if (_writer is null || _date != today || _folder != options.Folder)
            Open(options, today, LatestNumber(options.Folder, today));

        if (_length > 0 && _length + size > options.MaxFileBytes)
            Open(options, today, _number + 1);

        _writer!.WriteLine(line);
        _length += size;
    }

    public void Flush() => _writer?.Flush();

    public void Close()
    {
        try
        {
            _writer?.Dispose();
        }
        catch (IOException)
        {
            // Disk bermasalah. Kegagalan ini sudah diketahui pemanggil lewat WriteLine atau Flush.
        }

        _writer = null;
    }

    private void Open(LogFileOptions options, DateOnly date, int number)
    {
        Flush();
        Close();

        Directory.CreateDirectory(options.Folder);
        var path = Path.Combine(options.Folder, NameOf(date, number));
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);

        _writer = new StreamWriter(stream, Utf8);
        _length = stream.Length;
        (_folder, _date, _number) = (options.Folder, date, number);

        DeleteOldFiles(options);
    }

    private void DeleteOldFiles(LogFileOptions options)
    {
        var oldestDate = _date.AddDays(-options.RetentionDays);

        // Selalu sisakan ruang untuk satu file penuh, supaya totalnya tidak pernah melewati batas.
        var room = options.MaxTotalBytes - options.MaxFileBytes;
        var kept = 0L;

        foreach (var file in FindFiles(options.Folder).OrderByDescending(f => f.Date).ThenByDescending(f => f.Number))
        {
            if (file.Date == _date && file.Number == _number)
                continue;

            kept += file.Length;
            if (file.Date < oldestDate || kept > room)
                TryDelete(file.Path);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Sedang dibuka program lain. Dicoba lagi saat file log berikutnya dibuat.
        }
    }

    private static int LatestNumber(string folder, DateOnly date) =>
        FindFiles(folder).Where(f => f.Date == date).Select(f => f.Number).DefaultIfEmpty(1).Max();

    private static List<LogFile> FindFiles(string folder)
    {
        if (!Directory.Exists(folder))
            return [];

        var files = new List<LogFile>();
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
            var match = LogFileName().Match(file.Name);
            if (match.Success && DateOnly.TryParseExact(
                    match.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                var number = match.Groups["number"] is { Success: true } group
                    ? int.Parse(group.Value, CultureInfo.InvariantCulture)
                    : 1;
                files.Add(new LogFile(file.FullName, date, number, file.Length));
            }
        }

        return files;
    }

    private static string NameOf(DateOnly date, int number)
    {
        var suffix = number == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $"_{number}");
        return string.Create(CultureInfo.InvariantCulture, $"gtps-guard-{date:yyyy-MM-dd}{suffix}.log");
    }

    // Hanya nama yang persis buatan kita yang boleh dihapus.
    [GeneratedRegex(@"\Agtps-guard-(?<date>[0-9]{4}-[0-9]{2}-[0-9]{2})(_(?<number>[2-9]|[1-9][0-9]{1,5}))?\.log\z")]
    private static partial Regex LogFileName();

    private sealed record LogFile(string Path, DateOnly Date, int Number, long Length);
}
