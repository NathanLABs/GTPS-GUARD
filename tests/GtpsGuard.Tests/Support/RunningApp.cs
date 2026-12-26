using System.Diagnostics;
using System.Text;

namespace GtpsGuard.Tests.Support;

internal sealed class RunningApp : IDisposable
{
    public static readonly string ExePath = Path.Combine(AppContext.BaseDirectory, "GTPS-GUARD.exe");

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly StringBuilder _output = new();
    private readonly Process _process;
    private int _searchFrom;

    public RunningApp(params string[] arguments)
    {
        var start = new ProcessStartInfo(ExePath, arguments)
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
            // app-nya keburu selesai
        }
    }

    public void CloseInput() => _process.StandardInput.Close();

    public void Kill() => _process.Kill();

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
