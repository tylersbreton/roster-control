using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.Tests;

/// <summary>Discord game results: the webhook link, which games go out, the game's best stat, and the sender.</summary>
public class DiscordTests
{
    private const string Me = "me";
    private const string Hook = "https://discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz_0123456789-ABCD";
    private static readonly DateTimeOffset Noon = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static RiotPlayer Player(string puuid, int team, bool win, int kills = 5, int deaths = 2, int assists = 7, int cs = 180, int damage = 20000,
        int vision = 30, RiotPlayerStats? stats = null) =>
        new(puuid, puuid, "NA1", team, "MIDDLE", 103, win, kills, deaths, assists, 15, cs, 12000, damage, 15000, vision, [], [], null, Stats: stats);

    private static RiotMatch Game(int n, DateTimeOffset at, int queue = RiotQueues.RankedSolo, bool remake = false, bool win = true, RiotPlayer? me = null,
        params RiotPlayer[] others) => new(
        RiotMatch.Format, $"NA1_{n}", "na1", queue, 11, "CLASSIC", "16.23.1", "16.23", at.ToUnixTimeMilliseconds(), 1800, remake,
        [new RiotTeam(100, win, []), new RiotTeam(200, !win, [])],
        [me ?? Player(Me, 100, win), .. others]);

    private static RiotHistory History(params RiotMatch[] games) =>
        new(new RiotAccount("na1", Me, "Me", "NA1"), games, [], [], null, 0, null);

    [TestCase(Hook, true)]
    [TestCase("https://discordapp.com/api/webhooks/123/abcdefghijklmnopqrstuvwxyz", true)]
    [TestCase("https://ptb.discord.com/api/v10/webhooks/123/abcdefghijklmnopqrstuvwxyz", true)]
    [TestCase("  https://discord.com/api/webhooks/123/abcdefghijklmnopqrstuvwxyz  ", true)]
    [TestCase("http://discord.com/api/webhooks/123/abcdefghijklmnopqrstuvwxyz", false)]
    [TestCase("https://discord.com.evil.example/api/webhooks/123/abcdefghijklmnopqrstuvwxyz", false)]
    [TestCase("https://discord.com/api/webhooks/abc/abcdefghijklmnopqrstuvwxyz", false)]
    [TestCase("https://discord.com/api/webhooks/123/short", false)]
    [TestCase("https://discord.com/channels/123/456", false)]
    [TestCase("", false)]
    public void Only_Discord_webhook_links_count(string url, bool valid) => Assert.That(DiscordWebhook.IsValid(url), Is.EqualTo(valid));

    [Test]
    public void The_page_shows_the_link_without_its_token()
    {
        var masked = DiscordWebhook.Masked(Hook);
        Assert.That(masked, Does.StartWith("https://discord.com/api/webhooks/123456…/"));
        Assert.That(masked, Does.Not.Contain("abcdef"));
        Assert.That(DiscordWebhook.Masked("nonsense"), Is.Empty);
    }

    [Test]
    public void Only_new_games_in_the_picked_queues_go_out_oldest_first()
    {
        var settings = new DiscordSettings { Webhook = Hook, Enabled = true, EnabledAt = Noon.ToUnixTimeMilliseconds() };
        var history = History(
            Game(1, Noon.AddHours(-2)),                                   // ended before it was switched on
            Game(2, Noon.AddMinutes(-20)),                                // started before, ended after: posted
            Game(3, Noon.AddHours(1), queue: RiotQueues.Aram),           // a queue not picked
            Game(4, Noon.AddHours(2), remake: true),                      // a remake
            Game(5, Noon.AddHours(3), queue: RiotQueues.RankedFlex),
            Game(6, Noon.AddHours(4), me: Player("someone else", 100, true)));
        Assert.That(DiscordPosts.ToPost(history, Me, settings).Select(m => m.Id), Is.EqualTo(new[] { "NA1_2", "NA1_5" }));

        settings.PostedThrough = Noon.AddMinutes(-20).ToUnixTimeMilliseconds();
        Assert.That(DiscordPosts.ToPost(history, Me, settings).Select(m => m.Id), Is.EqualTo(new[] { "NA1_5" }), "each game once");

        settings.Queues = [OverlayQueues.Other];
        Assert.That(DiscordPosts.ToPost(History(Game(7, Noon.AddHours(5), queue: 490)), Me, settings).Count, Is.EqualTo(1), "other queues: Quickplay");

        settings.Enabled = false;
        Assert.That(DiscordPosts.ToPost(history, Me, settings), Is.Empty);
        settings.Enabled = true;
        settings.Webhook = "not a link";
        Assert.That(DiscordPosts.ToPost(history, Me, settings), Is.Empty);
    }

