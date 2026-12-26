using System.Text;
using GtpsGuard.Configuration;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Configuration;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly string _path;
    private HashSet<int> _rdpPorts = [3389];

    public ConfigStoreTests() => _path = _folder.PathOf("config.json");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void First_start_creates_a_commented_file_that_matches_the_built_in_defaults()
    {
        var startup = Open();

        Assert.Equal(ConfigSource.NewDefault, startup.Source);
        Assert.Empty(startup.Problems);
        Assert.Contains("//", File.ReadAllText(_path));
        Assert.Equivalent(new GuardConfig(), startup.Store?.Current, strict: true);
    }

    [Fact]
    public void Existing_file_is_used_and_left_as_the_owner_wrote_it()
    {
        const string json = """{ "monitor": { "summaryMinutes": 7 } } // milik saya""";
        File.WriteAllText(_path, json);

        var startup = Open();

        Assert.Equal(ConfigSource.File, startup.Source);
        Assert.Equal(7, startup.Store?.Current.Monitor.SummaryMinutes);
        Assert.Equal(json, File.ReadAllText(_path));
    }

    [Fact]
    public void File_saved_with_a_byte_order_mark_is_readable()
    {
        WriteConfig(summaryMinutes: 7, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Assert.Equal(7, Open().Store?.Current.Monitor.SummaryMinutes);
    }

    [Fact]
    public void Invalid_file_without_an_earlier_good_copy_is_refused()
    {
        File.WriteAllText(_path, "{ salah");

        var startup = Open();

        Assert.Null(startup.Store);
        Assert.Single(startup.Problems);
        Assert.Equal("{ salah", File.ReadAllText(_path));
    }

    [Fact]
    public void Invalid_file_after_a_good_run_falls_back_to_the_last_good_copy()
    {
        WriteConfig(summaryMinutes: 7);
        Open();
        File.WriteAllText(_path, "{ salah");

        var startup = Open();

        Assert.Equal(ConfigSource.LastGoodCopy, startup.Source);
        Assert.Equal(7, startup.Store?.Current.Monitor.SummaryMinutes);
        Assert.Single(startup.Problems);
        Assert.Equal("{ salah", File.ReadAllText(_path));
    }

    [Fact]
    public void Missing_file_after_a_good_run_is_restored_from_the_last_good_copy()
    {
        WriteConfig(summaryMinutes: 7);
        Open();
        File.Delete(_path);

        var startup = Open();

        Assert.Equal(ConfigSource.Restored, startup.Source);
        Assert.Equal(7, startup.Store?.Current.Monitor.SummaryMinutes);
        Assert.False(startup.Store?.UsesLastGoodCopy);
        Assert.Contains("7", File.ReadAllText(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void File_saved_as_txt_by_notepad_is_pointed_out_instead_of_replaced(bool ranBefore)
    {
        WriteConfig(summaryMinutes: 7);
        if (ranBefore)
            Open();
        File.Move(_path, _path + ".txt");

        var startup = Open();

        Assert.Equal(ranBefore, startup.Store is not null);
        Assert.Contains("config.json.txt", Assert.Single(startup.Problems).Message);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Folder_of_a_new_config_file_is_created()
    {
        var path = _folder.PathOf(@"baru\lagi\config.json");

        Assert.NotNull(ConfigStore.Open(path, () => _rdpPorts).Store);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Config_that_cannot_be_created_is_reported_as_such()
    {
        File.WriteAllText(_folder.PathOf("penghalang"), "");

        var startup = ConfigStore.Open(_folder.PathOf(@"penghalang\config.json"), () => _rdpPorts);

        Assert.Null(startup.Store);
        Assert.Equal(ConfigSource.NewDefault, startup.Source);
        Assert.Contains("tidak bisa ditulis", Assert.Single(startup.Problems).Message);
    }

    [Fact]
    public void Reload_refuses_a_log_folder_that_cannot_be_used()
    {
        WriteConfig(summaryMinutes: 7);
        var store = OpenStore();
        File.WriteAllText(_folder.PathOf("penghalang"), "");
        File.WriteAllText(_path, """{ "logging": { "directory": "penghalang" } }""");

        var result = store.Reload();

        Assert.Null(result.Config);
        Assert.Equal("logging.directory", Assert.Single(result.Problems).Location);
        Assert.Equal("logs", store.Current.Logging.Directory);
        Assert.Equal("logs", OpenAfterBreaking().Current.Logging.Directory);
    }

    [Fact]
    public void Log_folder_problem_at_start_is_a_warning_and_does_not_block_other_changes()
    {
        File.WriteAllText(_folder.PathOf("penghalang"), "");
        File.WriteAllText(_path, """{ "logging": { "directory": "penghalang" } }""");

        var startup = Open();
        File.WriteAllText(_path, """{ "logging": { "directory": "penghalang" }, "monitor": { "summaryMinutes": 9 } }""");
        var reload = startup.Store!.Reload();

        Assert.Equal("logging.directory", Assert.Single(startup.Problems).Location);
        Assert.Equal(9, reload.Config?.Monitor.SummaryMinutes);
        Assert.Equal("logging.directory", Assert.Single(reload.Problems).Location);
    }

    [Fact]
    public void Checking_the_log_folder_leaves_nothing_behind()
    {
        WriteConfig(summaryMinutes: 7);
        OpenStore();

        Assert.Empty(Directory.GetFiles(_folder.PathOf("logs")));
    }

    [Fact]
    public void Use_of_the_last_good_copy_is_visible_until_a_reload_succeeds()
    {
        WriteConfig(summaryMinutes: 7);
        OpenStore();
        var store = OpenAfterBreaking();
        Assert.True(store.UsesLastGoodCopy);

        store.Reload();
        Assert.True(store.UsesLastGoodCopy);

        WriteConfig(summaryMinutes: 8);
        store.Reload();
        Assert.False(store.UsesLastGoodCopy);
    }

    [Fact]
    public void Unknown_key_is_tolerated_at_start_but_refused_at_reload()
    {
        File.WriteAllText(_path, """{ "fiturVersiBaru": 1, "monitor": { "summaryMinutes": 7 } }""");

        var startup = Open();
        var reload = startup.Store!.Reload();

        Assert.Equal(7, startup.Store.Current.Monitor.SummaryMinutes);
        Assert.Single(startup.Problems);
        Assert.Null(reload.Config);
        Assert.Single(reload.Problems);
    }

    [Fact]
    public void Reload_applies_a_valid_change()
    {
        WriteConfig(summaryMinutes: 7);
        var store = OpenStore();
        WriteConfig(summaryMinutes: 8);

        var result = store.Reload();

        Assert.Empty(result.Problems);
        Assert.Equal(8, result.Config?.Monitor.SummaryMinutes);
        Assert.Equal(8, store.Current.Monitor.SummaryMinutes);
    }

    [Theory]
    [InlineData("{ salah")]
    [InlineData("""{ "monitor": { "summaryMinutes": -1 } }""")]
    [InlineData(null)]
    public void Reload_keeps_the_old_settings_when_the_new_file_is_unusable(string? newContent)
    {
        WriteConfig(summaryMinutes: 7);
        var store = OpenStore();
        if (newContent is null)
            File.Delete(_path);
        else
            File.WriteAllText(_path, newContent);

        var result = store.Reload();

        Assert.Null(result.Config);
        Assert.Single(result.Problems);
        Assert.Equal(7, store.Current.Monitor.SummaryMinutes);
    }

    [Fact]
    public void Restart_after_a_refused_reload_still_runs_with_the_last_accepted_settings()
    {
        WriteConfig(summaryMinutes: 7);
        var store = OpenStore();
        WriteConfig(summaryMinutes: 8);
        store.Reload();
        File.WriteAllText(_path, "{ salah");
        store.Reload();

        Assert.Equal(8, OpenStore().Current.Monitor.SummaryMinutes);
    }

    [Fact]
    public void Reload_checks_the_remote_desktop_port_again()
    {
        WriteConfig(summaryMinutes: 7);
        var store = OpenStore();
        _rdpPorts = [3389, 17091];

        Assert.Null(store.Reload().Config);
    }

    [Fact]
    public void Reload_still_succeeds_when_the_safety_copy_cannot_be_written()
    {
        WriteConfig(summaryMinutes: 7);
        var store = OpenStore();
        File.Delete(_folder.PathOf("config.lastgood.json"));
        Directory.CreateDirectory(_folder.PathOf("config.lastgood.json"));
        WriteConfig(summaryMinutes: 8);

        var result = store.Reload();

        Assert.Equal(8, store.Current.Monitor.SummaryMinutes);
        Assert.NotNull(result.Config);
        Assert.Equal("config.lastgood.json", Assert.Single(result.Problems).Location);
    }

    private ConfigStartup Open() => ConfigStore.Open(_path, () => _rdpPorts);

    private ConfigStore OpenAfterBreaking()
    {
        File.WriteAllText(_path, "{ salah");
        return OpenStore();
    }

    private ConfigStore OpenStore() => Assert.IsType<ConfigStore>(Open().Store);

    private void WriteConfig(int summaryMinutes, Encoding? encoding = null) =>
        File.WriteAllText(
            _path,
            $$"""{ "monitor": { "summaryMinutes": {{summaryMinutes}} } }""",
            encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
}
