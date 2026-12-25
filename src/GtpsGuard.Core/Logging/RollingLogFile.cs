using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GtpsGuard.Logging;

public sealed partial class RollingLogFile(Func<LogFileOptions> readOptions, TimeProvider time) : ILineOutput
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private StreamWriter? _writer;
    private LogFileOptions? _options;
    private DateOnly _date;
    private int _number;
    private long _length;

    public void WriteLine(string line)
    {
        var options = readOptions();
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var size = Utf8.GetByteCount(line) + Environment.NewLine.Length;

        if (_writer is null || _date != today || _options != options)
            Open(options, today, LatestNumber(options.Folder, today));

        if (_length > 0 && _length + size > options.MaxFileBytes)
            Open(options, today, _number + 1);

        _writer!.WriteLine(line);
        _length += size;
    }

    public void Flush() => _writer?.Flush();

    public void Close()
    {
        var writer = _writer;
        _writer = null;
        writer?.Dispose();
    }

    private void Open(LogFileOptions options, DateOnly date, int number)
    {
        Flush();
        Close();

        Directory.CreateDirectory(options.Folder);
        var path = Path.Combine(options.Folder, NameOf(date, number));
        var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        _writer = new StreamWriter(stream, Utf8);

        if (EndsMidLine(stream))
            stream.Write(Utf8.GetBytes(Environment.NewLine));

        _length = stream.Length;
        (_options, _date, _number) = (options, date, number);

        DeleteOldFiles(options);
    }

    private static bool EndsMidLine(FileStream stream)
    {
        if (stream.Length == 0)
            return false;

        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() != '\n';
    }

    private void DeleteOldFiles(LogFileOptions options)
    {
        var others = FindFiles(options.Folder)
            .Where(f => f.Date != _date || f.Number != _number)
            .OrderByDescending(f => f.Date)
            .ThenByDescending(f => f.Number)
            .ToList();
        if (others.Count == 0)
            return;

        // jam server bisa loncat, jadi umurnya dihitung dari log terakhir
        var newest = others[0].Date.AddDays(1);
        var oldestDate = (newest < _date ? newest : _date).AddDays(-options.RetentionDays);

        // sisain tempat buat 1 file penuh
        var room = options.MaxTotalBytes - options.MaxFileBytes;
        var kept = 0L;

        foreach (var file in others)
        {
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
            // lagi dibuka program lain, coba lagi nanti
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

    [GeneratedRegex(@"\Agtps-guard-(?<date>[0-9]{4}-[0-9]{2}-[0-9]{2})(_(?<number>[2-9]|[1-9][0-9]{1,5}))?\.log\z")]
    private static partial Regex LogFileName();

    private sealed record LogFile(string Path, DateOnly Date, int Number, long Length);
}
