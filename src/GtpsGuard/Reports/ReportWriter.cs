using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using GtpsGuard.Configuration;
using GtpsGuard.Reports;

namespace GtpsGuard.Reports;

internal sealed record ReportParts(
    Func<string> ReadStatus, Func<string> RunSelftest, Func<IEnumerable<(string Text, string Replacement)>> ReadPrivateWords);

internal sealed class ReportWriter(ConfigStore config, ReportParts parts, TimeProvider time)
{
    private const int LargestLog = 2 * 1024 * 1024;
    private const int MostLogs = 3;

    public string Create()
    {
        var folder = Path.Combine(Path.GetDirectoryName(config.FilePath)!, "laporan");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"laporan-{time.GetLocalNow():yyyy-MM-dd-HHmmss}.zip"));
        var masker = new TextMasker(
        [
            .. parts.ReadPrivateWords(),
            (Environment.MachineName, "[nama-komputer]"),
            (Environment.UserName, "[pengguna]")
        ]);

        using var zip = new ZipArchive(new FileStream(path, FileMode.CreateNew), ZipArchiveMode.Create);
        Add(zip, "ringkasan.txt", masker.Clean(DescribeEverything()));
        foreach (var file in (string[])[config.FilePath, Path.ChangeExtension(config.FilePath, ".state.json")])
        {
            if (File.Exists(file))
                Add(zip, Path.GetFileName(file), masker.Clean(ReadEnd(file)));
        }

        foreach (var log in FindLogs())
            Add(zip, $"log/{log.Name}", masker.Clean(ReadEnd(log.FullName)));
        return path;
    }

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        writer.Write(text);
    }

    // lognya masih dibuka penulisnya, jadi jangan minta dibuka sendirian
    private static string ReadEnd(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        file.Seek(-Math.Min(file.Length, LargestLog), SeekOrigin.End);
        using var reader = new StreamReader(file, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private IEnumerable<FileInfo> FindLogs()
    {
        var folder = new DirectoryInfo(config.LogFile.Folder);
        return folder.Exists
            ? folder.EnumerateFiles("gtps-guard-*.log").OrderByDescending(file => file.LastWriteTimeUtc).Take(MostLogs)
            : [];
    }

    private string DescribeEverything() => string.Join(Environment.NewLine,
    [
        $"GTPS-GUARD {AppVersion.Text}",
        string.Create(CultureInfo.InvariantCulture, $"Dibuat {time.GetLocalNow():yyyy-MM-dd HH:mm:ss zzz}"),
        $"Windows: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})",
        $".NET: {RuntimeInformation.FrameworkDescription}",
        $"Prosesor: {Environment.ProcessorCount} inti",
        $"Memori: {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024} MB, dipakai GTPS-GUARD {Environment.WorkingSet / 1024 / 1024} MB",
        $"Administrator: {(Environment.IsPrivilegedProcess ? "ya" : "tidak")}",
        "",
        "== status",
        Try(parts.ReadStatus),
        "",
        "== selftest",
        Try(parts.RunSelftest),
        ""
    ]);

    // laporan justru dibuat pas ada yang rusak, jadi satu bagian gagal jangan ngegagalin semuanya
    private static string Try(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception error)
        {
            return error.ToString();
        }
    }
}
