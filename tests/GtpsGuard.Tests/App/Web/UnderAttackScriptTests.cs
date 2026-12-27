using System.Diagnostics;
using System.Security.Cryptography;
using GtpsGuard.Tests.Support;
using GtpsGuard.Web;

namespace GtpsGuard.Tests.App.Web;

// script di halamannya dijalankan beneran pakai node, terus jawabannya diperiksa server
public sealed class UnderAttackScriptTests : IDisposable
{
    private const string Browser = """
        const fs = require('fs'), [, , halaman, soal, pekerja] = process.argv;
        const kode = fs.readFileSync(halaman, 'utf8').match(/<script>([\s\S]*)<\/script>/)[1];
        const unsur = { kabar: { hidden: false }, ulang: { hidden: true } };
        Object.assign(globalThis, {
          document: {
            body: {}, getElementById: id => unsur[id],
            get cookie() { return soal && 'lain=1; gtpsguard_soal=' + soal; },
            set cookie(isi) { console.log(isi); }
          },
          sessionStorage: { getItem: () => null, setItem() {} },
          location: { protocol: 'https:', reload() { process.exit(0); } },
          URL: { createObjectURL: b => b }, Blob: function (isi) { this.isi = isi[0]; },
          Worker: pekerja === 'ada' ? function (b) {
            const jalan = new Function('postMessage', 'var onmessage;' + b.isi + ';return onmessage')(d => this.onmessage({ data: d }));
            this.postMessage = data => jalan({ data });
          } : undefined
        });
        (0, eval)(kode);
        if (!soal) console.log(unsur.kabar.textContent, unsur.ulang.hidden);
        """;

    private static readonly string? Node = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Where(folder => folder.Length > 0).Select(folder => Path.Combine(folder, "node.exe")).FirstOrDefault(File.Exists);

    private readonly TempFolder _folder = new();

    public static bool HasNode => Node is not null;

    public void Dispose() => _folder.Dispose();

    [Theory(Skip = "Perlu node.js", SkipUnless = nameof(HasNode))]
    [InlineData("ada", 10)]
    [InlineData("tidak", 10)]
    [InlineData("ada", 18)]
    [InlineData("tidak", 13)]
    public async Task Answer_from_the_page_is_accepted_by_the_server(string worker, int difficulty)
    {
        var book = new PuzzleBook(RandomNumberGenerator.GetBytes(32), TimeProvider.System);
        var visitor = Addresses.One("203.0.113.7");

        var cookie = await RunAsync(book.CreatePuzzle(visitor, "Mozilla", difficulty), worker);

        Assert.EndsWith("; path=/; max-age=60; samesite=lax; secure", cookie);
        Assert.Equal(PuzzleResult.Solved, book.Check(cookie.Split('=', ';')[1], visitor, "Mozilla"));
    }

    [Fact(Skip = "Perlu node.js", SkipUnless = nameof(HasNode))]
    public async Task Browser_without_cookies_is_told_what_to_do()
    {
        Assert.Matches("^Cookie di browser kamu dimatikan.* false$", await RunAsync("", "ada"));
    }

    private async Task<string> RunAsync(string puzzle, string worker)
    {
        var script = _folder.PathOf("browser.js");
        var page = _folder.PathOf("halaman.html");
        await File.WriteAllTextAsync(script, Browser, TestContext.Current.CancellationToken);
        await using (var file = File.Create(page))
            await typeof(UnderAttackPage).Assembly.GetManifestResourceStream("under-attack.html")!.CopyToAsync(file, TestContext.Current.CancellationToken);

        var start = new ProcessStartInfo(Node!, [script, page, puzzle, worker]) { RedirectStandardOutput = true, RedirectStandardError = true };
        using var node = Process.Start(start)!;
        var output = await node.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Equal("", await node.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken));
        return output.Trim();
    }
}
