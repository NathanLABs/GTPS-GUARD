using System.Diagnostics;
using System.Text;
using GtpsGuard.Tests.Support;

namespace GtpsGuard.Tests.App;

/// <summary>
/// Menjalankan .exe yang sebenarnya. Semua tes ada di satu kelas supaya bergantian,
/// karena aplikasi memang menolak berjalan dua kali sekaligus.
/// </summary>
public sealed class ApplicationTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly string _configPath;

    public ApplicationTests() => _configPath = _folder.PathOf("config.json");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task First_run_creates_config_and_log_answers_commands_and_stops_on_exit()
    {
        var run = await RunToEnd("status", "mode protect", "exit");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Server game", run.Output);
        Assert.Contains("belum tersedia", run.Output);
        Assert.True(File.Exists(_configPath));
        Assert.Contains("berhenti", ReadLog().Last()); // baris terakhir pun sempat tersimpan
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
    public async Task Second_copy_is_refused_while_the_first_keeps_running()
    {
        using var first = Start();
        await first.WaitForOutput("help");

        var second = await RunToEnd("exit");
        first.Type("exit");

        Assert.Equal(3, second.ExitCode);
        Assert.Contains("sudah berjalan", second.Output);
        Assert.Equal(0, await first.WaitForExit());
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
    public async Task Application_keeps_running_when_there_is_no_keyboard()
    {
        using var app = Start();
        app.CloseInput();
        await app.WaitForOutput("UDP"); // baris status berkala tetap muncul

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

    private sealed class RunningApp : IDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

        private readonly StringBuilder _output = new();
        private readonly Process _process;
        private int _searchFrom;

        public RunningApp(params string[] arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "GTPS-GUARD.exe"), arguments)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true
            };
            _process = new Process { StartInfo = start };
            _process.OutputDataReceived += (_, e) => Append(e.Data);
            _process.ErrorDataReceived += (_, e) => Append(e.Data);
            _process.Start();
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }

        public bool HasExited => _process.HasExited;

        public string Output
        {
            get
            {
                lock (_output)
                    return _output.ToString();
            }
        }

        public void Type(string line)
        {
            try
            {
                _process.StandardInput.WriteLine(line);
            }
            catch (IOException)
            {
                // Aplikasi sudah selesai sebelum sempat membaca perintah ini.
            }
        }

        public void CloseInput() => _process.StandardInput.Close();

        /// <summary>Menunggu teks yang muncul setelah teks yang ditunggu sebelumnya.</summary>
        public async Task WaitForOutput(string text)
        {
            var deadline = DateTime.UtcNow + Patience;
            int found;
            while ((found = Output.IndexOf(text, _searchFrom, StringComparison.Ordinal)) < 0)
            {
                Assert.True(DateTime.UtcNow < deadline && !HasExited, $"\"{text}\" tidak muncul. Keluaran:\n{Output}");
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            _searchFrom = found + text.Length;
        }

        public async Task<int> WaitForExit()
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(Patience);
            await _process.WaitForExitAsync(timeout.Token);
            return _process.ExitCode;
        }

        public void Dispose()
        {
            if (!_process.HasExited)
            {
                _process.Kill();
                _process.WaitForExit();
            }

            _process.Dispose();
        }

        private void Append(string? line)
        {
            if (line is null)
                return;

            lock (_output)
                _output.AppendLine(line);
        }
    }
}
