using System.Security.AccessControl;
using System.Security.Principal;
using GtpsGuard.Tests.Support;
using GtpsGuard.Windows;

namespace GtpsGuard.Tests.App;

public sealed class SecretStoreTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly SecretStore _store;

    public SecretStoreTests() => _store = new SecretStore(_folder.PathOf("config.secrets.json"));

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Secret_comes_back_but_is_not_readable_in_the_file()
    {
        _store.Write("cert-password", "kucing 🐱 terbang");
        _store.Write("lain", "x");

        Assert.Equal("kucing 🐱 terbang", _store.Read("cert-password"));
        Assert.Equal("kucing 🐱 terbang", new SecretStore(_folder.PathOf("config.secrets.json")).Read("cert-password"));
        Assert.DoesNotContain("kucing", File.ReadAllText(_folder.PathOf("config.secrets.json")));
    }

    [Fact]
    public void Missing_removed_or_damaged_secret_counts_as_not_filled_in()
    {
        Assert.Null(_store.Read("cert-password"));

        _store.Write("cert-password", "a");
        _store.Write("cert-password", "");
        Assert.Null(_store.Read("cert-password"));

        File.WriteAllText(_folder.PathOf("config.secrets.json"), """{ "cert-password": "AAAA" }""");
        Assert.Null(_store.Read("cert-password"));
        File.WriteAllText(_folder.PathOf("config.secrets.json"), "rusak");
        Assert.Null(_store.Read("cert-password"));

        _store.Write("cert-password", "b");
        Assert.Equal("b", _store.Read("cert-password"));
    }

    [Fact]
    public void Key_is_random_per_installation_and_stays_the_same_afterwards()
    {
        using var other = new TempFolder();
        var key = _store.ReadOrCreateKey("cookie-key", _ => Assert.Fail("harusnya tersimpan"));

        Assert.Equal(32, key.Length);
        Assert.Equal(key, new SecretStore(_folder.PathOf("config.secrets.json")).ReadOrCreateKey("cookie-key", _ => { }));
        Assert.NotEqual(key, new SecretStore(other.PathOf("config.secrets.json")).ReadOrCreateKey("cookie-key", _ => { }));
    }

    [Fact]
    public void Key_that_cannot_be_saved_still_works_until_the_restart()
    {
        Exception? problem = null;

        var key = new SecretStore(_folder.PathOf("tidak-ada/config.secrets.json")).ReadOrCreateKey("cookie-key", error => problem = error);

        Assert.Equal(32, key.Length);
        Assert.IsType<DirectoryNotFoundException>(problem);
    }

    [Fact]
    public void Environment_variable_wins()
    {
        const string name = "tes-variabel";
        _store.Write(name, "dari file");
        Environment.SetEnvironmentVariable("GTPSGUARD_TES_VARIABEL", "dari variabel");
        try
        {
            Assert.Equal("dari variabel", _store.Read(name));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GTPSGUARD_TES_VARIABEL", null);
        }

        Assert.Equal("dari file", _store.Read(name));
    }

    [Fact]
    public void Only_administrators_and_the_system_may_open_the_file()
    {
        _store.Write("cert-password", "a");

        var security = new FileInfo(_folder.PathOf("config.secrets.json")).GetAccessControl();
        var allowed = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(rule => rule.IdentityReference.Value).ToHashSet();

        HashSet<string> expected = ["S-1-5-32-544", "S-1-5-18"];
        if (!Machine.IsAdministrator)
            expected.Add(WindowsIdentity.GetCurrent().User!.Value);
        Assert.Equal(expected, allowed);
        Assert.True(security.AreAccessRulesProtected);
    }
}
