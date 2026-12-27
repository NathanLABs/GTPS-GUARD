using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using GtpsGuard.Tests.App.Web;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.App;

public sealed class ApplicationTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private string _configPath;

    public ApplicationTests() => _configPath = _folder.PathOf("config.json");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task First_run_creates_config_and_log_answers_commands_and_stops_on_exit()
    {
        var run = await RunToEnd("status", "ban", "whitelist", "selftest", "mode", "exit");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Server game", run.Output);
        Assert.Contains("Tidak ada yang sedang diban", run.Output);
        Assert.Contains("Whitelist kosong", run.Output);
        Assert.Contains("Remote Desktop", run.Output);
        Assert.Contains("Mode sekarang: monitor", run.Output);
        Assert.True(File.Exists(_configPath));
        Assert.Contains("berhenti", ReadLog().Last());
    }

    [Fact]
    public async Task Invalid_config_is_refused_with_every_mistake_listed()
    {
        File.WriteAllText(_configPath, """{ "monitor": { "summaryMinutes": 0 }, "mode": "galak" }""");

        var run = await RunToEnd("exit");

        Assert.Equal(2, run.ExitCode);
        Assert.Contains("monitor.summaryMinutes", run.Output);
        Assert.Contains("mode", run.Output);
    }

    [Fact(Skip = "Cuma berlaku tanpa Administrator", SkipWhen = nameof(Machine.IsAdministrator), SkipType = typeof(Machine))]
    public async Task Protect_is_refused_without_administrator_rights()
    {
        var run = await RunToEnd("mode protect", "mode", "exit");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Mode protect ditolak", run.Output);
        Assert.Contains("Run as administrator", run.Output);
        Assert.Contains("Mode sekarang: monitor", run.Output);
    }

    [Fact]
    public async Task Panic_and_whitelist_choices_survive_a_restart()
    {
        File.WriteAllText(_configPath, """{ "mode": "protect" }""");
        var first = await RunToEnd("whitelist add 203.0.113.7", "panic", "exit");
        var second = await RunToEnd("mode", "whitelist", "exit");

        Assert.Contains("Mode protect belum dikonfirmasi", first.Output);
        Assert.Contains("Semua pemblokiran sudah dimatikan", first.Output);
        Assert.Contains("Mode sekarang: monitor", second.Output);
        Assert.Contains("203.0.113.7", second.Output);
    }

    [Fact]
    public async Task Cleaning_up_ends_at_once_and_is_refused_while_the_application_runs()
    {
        using (var alone = new RunningApp("--cleanup"))
        {
            Assert.Equal(0, await alone.WaitForExit());
            Assert.Contains("aturan firewall", alone.Output);
        }

        using var app = Start();
        await app.WaitForOutput("help");
        using var tooEarly = new RunningApp("--cleanup");

        Assert.Equal(3, await tooEarly.WaitForExit());
        app.Type("exit");
        await app.WaitForExit();
    }

    [Fact]
    public async Task Web_proxy_runs_in_the_real_program_and_login_survives_a_panic()
    {
        await using var game = new GameWebServer();
        var port = WebProxyFixture.FindFreePort();
        File.WriteAllText(_configPath, $$"""
            {
              "web": {
                "enabled": true, "listenAddress": "127.0.0.1", "httpPorts": [{{port}}], "httpsPorts": [],
                "upstream": "{{game.Address.GetLeftPart(UriPartial.Authority)}}"
              }
            }
            """);
        using var app = Start();
        await app.WaitForOutput($"Proxy web jalan di port {port}");
        app.Type("panic");
        await app.WaitForOutput("Semua pemblokiran sudah dimatikan");

        await using (var visitor = await RawVisitor.ConnectAsync(port))
        {
            await visitor.WriteAsync("POST /growtopia/server_data.php HTTP/1.1\r\nHost: a\r\nContent-Length: 3\r\n\r\nabc");
            Assert.Contains("server|", (await visitor.ReadAsync()).Text);
        }

        app.Type("selftest");
        await app.WaitForOutput("Proxy web: jalan di port");
        await app.WaitForOutput("Jalur login: /growtopia/server_data.php menjawab alamat server game");
        app.Type("status");
        await app.WaitForOutput("diteruskan ke http://127.0.0.1");
        app.Type("exit");
        Assert.Equal(0, await app.WaitForExit());
        Assert.DoesNotContain("Proxying", app.Output);
    }

    [Fact]
    public async Task Secret_is_stored_from_the_command_line_and_used_for_the_certificate()
    {
        await using var game = new GameWebServer();
        var port = WebProxyFixture.FindFreePort();
        File.WriteAllBytes(_folder.PathOf("a.pfx"), TestCertificates.CreatePfx(["a.id"]));
        File.WriteAllText(_configPath, $$"""
            {
              "web": {
                "enabled": true, "listenAddress": "127.0.0.1", "httpPorts": [], "httpsPorts": [{{port}}], "certificates": ["a.pfx"],
                "upstream": "{{game.Address.GetLeftPart(UriPartial.Authority)}}"
              }
            }
            """);
        using var app = Start();
        await app.WaitForOutput("password untuk a.pfx belum diisi");

        using (var secret = new RunningApp("--config", _configPath, "--secret", "cert-password"))
        {
            secret.Type(TestCertificates.Password);
            Assert.Equal(0, await secret.WaitForExit());
            Assert.Contains("sudah disimpan", secret.Output);
        }

        await app.WaitForOutput($"Proxy web jalan di port {port}");
        await using var visitor = await RawVisitor.ConnectAsync(port, secureName: "a.id");
        await visitor.GetAsync();
        Assert.Equal(200, (await visitor.ReadAsync()).Status);
        app.Type("exit");
        await app.WaitForExit();
        Assert.DoesNotContain(TestCertificates.Password, string.Join('\n', ReadLog()) + app.Output);
    }

    [Theory]
    [InlineData("kucing terbang", 0)]
    [InlineData("pendek", 1)]
    public async Task Password_hash_is_made_on_the_command_line(string password, int exitCode)
    {
        using var app = new RunningApp("--password");
        app.Type(password);

        Assert.Equal(exitCode, await app.WaitForExit());
        Assert.DoesNotContain(password, app.Output);
        if (exitCode != 0)
            return;

        var hash = app.Output.Split('"')[1];
        Assert.True(PasswordHash.TryParse(hash, out var parsed));
        Assert.True(parsed.Matches(password));
    }

    [Fact]
    public async Task Pem_files_become_a_certificate_that_is_ready_for_use()
    {
        await using var game = new GameWebServer();
        var port = WebProxyFixture.FindFreePort();
        using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            using var certificate = new CertificateRequest("CN=a.id", key, HashAlgorithmName.SHA256)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(90));
            File.WriteAllText(_folder.PathOf("server.crt"), certificate.ExportCertificatePem());
            File.WriteAllText(_folder.PathOf("server.key"), key.ExportPkcs8PrivateKeyPem());
        }

        using (var import = new RunningApp("--config", _configPath, "--pem", _folder.PathOf("server.crt"), _folder.PathOf("server.key")))
        {
            Assert.Equal(0, await import.WaitForExit());
            Assert.Contains("[\"server.pfx\"]", import.Output);
        }

        File.WriteAllText(_configPath, $$"""
            {
              "web": {
                "enabled": true, "listenAddress": "127.0.0.1", "httpPorts": [], "httpsPorts": [{{port}}], "certificates": ["server.pfx"],
                "upstream": "{{game.Address.GetLeftPart(UriPartial.Authority)}}"
              }
            }
            """);
        using var app = Start();
        await app.WaitForOutput($"Proxy web jalan di port {port}");
        app.Type("exit");
        Assert.Equal(0, await app.WaitForExit());
    }

    [Fact]
    public async Task Config_broken_after_a_good_run_does_not_prevent_the_next_start()
    {
        await RunToEnd("exit");
        File.WriteAllText(_configPath, "{ salah");

        var run = await RunToEnd("exit");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("salinan terakhir", run.Output);
        Assert.Contains("baris 1", run.Output);
    }

    [Fact]
    public async Task Reload_is_answered_while_the_application_runs()
    {
        using var app = Start();
        await app.WaitForOutput("help");
        File.WriteAllText(_configPath, """{ "monitor": { "summaryMinutes": 9 } }""");
        app.Type("reload");
        await app.WaitForOutput("sudah dipakai");
        File.WriteAllText(_configPath, """{ "monitor": { "summaryMinutes": -9 } }""");
        app.Type("reload");
        await app.WaitForOutput("ditolak");
        app.Type("exit");

        Assert.Equal(0, await app.WaitForExit());
    }

    [Fact]
    public async Task Second_copy_becomes_a_window_on_the_first_which_keeps_running()
    {
        using var first = Start();
        await first.WaitForOutput("help");

        var second = await RunToEnd("whitelist add 203.0.113.7", "exit");
        first.Type("whitelist");
        await first.WaitForOutput("203.0.113.7");
        first.Type("exit");

        Assert.Equal(0, second.ExitCode);
        Assert.Contains("sudah berjalan", second.Output);
        Assert.Contains("Mode  ", second.Output);
        Assert.Equal(0, await first.WaitForExit());
    }

    [Fact]
    public async Task One_command_can_be_sent_from_a_script()
    {
        using (var alone = new RunningApp("--command", "status"))
        {
            Assert.Equal(3, await alone.WaitForExit());
            Assert.Contains("tidak sedang jalan", alone.Output);
        }

        using var app = Start();
        await app.WaitForOutput("help");
        using (var sender = new RunningApp("--command", "ban", "203.0.113.7", "30"))
        {
            Assert.Equal(0, await sender.WaitForExit());
            Assert.Contains("203.0.113.7 diban 30 menit", sender.Output);
        }

        using (var sender = new RunningApp("--command", "exit"))
            Assert.Equal(0, await sender.WaitForExit());
        Assert.Equal(0, await app.WaitForExit());
    }

    [Fact]
    public async Task Report_leaves_out_addresses_and_secrets()
    {
        var hash = PasswordHash.Create("kucing terbang", 100_000);
        File.WriteAllText(_configPath, $$"""
            {
              "access": { "blacklist": ["198.51.100.0/24"] },
              "discord": { "serverName": "GTPS Budi" },
              "web": { "protectedAreas": [{ "path": "/admin/", "users": { "budi": "{{hash}}" } }] }
            }
            """);

        var run = await RunToEnd("whitelist add 203.0.113.7", "ban 203.0.113.99", "report", "exit");

        Assert.Equal(0, run.ExitCode);
        var path = Assert.Single(Directory.GetFiles(_folder.PathOf("laporan"), "laporan-*.zip"));
        Assert.Contains(path, run.Output);
        await using var zip = await ZipFile.OpenReadAsync(path, TestContext.Current.CancellationToken);
        var names = zip.Entries.Select(e => e.FullName).Order().ToList();
        Assert.Equal(["config.json", "config.state.json", "ringkasan.txt"], names.Where(n => !n.StartsWith("log/")));
        Assert.Contains(names, n => n.StartsWith("log/gtps-guard-"));
        var everything = string.Concat(zip.Entries.Select(e => new StreamReader(e.Open()).ReadToEnd()));
        Assert.Contains("== selftest", everything);
        Assert.Matches(@"Dibuat \d{4}-\d\d-\d\d \d\d:\d\d:\d\d", everything);
        Assert.Contains("\"ip-", everything);
        Assert.DoesNotMatch(@"203\.0\.113|198\.51\.100", everything);
        Assert.DoesNotContain(hash.Split('$')[^1], everything);
        Assert.DoesNotContain("GTPS Budi", everything);
        Assert.DoesNotContain(Environment.MachineName, everything, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unwritable_log_folder_is_reported_but_the_application_keeps_working()
    {
        File.WriteAllText(_folder.PathOf("penghalang"), "ini file, bukan folder");
        File.WriteAllText(_configPath, """{ "logging": { "directory": "penghalang" } }""");

        using var app = Start();
        await app.WaitForOutput("Log tidak bisa ditulis");
        app.Type("status");
        await app.WaitForOutput("Server game");
        app.Type("exit");

        Assert.Equal(0, await app.WaitForExit());
    }

    [Fact]
    public async Task Folder_that_cannot_hold_a_config_gets_its_own_explanation()
    {
        File.WriteAllText(_folder.PathOf("penghalang"), "");
        using var app = new RunningApp("--config", _folder.PathOf(@"penghalang\config.json"));

        Assert.Equal(2, await app.WaitForExit());
        Assert.Contains("tidak bisa dibuat", app.Output);
        Assert.Contains("Periksa apakah drive dan foldernya ada", app.Output);
        Assert.Contains("tidak bisa ditulis", app.Output);
    }

    [Fact]
    public async Task Messages_name_the_real_copy_when_another_config_file_is_chosen()
    {
        _configPath = _folder.PathOf("server2.json");
        await RunToEnd("exit");

        File.Delete(_configPath);
        var restored = await RunToEnd("exit");
        File.WriteAllText(_configPath, "{ salah");
        var broken = await RunToEnd("status", "exit");

        Assert.Contains("dikembalikan dari server2.lastgood.json", restored.Output);
        Assert.Contains("yang dipakai server2.lastgood.json", broken.Output);
    }

    [Fact]
    public async Task Application_ends_even_when_nobody_reads_its_output()
    {
        var start = new ProcessStartInfo(RunningApp.ExePath, ["--config", _configPath])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        using var process = Process.Start(start)!;
        try
        {
            for (var i = 0; i < 300; i++)
                await process.StandardInput.WriteLineAsync("help");
            await process.StandardInput.WriteLineAsync("exit");
            await process.StandardInput.FlushAsync(TestContext.Current.CancellationToken);

            Assert.True(process.WaitForExit(TimeSpan.FromSeconds(15)));
        }
        finally
        {
            if (!process.HasExited)
                process.Kill();
        }
    }

    [Fact]
    public async Task Application_keeps_running_when_there_is_no_keyboard()
    {
        using var app = Start();
        app.CloseInput();
        await app.WaitForOutput("UDP");

        Assert.False(app.HasExited);
    }

    [Theory]
    [InlineData("--version", 0, "1.0.0")]
    [InlineData("--help", 0, "--config")]
    [InlineData("--konfig", 2, "tidak dikenal")]
    public async Task Informational_arguments_end_at_once(string argument, int exitCode, string expected)
    {
        using var app = new RunningApp(argument);

        Assert.Equal(exitCode, await app.WaitForExit());
        Assert.Contains(expected, app.Output);
    }

    private RunningApp Start()
    {
        if (!File.Exists(_configPath))
            File.WriteAllText(_configPath, """{ "monitor": { "statusEverySeconds": 1 } }""");
        return new RunningApp("--config", _configPath);
    }

    private async Task<(int ExitCode, string Output)> RunToEnd(params string[] commands)
    {
        using var app = new RunningApp("--config", _configPath);
        foreach (var command in commands)
            app.Type(command);

        return (await app.WaitForExit(), app.Output);
    }

    private string[] ReadLog() =>
        File.ReadAllLines(Assert.Single(Directory.GetFiles(_folder.PathOf("logs"), "gtps-guard-*.log")));
}