    [Test]
    public void After_time_away_only_the_newest_few_go_out()
    {
        var settings = new DiscordSettings { Webhook = Hook, Enabled = true, EnabledAt = Noon.ToUnixTimeMilliseconds() };
        var games = Enumerable.Range(1, 9).Select(i => Game(i, Noon.AddHours(i))).ToArray();
        var posted = DiscordPosts.ToPost(History(games), Me, settings);
        Assert.That(posted.Count, Is.EqualTo(DiscordPosts.MaxPerRefresh));
        Assert.That(posted[0].Id, Is.EqualTo("NA1_5"));
        Assert.That(posted[^1].Id, Is.EqualTo("NA1_9"));
    }

    [Test]
    public void The_best_stat_is_the_most_striking_thing_in_the_game()
    {
        var other = Player("o", 200, false, kills: 3, cs: 150, damage: 15000, vision: 20);
        Assert.That(GameHighlight.For(Game(1, Noon, others: other), Player(Me, 100, true, stats: new RiotPlayerStats(PentaKills: 1))), Is.EqualTo("Pentakill"));
        var damage = Player(Me, 100, true, damage: 32412);
        Assert.That(GameHighlight.For(Game(1, Noon, me: damage, others: other), damage), Is.EqualTo("Most damage in the game: 32,412"));
        var kills = Player(Me, 100, true, kills: 9, damage: 100);
        Assert.That(GameHighlight.For(Game(1, Noon, me: kills, others: other), kills), Is.EqualTo("Most kills in the game: 9"));
        var vision = Player(Me, 100, true, kills: 1, assists: 2, damage: 100, vision: 55, cs: 20);
        Assert.That(GameHighlight.For(Game(1, Noon, me: vision, others: other), vision), Is.EqualTo("Highest vision score in the game: 55"));
        var plain = Player(Me, 100, true, kills: 1, assists: 2, damage: 100, vision: 1, cs: 20);
        Assert.That(GameHighlight.For(Game(1, Noon, me: plain, others: other), plain), Is.Null, "nothing stands out");
        var share = Player(Me, 100, true, kills: 2, assists: 10, damage: 100, vision: 1, cs: 20, stats: new RiotPlayerStats(KillParticipation: 0.8));
        Assert.That(GameHighlight.For(Game(1, Noon, me: share, others: other), share), Is.EqualTo("In on 80% of the team's kills"));
    }

