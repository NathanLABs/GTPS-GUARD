using GtpsGuard.Bans;
using GtpsGuard.Commands;
using GtpsGuard.Configuration;
using GtpsGuard.Net;
using GtpsGuard.Protection;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.Commands;

public sealed class ProtectionCommandTests : IDisposable
{
    private static readonly CheckResult Fine = new("Administrator", CheckOutcome.Passed, "ya", IsRequired: true);

    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new();
    private readonly StateStore _state;
    private readonly BanList _bans;
    private readonly ModeController _modes;
    private readonly AccessRules _access;
    private readonly List<CheckResult> _checks = [Fine];

    private GuardConfig _config = new();
    private IReadOnlyList<string> _stillBlocking = [];
    private string _trouble = "";

    public ProtectionCommandTests()
    {
        _state = StateStore.Open(_folder.PathOf("config.state.json"), out _);
        _bans = new BanList(() => _config.Ban, _time);
        _modes = new ModeController(() => _config, default, _state, _time, new ListLogger<ModeController>());
        _access = new AccessRules(() => _config, _state, _bans);
    }

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Under_attack_mode_is_shown_and_changed()
    {
        var attack = new AttackMode(() => _config, _state);
        var command = new AttackCommand(attack, () => _config, () => _modes.Current);
        _config = _config with { Web = new WebConfig { Enabled = true } };

        Assert.Contains("menyala sendiri saat web diserang", command.Execute([]));
        Assert.Contains("baru berlaku setelah mode protect", command.Execute(["ON"]));
        Assert.True(attack.IsActive);
        _modes.Switch(GuardMode.Protect);
        Assert.Equal("Under Attack Mode menyala terus, sesuai pilihan Anda.", command.Execute([]));
        Assert.Equal("Under Attack Mode mati, dan tidak akan menyala sendiri.", command.Execute(["off"]));
        Assert.StartsWith("Under Attack Mode menyala sendiri", command.Execute(["auto"]));
        Assert.StartsWith("Tulis attack on", command.Execute(["nyala"]));
        Assert.StartsWith("Tulis attack on", command.Execute(["on", "terus"]));

        _config = _config with { Web = new WebConfig() };
        Assert.Contains("web.enabled", command.Execute(["on"]));
    }

    [Fact]
    public void Mode_shows_the_current_mode()
    {
        Assert.Contains("monitor", Mode());
        _modes.Switch(GuardMode.Protect);

        Assert.Contains("protect", Mode());
        Assert.Contains("confirm", Mode());
    }

    [Fact]
    public void Protect_asks_for_a_confirmation_within_five_minutes()
    {
        var answer = Mode("protect");

        Assert.Equal(GuardMode.Protect, _modes.Current);
        Assert.Contains("confirm", answer);
        Assert.Contains("5 menit", answer);
    }

    [Fact]
    public void Protect_is_refused_with_every_reason_and_its_solution()
    {
        _checks.Add(new("Driver", CheckOutcome.Failed, "file tidak ada", "salin filenya", IsRequired: true));
        _checks.Add(new("Server game", CheckOutcome.Failed, "belum menyala", "nyalakan dulu"));
        _checks.Add(new("Firewall", CheckOutcome.Warning, "mati", "periksa", IsRequired: true));

        var answer = Mode("protect");

        Assert.Equal(GuardMode.Monitor, _modes.Current);
        Assert.Contains("ditolak", answer);
        Assert.Contains("file tidak ada", answer);
        Assert.Contains("salin filenya", answer);
        Assert.DoesNotContain("Server game", answer);
        Assert.DoesNotContain("Firewall", answer);
    }

