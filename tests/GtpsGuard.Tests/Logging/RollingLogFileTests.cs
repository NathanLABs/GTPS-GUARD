using GtpsGuard.Configuration;
using GtpsGuard.Logging;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Logging;

public sealed class RollingLogFileTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 3, 0, 0, TimeSpan.Zero));
    private readonly List<RollingLogFile> _opened = [];
    private LogFileOptions _options;

    public RollingLogFileTests()
    {
        _time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("WIB", TimeSpan.FromHours(7), "WIB", "WIB"));
        _options = new LogFileOptions(_folder.FullPath, MaxFileBytes: 1_000, MaxTotalBytes: 10_000, RetentionDays: 14);
    }

    public void Dispose()
    {
        _opened.ForEach(log => log.Close());
        _folder.Dispose();
    }

    [Fact]
    public void Options_turn_megabytes_and_relative_folders_into_absolute_values()
    {
        var config = new LoggingConfig { Directory = "logs", MaxFileSizeMb = 2, MaxTotalSizeMb = 30, RetentionDays = 5 };

        Assert.Equal(
            new LogFileOptions(@"C:\guard\logs", 2_097_152, 31_457_280, 5),
            LogFileOptions.From(config, @"C:\guard"));
        Assert.Equal(@"D:\log", LogFileOptions.From(config with { Directory = "D:/log" }, @"C:\guard").Folder);
    }

    [Fact]
    public void File_is_named_after_the_local_date()
    {
        _time.SetUtcNow(new DateTimeOffset(2026, 12, 25, 18, 0, 0, TimeSpan.Zero));

        Write(Open(), "satu", "dua");

        Assert.Equal(["gtps-guard-2026-12-26.log"], FileNames());
        Assert.Equal(["satu", "dua"], ReadLines("gtps-guard-2026-12-26.log"));
    }

    [Fact]
    public void New_day_starts_a_new_file()
    {
        var log = Open();
        Write(log, "kemarin");
        _time.Advance(TimeSpan.FromDays(1));
        Write(log, "hari ini");

        Assert.Equal(["kemarin"], ReadLines("gtps-guard-2026-12-25.log"));
        Assert.Equal(["hari ini"], ReadLines("gtps-guard-2026-12-26.log"));
    }

    [Fact]
    public void Full_file_is_followed_by_a_numbered_one_without_losing_lines()
    {
        var lines = Enumerable.Range(1, 25).Select(i => $"{i:D3} " + new string('x', 96)).ToArray();

        Write(Open(), lines);

        var names = new[] { "gtps-guard-2026-12-25.log", "gtps-guard-2026-12-25_2.log", "gtps-guard-2026-12-25_3.log" };
        Assert.Equal(names, FileNames());
        Assert.Equal(lines, names.SelectMany(ReadLines));
        Assert.All(names, name => Assert.InRange(new FileInfo(_folder.PathOf(name)).Length, 1, 1_000));
    }

    [Fact]
    public void Line_longer_than_a_whole_file_is_still_written()
    {
        var huge = new string('x', 5_000);

        Write(Open(), "awal", huge, "akhir");

        Assert.Equal([huge], ReadLines("gtps-guard-2026-12-25_2.log"));
        Assert.Equal(["akhir"], ReadLines("gtps-guard-2026-12-25_3.log"));
    }

    [Fact]
    public void Restart_continues_the_file_of_today()
    {
        var first = Open();
        Write(first, "sebelum");
        first.Close();

        Write(Open(), "sesudah");

        Assert.Equal(["sebelum", "sesudah"], ReadLines("gtps-guard-2026-12-25.log"));
    }

    [Fact]
    public void Restart_after_many_full_files_continues_with_the_next_number()
    {
        CreateFile("gtps-guard-2026-12-25.log", 1_000);
        for (var number = 2; number <= 10; number++)
            CreateFile($"gtps-guard-2026-12-25_{number}.log", 1_000);
        _options = _options with { MaxTotalBytes = 100_000 };

        Write(Open(), "lanjut");

        Assert.Equal(["lanjut"], ReadLines("gtps-guard-2026-12-25_11.log"));
    }

    [Fact]
    public void Files_past_their_retention_are_deleted()
    {
        foreach (var day in new[] { 21, 22, 23, 24 })
            CreateFile($"gtps-guard-2026-12-{day}.log", 10);
        _options = _options with { RetentionDays = 2 };

        Write(Open(), "baru");

        Assert.Equal(
            ["gtps-guard-2026-12-23.log", "gtps-guard-2026-12-24.log", "gtps-guard-2026-12-25.log"],
            FileNames());
    }

    [Fact]
    public void Oldest_files_make_room_so_the_total_stays_below_the_limit()
    {
        foreach (var day in new[] { 20, 21, 22, 23 })
            CreateFile($"gtps-guard-2026-12-{day}.log", 900);
        _options = _options with { MaxTotalBytes = 3_000 };

        Write(Open(), "baru");

        Assert.Equal(
            ["gtps-guard-2026-12-22.log", "gtps-guard-2026-12-23.log", "gtps-guard-2026-12-25.log"],
            FileNames());
    }

    [Fact]
    public void Files_that_are_not_our_logs_are_never_deleted()
    {
        string[] others =
        [
            "catatan.txt", "gtps-guard-2020-01-01.log.bak", "gtps-guard-2020-13-45.log",
            "gtps-guard-lama.log", "server-gtps-guard-2020-01-01.log", "gtps-guard-2020-01-01_x.log"
        ];
        foreach (var name in others)
            CreateFile(name, 50_000);

        Write(Open(), "baru");

        Assert.Equal(others.Append("gtps-guard-2026-12-25.log").Order(StringComparer.Ordinal), FileNames());
    }

    [Fact]
    public void Old_file_locked_by_another_program_does_not_stop_logging()
    {
        CreateFile("gtps-guard-2026-01-01.log", 10);
        CreateFile("gtps-guard-2026-01-02.log", 10);
        CreateFile("gtps-guard-2026-12-24.log", 10);
        _options = _options with { RetentionDays = 1 };
        using (new FileStream(_folder.PathOf("gtps-guard-2026-01-01.log"), FileMode.Open, FileAccess.Read, FileShare.None))
            Write(Open(), "baru");

        Assert.Equal(
            ["gtps-guard-2026-01-01.log", "gtps-guard-2026-12-24.log", "gtps-guard-2026-12-25.log"], FileNames());
    }

    [Fact]
    public void Days_without_a_log_do_not_count()
    {
        CreateFile("gtps-guard-2026-10-01.log", 10);
        CreateFile("gtps-guard-2026-10-02.log", 10);
        CreateFile("gtps-guard-2026-12-24.log", 10);
        _options = _options with { RetentionDays = 2 };

        Write(Open(), "baru");

        Assert.Equal(
            ["gtps-guard-2026-10-02.log", "gtps-guard-2026-12-24.log", "gtps-guard-2026-12-25.log"],
            FileNames());
    }

    [Fact]
    public void Clock_that_is_wrong_for_a_while_does_not_wipe_the_history()
    {
        foreach (var day in new[] { 22, 23, 24 })
            CreateFile($"gtps-guard-2026-12-{day}.log", 10);
        var log = Open();
        Write(log, "normal");

        _time.SetUtcNow(new DateTimeOffset(2027, 6, 1, 3, 0, 0, TimeSpan.Zero));
        Write(log, "jam salah", new string('x', 990));
        _time.Advance(TimeSpan.FromDays(1));
        Write(log, "masih salah");

        Assert.Equal(7, FileNames().Count());
        Assert.Contains("gtps-guard-2026-12-22.log", FileNames());
    }

    [Fact]
    public void Lower_limits_after_a_reload_clean_up_at_once()
    {
        foreach (var day in new[] { 20, 21, 22, 23 })
            CreateFile($"gtps-guard-2026-12-{day}.log", 900);
        var log = Open();
        Write(log, "sebelum");
        Assert.Equal(5, FileNames().Count());

        _options = _options with { MaxTotalBytes = 2_000 };
        Write(log, "sesudah");

        Assert.Equal(["gtps-guard-2026-12-23.log", "gtps-guard-2026-12-25.log"], FileNames());
        Assert.Equal(["sebelum", "sesudah"], ReadLines("gtps-guard-2026-12-25.log"));
    }

    [Fact]
    public void Lowest_number_of_a_day_is_deleted_first()
    {
        CreateFile("gtps-guard-2026-12-24.log", 900);
        CreateFile("gtps-guard-2026-12-24_2.log", 900);
        CreateFile("gtps-guard-2026-12-24_10.log", 900);
        _options = _options with { MaxTotalBytes = 2_000 };

        Write(Open(), "baru");

        Assert.Equal(["gtps-guard-2026-12-24_10.log", "gtps-guard-2026-12-25.log"], FileNames());
    }

    [Fact]
    public void Half_written_line_from_a_crash_does_not_swallow_the_next_one()
    {
        File.WriteAllText(_folder.PathOf("gtps-guard-2026-12-25.log"), "utuh\r\nterpot");

        Write(Open(), "baru");

        Assert.Equal(["utuh", "terpot", "baru"], ReadLines("gtps-guard-2026-12-25.log"));
    }

    [Fact]
    public void Folder_change_applies_to_the_next_line_and_the_folder_is_created()
    {
        var log = Open();
        Write(log, "lama");
        var other = Path.Combine(_folder.FullPath, "a", "b");
        _options = _options with { Folder = other };

        Write(log, "baru");

        Assert.Equal(["lama"], ReadLines("gtps-guard-2026-12-25.log"));
        Assert.Equal(["baru"], ReadLines(Path.Combine(other, "gtps-guard-2026-12-25.log")));
    }

    private RollingLogFile Open()
    {
        var log = new RollingLogFile(() => _options, _time);
        _opened.Add(log);
        return log;
    }

    private static void Write(RollingLogFile log, params string[] lines)
    {
        foreach (var line in lines)
            log.WriteLine(line);
        log.Flush();
    }

    private void CreateFile(string name, int length) => File.WriteAllBytes(_folder.PathOf(name), new byte[length]);

    private IEnumerable<string> FileNames() =>
        Directory.GetFiles(_folder.FullPath).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal);

    private string[] ReadLines(string name)
    {
        using var stream = new FileStream(_folder.PathOf(name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new StreamReader(stream).ReadToEnd().Split(Environment.NewLine)[..^1];
    }
}