    [Test]
    public async Task A_post_is_one_embed_that_pings_nobody_and_Discords_answers_are_told_apart()
    {
        string? body = null;
        var status = HttpStatusCode.NoContent;
        var handler = new Stub(async request =>
        {
            body = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(status);
        });
        var logs = new ListLogger();
        var client = new DiscordWebhookClient(new HttpClient(handler), logs);
        var embed = new DiscordEmbed("Victory as Ahri · Mid", "**8 / 2 / 11** · 214 CS", 0x2EA043, "https://ddragon.example/ahri.png", "Me#NA1", "Roster Control", Noon);
        Assert.That(await client.PostAsync(Hook, new DiscordMessage(embed)), Is.EqualTo(DiscordPostResult.Sent));
        using (var json = JsonDocument.Parse(body!))
        {
            var root = json.RootElement;
            Assert.That(root.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength(), Is.Zero);
            var e = root.GetProperty("embeds")[0];
            Assert.That(e.GetProperty("title").GetString(), Is.EqualTo("Victory as Ahri · Mid"));
            Assert.That(e.GetProperty("color").GetInt32(), Is.EqualTo(0x2EA043));
            Assert.That(e.GetProperty("thumbnail").GetProperty("url").GetString(), Is.EqualTo("https://ddragon.example/ahri.png"));
            Assert.That(e.GetProperty("author").GetProperty("name").GetString(), Is.EqualTo("Me#NA1"));
        }

        status = HttpStatusCode.NotFound;
        Assert.That(await client.PostAsync(Hook, new DiscordMessage(embed)), Is.EqualTo(DiscordPostResult.Gone));
        status = HttpStatusCode.BadRequest;
        Assert.That(await client.PostAsync(Hook, new DiscordMessage(embed)), Is.EqualTo(DiscordPostResult.Rejected));
        status = HttpStatusCode.BadGateway;
        Assert.That(await client.PostAsync(Hook, new DiscordMessage(embed)), Is.EqualTo(DiscordPostResult.Offline));

        var offline = new DiscordWebhookClient(new HttpClient(new Stub(_ => throw new HttpRequestException("offline"))), logs);
        Assert.That(await offline.PostAsync(Hook, new DiscordMessage(embed)), Is.EqualTo(DiscordPostResult.Offline));
        Assert.That(logs.Lines, Has.None.Contains("abcdefghijklmnopqrstuvwxyz"), "the link is a secret: never logged");
    }

    [Test]
    public async Task A_picture_goes_as_a_file_beside_the_message()
    {
        string? type = null, payload = null, fileName = null;
        byte[]? file = null;
        var handler = new Stub(async request =>
        {
            type = request.Content!.Headers.ContentType?.MediaType;
            var form = (MultipartFormDataContent)request.Content;
            foreach (var part in form)
            {
                var name = part.Headers.ContentDisposition?.Name?.Trim('"');
                if (name == "payload_json") payload = await part.ReadAsStringAsync();
                else if (name == "files[0]")
                {
                    file = await part.ReadAsByteArrayAsync();
                    fileName = part.Headers.ContentDisposition?.FileName?.Trim('"');
                }
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = new DiscordWebhookClient(new HttpClient(handler), new ListLogger());
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3];
        Assert.That(await client.PostAsync(Hook, new DiscordMessage(Image: png, Content: "★ Pentakill · Gold II, 64 LP")), Is.EqualTo(DiscordPostResult.Sent));
        Assert.That(type, Is.EqualTo("multipart/form-data"));
        Assert.That(file, Is.EqualTo(png));
        Assert.That(fileName, Is.EqualTo("game.png"));
        using var json = JsonDocument.Parse(payload!);
        Assert.That(json.RootElement.GetProperty("content").GetString(), Is.EqualTo("★ Pentakill · Gold II, 64 LP"));
        Assert.That(json.RootElement.GetProperty("attachments")[0].GetProperty("filename").GetString(), Is.EqualTo("game.png"));
        Assert.That(json.RootElement.TryGetProperty("embeds", out _), Is.False);
        Assert.That(json.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength(), Is.Zero);
    }

    [Test]
    public async Task A_short_wait_Discord_asks_for_is_waited_out_once()
    {
        var calls = 0;
        var handler = new Stub(_ =>
        {
            calls++;
            var response = new HttpResponseMessage(calls == 1 ? HttpStatusCode.TooManyRequests : HttpStatusCode.NoContent);
            if (calls == 1) response.Content = new StringContent("{\"retry_after\": 0.05}");
            return Task.FromResult(response);
        });
        var client = new DiscordWebhookClient(new HttpClient(handler), new ListLogger());
        Assert.That(await client.PostAsync(Hook, new DiscordMessage(new DiscordEmbed("t", "d", 0))), Is.EqualTo(DiscordPostResult.Sent));
        Assert.That(calls, Is.EqualTo(2));

        var slow = new DiscordWebhookClient(new HttpClient(new Stub(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("{\"retry_after\": 60}"),
        }))), new ListLogger());
        Assert.That(await slow.PostAsync(Hook, new DiscordMessage(new DiscordEmbed("t", "d", 0))), Is.EqualTo(DiscordPostResult.RateLimited));
    }

    private sealed class Stub(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }

    private sealed class ListLogger : ILogger<DiscordWebhookClient>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + exception);
    }
}