    [Fact]
    public void Monitor_can_always_be_chosen()
    {
        _modes.Switch(GuardMode.Protect);
        _checks.Add(new("Driver", CheckOutcome.Failed, "file tidak ada", IsRequired: true));

        Mode("MONITOR");

        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Unknown_mode_changes_nothing()
    {
        Assert.Contains("mode protect", Mode("galak"));
        Assert.Equal(GuardMode.Monitor, _modes.Current);
    }

    [Fact]
    public void Confirm_answers_what_happened()
    {
        Assert.Contains("mode protect", Confirm());

        _modes.Switch(GuardMode.Protect);
        Assert.Contains("dijalankan ulang", Confirm());
        Assert.Null(_modes.ConfirmTimeLeft);

        Assert.Contains("sudah", Confirm());
    }

    [Fact]
    public void Protection_that_does_not_work_cannot_be_confirmed()
    {
        _trouble = "filter UDP tidak jalan: driver tidak ada. Salin drivernya";
        Assert.Contains("driver tidak ada", Mode("protect"));

        var answer = Confirm();

        Assert.Contains("Belum bisa dikonfirmasi", answer);
        Assert.Contains("driver tidak ada", answer);
        Assert.NotNull(_modes.ConfirmTimeLeft);
    }

    [Fact]
    public void Choices_that_cannot_be_saved_are_admitted()
    {
        Directory.CreateDirectory(_folder.PathOf("config.state.json"));

        Assert.Contains("hilang setelah restart", Mode("protect"));
        Assert.Contains("hilang setelah restart", Confirm());
        Assert.Contains("hilang setelah restart", Panic());
        Assert.Contains("hilang setelah restart", Mode("monitor"));
    }

    [Fact]
    public void Panic_reports_success_only_when_nothing_blocks_any_more()
    {
        _modes.Switch(GuardMode.Protect);

        Assert.Contains("sudah dimatikan", Panic());
        Assert.Equal(GuardMode.Monitor, _modes.Current);
        Assert.Equal(GuardMode.Monitor, _state.Current.ChosenMode);

        _stillBlocking = ["3 aturan firewall belum terhapus"];
        var answer = Panic();
        Assert.Contains("3 aturan firewall belum terhapus", answer);
        Assert.DoesNotContain("sudah dimatikan", answer);
    }

    [Fact]
    public void Panic_mentions_the_bans_that_would_come_back_with_protect()
    {
        Ban("203.0.113.7");

        Assert.Contains("1 ban", Panic());
    }

    [Fact]
    public void Ban_uses_the_ladder_or_the_given_minutes()
    {
        Assert.Contains("10 menit", Ban("203.0.113.7"));
        Assert.Contains("45 menit", Ban("203.0.113.0/24", "45"));

        Assert.Equal(["203.0.113.0/24", "203.0.113.7"], _bans.Active.Select(b => b.Target.ToString()).Order());
        Assert.True(IsBlocked("203.0.113.200"));
    }

    [Fact]
    public void Ban_while_only_watching_says_that_it_does_not_block_yet()
    {
        Assert.Contains("baru berlaku", Ban("203.0.113.7"));

        _modes.Switch(GuardMode.Protect);
        Assert.DoesNotContain("baru berlaku", Ban("203.0.113.8"));
    }

    [Theory]
    [InlineData("203.0.113")]
    [InlineData("0.0.0.0/0")]
    [InlineData("203.0.113.7", "0")]
    [InlineData("203.0.113.7", "banyak")]
    [InlineData("203.0.113.7", "43201")]
    [InlineData("203.0.113.7", "10", "lagi")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void Ban_that_makes_no_sense_is_refused(params string[] arguments)
    {
        Ban(arguments);

        Assert.Empty(_bans.Active);
    }

    [Fact]
    public void Ban_of_an_allowed_address_is_refused()
    {
        _config = new GuardConfig { Access = new AccessConfig { Whitelist = [Range("203.0.113.7")] } };
        _access.Refresh();

        Assert.Contains("whitelist", Ban("203.0.113.7"));
        Assert.Empty(_bans.Active);
    }

    [Fact]
    public void Ban_without_an_address_lists_the_running_bans()
    {
        Assert.Contains("Tidak ada", Ban());
        Ban("203.0.113.7");
        _time.Advance(TimeSpan.FromMinutes(4));

        var list = Ban();

        Assert.Contains("203.0.113.7", list);
        Assert.Contains("6 menit", list);
    }

    [Fact]
    public void Unban_lifts_the_ban_at_once()
    {
        Ban("203.0.113.7");
        Assert.True(IsBlocked("203.0.113.7"));

        Assert.Contains("203.0.113.7", Unban("203.0.113.7"));

        Assert.False(IsBlocked("203.0.113.7"));
    }

    [Fact]
    public void Unban_explains_why_an_address_stays_blocked()
    {
        _config = new GuardConfig { Access = new AccessConfig { Blacklist = [Range("198.51.100.0/24")] } };
        _access.Refresh();
        Ban("203.0.113.0/24");

        Assert.Contains("unban 203.0.113.0/24", Unban("203.0.113.7"));
        Assert.Contains("access.blacklist", Unban("198.51.100.4"));
        Assert.Contains("tidak sedang diban", Unban("192.0.2.1"));
        Assert.Contains("unban", Unban());
        Assert.Contains("bukan alamat", Unban("pemain"));
    }

    [Fact]
    public void Whitelist_can_be_extended_and_shortened()
    {
        Ban("203.0.113.7");

        Whitelist("add", "203.0.113.7");
        Assert.False(IsBlocked("203.0.113.7"));
        Assert.Contains("203.0.113.7", Whitelist());
        Assert.Contains("sudah ada", Whitelist("add", "203.0.113.7"));

        Whitelist("remove", "203.0.113.7");
        Assert.True(IsBlocked("203.0.113.7"));
        Assert.Contains("kosong", Whitelist());
    }

    [Fact]
    public void Whitelist_from_the_config_is_shown_but_not_changed()
    {
        _config = new GuardConfig { Access = new AccessConfig { Whitelist = [Range("203.0.113.0/24")] } };
        _access.Refresh();

        Assert.Contains("access.whitelist", Whitelist());
        Assert.Contains("access.whitelist", Whitelist("remove", "203.0.113.0/24"));
        Assert.Contains("tidak ada di whitelist", Whitelist("remove", "192.0.2.1"));
    }

    [Fact]
    public void Whitelist_names_the_wider_entry_that_still_covers_an_address()
    {
        _config = new GuardConfig { Access = new AccessConfig { Whitelist = [Range("192.0.2.5")] } };
        _access.Refresh();
        Whitelist("add", "203.0.113.0/24");

        Assert.Contains("203.0.113.0/24", Whitelist("remove", "203.0.113.7"));

        _state.Change(s => s with { Whitelist = [.. s.Whitelist, Range("192.0.2.5")] });
        Assert.Contains("access.whitelist", Whitelist("remove", "192.0.2.5"));
        Assert.DoesNotContain(Range("192.0.2.5"), _state.Current.Whitelist);
    }

    [Fact]
    public void Network_is_only_allowed_when_all_of_it_is()
    {
        Whitelist("add", "198.51.100.0");
        Whitelist("add", "198.51.100.255");

        Assert.DoesNotContain("sudah ada", Whitelist("add", "198.51.100.0/24"));
        Assert.Contains("sudah ada", Whitelist("add", "198.51.100.9"));
    }

    [Theory]
    [InlineData("add")]
    [InlineData("add", "203.0.113")]
    [InlineData("add", "0.0.0.0/0")]
    [InlineData("tambah", "203.0.113.7")]
    [InlineData("add", "203.0.113.7", "lagi")]
    public void Whitelist_command_that_makes_no_sense_changes_nothing(params string[] arguments)
    {
        Whitelist(arguments);

        Assert.Empty(_state.Current.Whitelist);
    }

    [Fact]
    public void Whitelist_has_a_limit()
    {
        _state.Change(s => s with { Whitelist = [.. Enumerable.Range(0, 5_000).Select(i => Range($"10.0.{i / 256}.{i % 256}"))] });

        Assert.Contains("penuh", Whitelist("add", "203.0.113.7"));
    }

    [Fact]
    public void Selftest_shows_every_check_with_its_result()
    {
        _checks.Add(new("Driver", CheckOutcome.Failed, "file tidak ada", "salin filenya", IsRequired: true));
        _checks.Add(new("Firewall", CheckOutcome.Warning, "mati", "periksa"));

        var lines = new SelftestCommand(() => _checks).Execute([]).Split(Environment.NewLine);

        Assert.Contains(lines, line => line.StartsWith("LULUS") && line.Contains("Administrator"));
        Assert.Contains(lines, line => line.StartsWith("GAGAL") && line.Contains("file tidak ada"));
        Assert.Contains(lines, line => line.StartsWith("PERHATIAN") && line.Contains("mati"));
        Assert.Contains(lines, line => line.Contains("salin filenya"));
        Assert.Contains("mode protect", lines[^1]);
    }

    private string Mode(params string[] arguments) =>
        new ModeCommand(_modes, new ProtectGate(_modes, () => _checks), () => _trouble).Execute(arguments);

    private string Confirm() => new ConfirmCommand(_modes, () => _trouble).Execute([]);

    private string Panic() =>
        new PanicCommand(_modes, _bans, () => _stillBlocking, patience: TimeSpan.FromMilliseconds(50)).Execute([]);

    private string Ban(params string[] arguments) =>
        new BanCommand(_bans, _access, () => _modes.Current).Execute(arguments);

    private string Unban(params string[] arguments) => new UnbanCommand(_bans, _access, () => _config).Execute(arguments);

    private string Whitelist(params string[] arguments) =>
        new WhitelistCommand(_state, _access, () => _config).Execute(arguments);

    private bool IsBlocked(string address) => _access.Current.Blocked.Contains(Range(address).First);

    private static AddressRange Range(string text)
    {
        Assert.True(AddressRange.TryParse(text, out var range, out var problem), problem);
        return range;
    }
}
