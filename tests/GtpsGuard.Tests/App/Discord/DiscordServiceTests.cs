using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using GtpsGuard.Configuration;
using GtpsGuard.Discord;
using GtpsGuard.Filtering;
using GtpsGuard.Firewall;
using GtpsGuard.Monitoring;
using GtpsGuard.Protection;
using GtpsGuard.Tests.App.Web;
using GtpsGuard.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace GtpsGuard.Tests.App.Discord;

public sealed class DiscordServiceTests : IAsyncLifetime
{
    private const string Webhook = "https://discord.com/api/webhooks/123/rahasia-sekali";

    private static readonly AttackEvent Started = new AttackEvent.Started(25_000);
    private static readonly AttackEvent Ended = new AttackEvent.Ended(TimeSpan.FromMinutes(5), 80_000);

    private readonly FakeTimeProvider _time = new();
    private readonly AttackBulletin _bulletin = new();
    private readonly FakeDiscord _discord = new();
    private readonly ListLogger<DiscordService> _logger = new();
    private readonly DiscordService _service;
    private string? _url = Webhook;

    public DiscordServiceTests() => _service = new DiscordService(
        _bulletin, () => _url, () => new GuardConfig { Discord = new DiscordConfig { ServerName = "GTPS Budi" } },
        () => new ProtectionSnapshot(
            GuardMode.Protect, null, new FilterStatus(FilterState.Blocking), FilterCounts.None, 0, TimeSpan.Zero, 42, [], 0,
            new FirewallStatus(0, true)),
        _discord, _time, _logger);

    public async ValueTask InitializeAsync() => await _service.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _service.StopAsync(CancellationToken.None);
        _service.Dispose();
    }

    [Fact]
    public async Task Start_and_end_of_an_attack_are_sent()
    {
        Publish(Started);
        Publish(Ended);
        await WebProxyFixture.UntilAsync(() => _discord.Messages.Count == 2);

        var embeds = _discord.Messages.Select(m => m.GetProperty("embeds")[0]).ToList();
        Assert.Equal(["GTPS Budi: Serangan ke game dimulai", "GTPS Budi: Serangan ke game selesai"], embeds.Select(e => e.GetProperty("title").GetString()));
        Assert.Equal("25.000 paket per detik, batasnya 20.000.", embeds[0].GetProperty("description").GetString());
        Assert.Equal("Lamanya 5 menit. Puncaknya 80.000 paket per detik.", embeds[1].GetProperty("description").GetString());
        Assert.Equal(["protect", "42"], embeds[0].GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("value").GetString()));
        Assert.Empty(_discord.Messages.First().GetProperty("allowed_mentions").GetProperty("parse").EnumerateArray());
        Assert.All(_discord.Urls, url => Assert.Equal(Webhook, url));
    }

    [Fact]
    public async Task Repeated_attacks_within_five_minutes_do_not_fill_the_channel()
    {
        for (var i = 0; i < 20; i++)
        {
            Publish(Started);
            Publish(Ended);
        }

        await WebProxyFixture.UntilAsync(() => _discord.Messages.Count == 2);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(2, _discord.Messages.Count);
    }

    [Fact]
    public async Task Discord_that_asks_to_slow_down_is_obeyed()
    {
        _discord.Answers.Enqueue(() => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7)) }
        });
        Publish(Started);
        await WebProxyFixture.UntilAsync(() => _discord.Urls.Count == 1);

        await Task.Delay(100, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromSeconds(6));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Single(_discord.Urls);
        _time.Advance(TimeSpan.FromSeconds(1));
        await WebProxyFixture.UntilAsync(() => _discord.Messages.Count == 1);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task Deleted_webhook_is_reported_once_without_showing_its_address()
    {
        for (var i = 0; i < 2; i++)
            _discord.Answers.Enqueue(() => new HttpResponseMessage(HttpStatusCode.NotFound));
        Publish(Started);
        Publish(Ended);
        await WebProxyFixture.UntilAsync(() => _discord.Urls.Count == 2);
        await WebProxyFixture.UntilAsync(() => _logger.Entries.Count > 0);

        var warning = Assert.Single(_logger.MessagesAt(LogLevel.Warning));
        Assert.Contains("HTTP 404", warning);
        Assert.DoesNotContain("rahasia", warning);
    }

    [Fact]
    public async Task Unreachable_discord_gives_up_after_three_tries_and_keeps_working()
    {
        for (var i = 0; i < 3; i++)
            _discord.Answers.Enqueue(() => throw new HttpRequestException("putus"));
        Publish(Started);
        for (var i = 1; i <= 3; i++)
        {
            await WebProxyFixture.UntilAsync(() => _discord.Urls.Count == i);
            await Task.Delay(100, TestContext.Current.CancellationToken);
            _time.Advance(TimeSpan.FromSeconds(60));
        }

        await WebProxyFixture.UntilAsync(() => _logger.Entries.Count == 1);
        Publish(Ended);
        await WebProxyFixture.UntilAsync(() => _discord.Messages.Count == 1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://discord.com/api/webhooks/1/a")]
    [InlineData("https://discord.com.jahat.id/api/webhooks/1/a")]
    [InlineData("https://jahat.id/api/webhooks/1/a")]
    [InlineData("https://discord.com/lain")]
    [InlineData("ngawur")]
    public async Task Nothing_is_sent_to_an_address_that_is_not_a_discord_webhook(string? url)
    {
        _url = url;

        Publish(Started);
        await Task.Delay(150, TestContext.Current.CancellationToken);

        Assert.Empty(_discord.Urls);
        var checks = await _service.CheckAsync();
        Assert.Equal(url is null ? 0 : 1, checks.Count(c => c.Outcome == CheckOutcome.Warning));
        Assert.Empty(_discord.Urls);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, CheckOutcome.Passed)]
    [InlineData(HttpStatusCode.Unauthorized, CheckOutcome.Warning)]
    public async Task Selftest_asks_discord_without_sending_a_message(HttpStatusCode status, CheckOutcome outcome)
    {
        _discord.Answers.Enqueue(() => new HttpResponseMessage(status));

        Assert.Equal(outcome, Assert.Single(await _service.CheckAsync()).Outcome);
        Assert.Empty(_discord.Messages);
    }

    private void Publish(AttackEvent attackEvent) => _bulletin.Publish(new AttackNotice(AttackTarget.Game, attackEvent, 20_000));

    private sealed class FakeDiscord : HttpMessageHandler
    {
        public ConcurrentQueue<Func<HttpResponseMessage>> Answers { get; } = [];

        public ConcurrentQueue<string> Urls { get; } = [];

        public ConcurrentQueue<JsonElement> Messages { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Enqueue(request.RequestUri!.ToString());
            if (Answers.TryDequeue(out var answer))
                return answer();

            if (request.Content is not null)
                Messages.Enqueue(JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)).RootElement);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
