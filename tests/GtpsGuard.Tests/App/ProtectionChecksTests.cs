using GtpsGuard.Configuration;
using GtpsGuard.Filtering;
using GtpsGuard.Protection;
using GtpsGuard.Tests.App.Filtering;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.App;

public sealed class ProtectionChecksTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeDriver _driver = new();
    private readonly FakeFirewall _firewall = new();

    private bool _isAdministrator = true;
    private HashSet<int> _openPorts = [17091];
    private HashSet<int> _rdpPorts = [3389];
    private List<CheckResult> _web = [];

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Healthy_server_passes_everything()
    {
        Assert.All(Run(), check => Assert.Equal(CheckOutcome.Passed, check.Outcome));
        Assert.Equal("false", Assert.Single(_driver.History).Filter);
        Assert.True(_driver.Latest.IsReleased);
    }

    [Fact]
    public void Missing_administrator_rights_and_driver_stop_protect()
    {
        _isAdministrator = false;
        _driver.Error = new DriverException("file tidak ada", "salin filenya");

        var required = Run().Where(c => c is { IsRequired: true, Outcome: CheckOutcome.Failed }).ToList();

        Assert.Equal(["Administrator", "Filter UDP"], required.Select(c => c.Name));
        Assert.Equal("salin filenya", required[1].Solution);
    }

    [Fact]
    public void Checks_for_the_web_are_part_of_the_list()
    {
        _web = [new CheckResult("Proxy web", CheckOutcome.Failed, "port dipakai", "pindahkan", IsRequired: true)];

        Assert.Equal("pindahkan", Find("Proxy web").Solution);
    }

    [Fact]
    public void Silent_game_server_is_only_a_warning()
    {
        _openPorts = [];

        Assert.Equal(CheckOutcome.Warning, Find("Server game").Outcome);
    }

    [Fact]
    public void Remote_desktop_port_that_was_moved_onto_a_game_port_stops_protect()
    {
        _rdpPorts = [3389, 17091];

        Assert.Equal((CheckOutcome.Failed, true), (Find("Remote Desktop").Outcome, Find("Remote Desktop").IsRequired));

        _rdpPorts = [443];
        Assert.Equal(CheckOutcome.Failed, Find("Remote Desktop").Outcome);
    }

    [Theory]
    [InlineData(true, CheckOutcome.Warning)]
    [InlineData(false, CheckOutcome.Failed)]
    public void Firewall_that_is_off_only_stops_protect_when_nothing_else_can_block(bool hasFilter, CheckOutcome expected)
    {
        _firewall.State = _firewall.State with { ProfilesInUse = new Dictionary<string, bool> { ["Public"] = false } };

        var check = Find("Windows Firewall", $$"""{ "udpFilter": { "enabled": {{(hasFilter ? "true" : "false")}} } }""");

        Assert.Equal(expected, check.Outcome);
        Assert.Contains("Remote Desktop", check.Solution);
    }

    [Fact]
    public void Driver_is_left_alone_when_the_filter_is_turned_off()
    {
        Assert.Equal(CheckOutcome.Warning, Find("Filter UDP", """{ "udpFilter": { "enabled": false } }""").Outcome);
        Assert.Empty(_driver.History);
    }

    [Fact]
    public void Unreadable_firewall_is_explained()
    {
        _firewall.Error = new IOException("layanan mati");

        Assert.Contains("layanan mati", Find("Windows Firewall").Detail);
    }

    private CheckResult Find(string name, string config = "{}") => Assert.Single(Run(config), check => check.Name == name);

    private IReadOnlyList<CheckResult> Run(string config = "{}")
    {
        File.WriteAllText(_folder.PathOf("config.json"), config);
        var store = ConfigStore.Open(_folder.PathOf("config.json"), () => new HashSet<int> { 3389 }).Store!;
        return new ProtectionChecks(store, _driver, _firewall, () => _isAdministrator, () => _openPorts, () => _rdpPorts, () => _web).Run();
    }
}
