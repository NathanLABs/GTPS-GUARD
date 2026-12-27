using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Channels;
using GtpsGuard.Configuration;
using GtpsGuard.Hosting;
using GtpsGuard.Monitoring;
using GtpsGuard.Protection;
using Microsoft.Extensions.Logging;

namespace GtpsGuard.Discord;

internal sealed class DiscordService : SupervisedService
{
    private const int Red = 0xD64545;
    private const int Green = 0x3F8F2C;
    private const int Attempts = 3;

    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);
    private static readonly string[] Hosts = ["discord.com", "discordapp.com", "ptb.discord.com", "canary.discord.com"];

    private readonly Channel<object> _outbox = Channel.CreateBounded<object>(
        new BoundedChannelOptions(20) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Func<string?> _readUrl;
    private readonly Func<GuardConfig> _readConfig;
    private readonly Func<ProtectionSnapshot> _readProtection;
    private readonly HttpClient _client;
    private readonly NoticeFilter _filter;
    private readonly TimeProvider _time;
    private readonly ILogger<DiscordService> _logger;

    private string _lastProblem = "";

    public DiscordService(
        AttackBulletin bulletin, Func<string?> readUrl, Func<GuardConfig> readConfig, Func<ProtectionSnapshot> readProtection,
        HttpMessageHandler handler, TimeProvider time, ILogger<DiscordService> logger)
        : base(time, logger)
    {
        _readUrl = readUrl;
        _readConfig = readConfig;
        _readProtection = readProtection;
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        _filter = new NoticeFilter(time);
        _time = time;
        _logger = logger;
        bulletin.Published += Note;
    }

    // alamatnya sekaligus kunci, siapa pun yang tahu bisa kirim pesan. jangan pernah masuk log
    public static bool IsWebhook(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && Hosts.Contains(url.Host)
        && url.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal);

    public async Task<IReadOnlyList<CheckResult>> CheckAsync()
    {
        const string name = "Discord";
        const string solution = "Buat webhook baru di Discord, lalu simpan dengan GTPS-GUARD.exe --secret discord-webhook";
        if (_readUrl() is not { } url)
            return [];

        if (!IsWebhook(url))
            return [new CheckResult(name, CheckOutcome.Warning, "alamat webhook-nya salah", solution)];

        try
        {
            using var answer = await _client.GetAsync(url);
            return answer.IsSuccessStatusCode
                ? [new CheckResult(name, CheckOutcome.Passed, "webhook-nya masih berlaku")]
                : [new CheckResult(name, CheckOutcome.Warning, $"webhook-nya ditolak Discord (HTTP {(int)answer.StatusCode})", solution)];
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            return [new CheckResult(name, CheckOutcome.Warning, "Discord tidak bisa dihubungi dari server ini", "Periksa sambungan internet server")];
        }
    }

    public override void Dispose()
    {
        _client.Dispose();
        base.Dispose();
    }

    protected override async Task RunAsync(CancellationToken stopping)
    {
        await foreach (var message in _outbox.Reader.ReadAllAsync(stopping))
            await SendAsync(message, stopping);
    }

    private void Note(AttackNotice notice)
    {
        lock (_filter)
        {
            if (_readUrl() is null || !_filter.ShouldSend(notice, TimeSpan.FromMinutes(_readConfig().Discord.PauseMinutes)))
                return;
        }

        _outbox.Writer.TryWrite(Describe(notice));
    }

    private object Describe(AttackNotice notice)
    {
        var (place, unit) = notice.Target == AttackTarget.Game ? ("game", "paket") : ("web", "request");
        var protection = _readProtection();
        var name = _readConfig().Discord.ServerName;
        var (title, text, color) = notice.Event switch
        {
            AttackEvent.Started started => (
                $"Serangan ke {place} dimulai",
                $"{Wording.Whole(started.PerSecond)} {unit} per detik, batasnya {Wording.Whole(notice.Limit)}.", Red),
            AttackEvent.Ended ended => (
                $"Serangan ke {place} selesai",
                $"Lamanya {Wording.Duration(ended.Duration)}. Puncaknya {Wording.Whole(ended.PeakPerSecond)} {unit} per detik.", Green),
            _ => ("", "", 0)
        };

        return new
        {
            username = "GTPS-GUARD",
            allowed_mentions = new { parse = Array.Empty<string>() },
            embeds = new[]
            {
                new
                {
                    title = name.Length > 0 ? $"{name}: {title}" : title,
                    description = text,
                    color,
                    timestamp = _time.GetUtcNow().ToString("O"),
                    fields = new[]
                    {
                        new
                        {
                            name = "Mode", value = protection.Mode == GuardMode.Protect ? "protect" : "monitor, hanya mencatat", inline = true
                        },
                        new { name = "Pemain", value = protection.Players?.ToString() ?? "belum diketahui", inline = true }
                    }
                }
            }
        };
    }

    private async Task SendAsync(object message, CancellationToken stopping)
    {
        if (_readUrl() is not { } url)
            return;

        if (!IsWebhook(url))
        {
            Report("alamat webhook-nya salah, simpan ulang dengan --secret discord-webhook");
            return;
        }

        for (var attempt = 1; ; attempt++)
        {
            var wait = TimeSpan.FromSeconds(5 * attempt);
            try
            {
                using var answer = await _client.PostAsJsonAsync(url, message, stopping);
                if (answer.IsSuccessStatusCode)
                {
                    _lastProblem = "";
                    return;
                }

                if (answer.StatusCode != HttpStatusCode.TooManyRequests && (int)answer.StatusCode < 500)
                {
                    Report($"ditolak Discord (HTTP {(int)answer.StatusCode}), mungkin webhook-nya sudah dihapus");
                    return;
                }

                wait = answer.Headers.RetryAfter?.Delta ?? wait;
            }
            catch (Exception error) when (!stopping.IsCancellationRequested && error is HttpRequestException or OperationCanceledException)
            {
                // dicoba lagi di bawah
            }

            if (attempt == Attempts)
            {
                Report("Discord tidak bisa dihubungi");
                return;
            }

            await Task.Delay(wait < LongestWait ? wait : LongestWait, _time, stopping);
        }
    }

    private void Report(string problem)
    {
        if (problem != _lastProblem)
            _logger.LogWarning("Pesan Discord tidak terkirim: {Problem}", problem);
        _lastProblem = problem;
    }
}
