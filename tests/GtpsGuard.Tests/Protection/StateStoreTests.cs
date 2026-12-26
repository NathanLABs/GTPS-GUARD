using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.Protection;

public sealed class StateStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly string _path;

    public StateStoreTests() => _path = _folder.PathOf("config.state.json");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void First_start_has_nothing_confirmed_and_writes_nothing()
    {
        var store = StateStore.Open(_path, out var problems);

        Assert.Empty(problems);
        Assert.False(store.IsDamaged);
        Assert.Null(store.Current.ChosenMode);
        Assert.Empty(store.Current.ConfirmedLimits);
        Assert.Empty(store.Current.Whitelist);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Changes_are_still_there_after_a_restart()
    {
        var store = StateStore.Open(_path, out _);
        Assert.Null(store.Change(s => s with { ConfirmedLimits = "2000", Whitelist = [Range("203.0.113.7"), Range("2001:db8::/32")] }));
        Assert.Null(store.Change(s => s with { ChosenMode = GuardMode.Protect, ConfigModeThen = GuardMode.Monitor }));

        var reopened = StateStore.Open(_path, out var problems).Current;

        Assert.Empty(problems);
        Assert.Equal("2000", reopened.ConfirmedLimits);
        Assert.Equal(GuardMode.Protect, reopened.ChosenMode);
        Assert.Equal(GuardMode.Monitor, reopened.ConfigModeThen);
        Assert.Equal(["203.0.113.7", "2001:db8::/32"], reopened.Whitelist.Select(r => r.ToString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ rusak")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{ "chosenMode": "galak" }""")]
    [InlineData("""{ "chosenMode": 1 }""")]
    [InlineData("""{ "chosenMode": "protect", "whitelist": ["203.0.113"] }""")]
    [InlineData("""{ "chosenMode": "protect", "whitelist": null }""")]
    public void Damaged_file_is_noticed_and_nothing_in_it_is_trusted(string content)
    {
        File.WriteAllText(_path, content);

        var store = StateStore.Open(_path, out var problems);

        Assert.True(store.IsDamaged);
        Assert.Null(store.Current.ChosenMode);
        Assert.Contains("config.state.json", Assert.Single(problems).Location);

        Assert.Null(store.Change(s => s with { ChosenMode = GuardMode.Monitor }));
        Assert.False(store.IsDamaged);
    }

    [Fact]
    public void Damaged_file_is_kept_aside_before_it_is_overwritten()
    {
        const string Content = """{ "whitelist": ["203.0.113.7", "198.51.100.4" }""";
        File.WriteAllText(_path, Content);
        var store = StateStore.Open(_path, out var problems);
        Assert.Contains("config.state.rusak.json", Assert.Single(problems).Message);

        store.Change(s => s with { ChosenMode = GuardMode.Monitor });
        store.Change(s => s with { ChosenMode = GuardMode.Protect });

        Assert.Equal(Content, File.ReadAllText(_folder.PathOf("config.state.rusak.json")));
    }

    [Fact]
    public async Task File_that_is_briefly_in_use_is_read_a_moment_later()
    {
        StateStore.Open(_path, out _).Change(s => s with { ConfirmedLimits = "2000" });
        var locked = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Delay(300, TestContext.Current.CancellationToken).ContinueWith(_ => locked.Dispose(), TaskScheduler.Default);

        var store = StateStore.Open(_path, out var problems);
        await release;

        Assert.Empty(problems);
        Assert.Equal("2000", store.Current.ConfirmedLimits);
    }

    [Fact]
    public void Change_that_cannot_be_saved_still_works_until_the_next_restart()
    {
        Directory.CreateDirectory(_path);
        var store = StateStore.Open(_path, out _);

        var problem = store.Change(s => s with { ChosenMode = GuardMode.Monitor });

        Assert.NotNull(problem);
        Assert.Equal(GuardMode.Monitor, store.Current.ChosenMode);
    }

    private static AddressRange Range(string text)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return range;
    }
}
