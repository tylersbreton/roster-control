using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.Tests;

public class RiotTests
{
    private const string Base = "https://meta.example/";
    private const string Me = "me-puuid-0000000000000000000000000000000000000000000000000000000000000000000";
    private const string Them = "them-puuid-00000000000000000000000000000000000000000000000000000000000000000";
    private static readonly RiotAccount Account = new("na1", Me, "TBiggs", "1414");

    // Riot's numeric keys → Data Dragon ids, for the few champions used here.
    private static readonly Dictionary<int, string> Champions = new() { [103] = "Ahri", [238] = "Zed", [157] = "Yasuo", [86] = "Garen" };
    private static string? ById(int key) => Champions.GetValueOrDefault(key);

    private string _root = "";
    private AppPaths _paths = null!;
    private FakeHttp _http = null!;
    private readonly List<TimeSpan> _waits = [];

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rostercontrol-riot-tests-" + Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(_root);
        _http = new FakeHttp();
        _waits.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private RiotClient Client(TimeProvider? time = null) => new(new HttpClient(_http), _paths, NullLogger<RiotClient>.Instance, time, Base,
        (wait, _) => { _waits.Add(wait); return Task.CompletedTask; });

    /// <summary>A game as the Worker serves it: me (<paramref name="mine"/>) against <paramref name="theirs"/> in the same role.</summary>
    private static RiotMatch Game(long number, int queue, int mine, int theirs, bool win, string? position = "MIDDLE", bool remake = false, long start = 0) => new(
        RiotMatch.Format, $"NA1_{number}", "na1", queue, queue == RiotQueues.Aram ? 12 : 11, queue == RiotQueues.Aram ? "ARAM" : "CLASSIC", "16.23.1", "16.23",
        start == 0 ? 1_796_000_000_000 + number * 3_600_000 : start, 1500, remake,
        [new RiotTeam(100, win, []), new RiotTeam(200, !win, [])],
        [Player(Me, "TBiggs", 100, position, mine, win, kills: 5, deaths: 2, assists: 7), Player(Them, "Other", 200, position, theirs, !win, 1, 5, 2)]);

    private static RiotPlayer Player(string puuid, string name, int team, string? position, int champion, bool win, int kills, int deaths, int assists) =>
        new(puuid, name, "NA1", team, position, champion, win, kills, deaths, assists, 15, 180, 10000, 20000, 15000, 25, [3089, 0, 0, 0, 0, 0, 3340], [4, 14],
            new RiotRunes(8100, 8300, [8112, 8139, 8138, 8135, 8304, 8347], [5008, 5008, 5001]));

    private static RiotHistory History(params RiotMatch[] games) =>
        new(Account, games, [], [new RiotMastery(103, 12, 120000, 1_796_000_000_000), new RiotMastery(86, 5, 20000, 1_790_000_000_000)], DateTimeOffset.UtcNow, 0, null);

    // ── The stats ──────────────────────────────────────────────────────────────────────────────────

    [Test]
    public void Rift_and_ARAM_are_counted_apart_and_remakes_and_other_queues_not_at_all()
    {
        var stats = new PlayerStatsIndex(History(
            Game(1, RiotQueues.RankedSolo, 103, 238, win: true),
            Game(2, RiotQueues.NormalDraft, 103, 238, win: false),
            Game(3, RiotQueues.RankedFlex, 103, 157, win: true),
            Game(4, RiotQueues.Aram, 103, 86, win: true, position: null),
            Game(5, RiotQueues.RankedSolo, 103, 238, win: true, remake: true),
            Game(6, 1700, 103, 238, win: true, position: null)), ById);

        var rift = stats.Champion("ahri")!;
        Assert.That((rift.Games, rift.Wins, rift.Losses), Is.EqualTo((3, 2, 1)));
        Assert.That(rift.Kda, Is.EqualTo((15 + 21) / 6.0).Within(1e-9));
        Assert.That(rift.LastPlayed, Is.EqualTo(DateTimeOffset.FromUnixTimeMilliseconds(1_796_000_000_000 + 3 * 3_600_000)));
        var aram = stats.Champion("Ahri", RiotGameMode.Aram)!;
        Assert.That((aram.Games, aram.Wins), Is.EqualTo((1, 1)), "ARAM never mixes into the Rift numbers");
        Assert.That((stats.RiftGames, stats.AramGames), Is.EqualTo((3, 1)), "the remake and the Arena game don't count");
        Assert.That(stats.Champion("Ahri", Position.Middle)!.Games, Is.EqualTo(3));
        Assert.That(stats.Champion("Ahri", Position.Top), Is.Null);
        Assert.That(stats.Champion("Zed"), Is.Null, "only the account's own champion counts");
    }

    [Test]
    public void Games_against_a_champion_count_lane_and_every_game_newest_first()
    {
        var offRole = Game(4, RiotQueues.RankedSolo, 103, 238, win: true) with
        {
            Players = [Player(Me, "TBiggs", 100, "MIDDLE", 103, true, 3, 3, 3), Player(Them, "Other", 200, "JUNGLE", 238, false, 1, 5, 2)],
        };
        var history = History(
            Game(1, RiotQueues.RankedSolo, 103, 238, win: true),
            Game(2, RiotQueues.NormalDraft, 157, 238, win: false),
            Game(3, RiotQueues.Aram, 103, 238, win: false, position: null),
            offRole,
            Game(5, RiotQueues.RankedSolo, 103, 238, win: true, remake: true),
            Game(6, RiotQueues.RankedSolo, 103, 86, win: true));

        var any = VersusGames.Find(history, 238);
        Assert.That((any.Lane.Games, any.Lane.Wins), Is.EqualTo((2, 1)), "lane: games 1 and 2 (same role on the Rift)");
        Assert.That((any.All.Games, any.All.Wins), Is.EqualTo((4, 2)), "every game: also ARAM and the jungle Zed; not the remake or the Garen game");
        Assert.That(any.Recent.Select(g => g.Match.Id), Is.EqualTo(new[] { "NA1_4", "NA1_3", "NA1_2", "NA1_1" }), "newest first");
        Assert.That(any.Recent.Select(g => g.InLane), Is.EqualTo(new[] { false, false, true, true }));

        var asAhri = VersusGames.Find(history, 238, mineKey: 103, recent: 1);
        Assert.That((asAhri.Lane.Games, asAhri.All.Games), Is.EqualTo((1, 3)), "only the games on your champion");
        Assert.That((asAhri.All.Kills, asAhri.All.Deaths, asAhri.All.Assists), Is.EqualTo((13, 7, 17)));
        Assert.That(asAhri.All.Kda, Is.EqualTo(30.0 / 7));
        Assert.That(asAhri.Recent, Has.Count.EqualTo(1));

        Assert.That(VersusGames.Find(history, 157).All.Games, Is.Zero, "your own champion isn't an opponent");
        Assert.That(VersusGames.Find(history with { Account = null }, 238).All.Games, Is.Zero, "no account, no games");
    }

    [Test]
    public void Lane_matchups_are_the_enemy_in_the_same_role_on_the_Rift()
    {
        var stats = new PlayerStatsIndex(History(
            Game(1, RiotQueues.RankedSolo, 103, 238, win: true),
            Game(2, RiotQueues.RankedSolo, 103, 238, win: false),
            Game(3, RiotQueues.RankedSolo, 103, 238, win: true),
            Game(4, RiotQueues.RankedSolo, 103, 157, win: false),
            Game(5, RiotQueues.Aram, 103, 238, win: true, position: null)), ById);

        Assert.That(stats.Versus("Ahri").Select(v => (v.Opponent, v.Role, v.Games, v.Wins)),
            Is.EqualTo(new[] { ("Zed", Position.Middle, 3, 2), ("Yasuo", Position.Middle, 1, 0) }), "most games first; ARAM has no lanes");
        Assert.That(stats.Versus("Ahri", "zed")!.Losses, Is.EqualTo(1));
        Assert.That(stats.Versus("Ahri", "Zed", Position.Top), Is.Null);
        Assert.That(stats.Versus("Ahri", "Garen"), Is.Null);
    }

    [Test]
    public void Mastery_is_keyed_by_champion_and_ranked_by_points()
    {
        var stats = new PlayerStatsIndex(History(), ById);
        Assert.That(stats.Mastery("ahri")!.Level, Is.EqualTo(12));
        Assert.That(stats.MasteryRanking().Select(m => m.ChampionId), Is.EqualTo(new[] { "Ahri", "Garen" }));
        Assert.That(new PlayerStatsIndex(RiotHistory.Empty, ById).Champion("Ahri"), Is.Null, "no account, no stats");
    }

    [TestCase("TBiggs#1414", "TBiggs", "1414")]
    [TestCase("  T Biggs #NA1 ", "T Biggs", "NA1")]
    [TestCase("Name#With#Hash#EUW", "Name#With#Hash", "EUW")]
    public void A_Riot_ID_splits_at_the_last_hash(string text, string name, string tag)
    {
        Assert.That(RiotAccount.TryParseRiotId(text, out var n, out var t), Is.True);
        Assert.That((n, t), Is.EqualTo((name, tag)));
    }

    [TestCase("")]
    [TestCase("NoTag")]
    [TestCase("#1414")]
    [TestCase("Name#")]
    [TestCase("Name#TOOLONG")]
    [TestCase("ThisNameIsWayTooLong#NA1")]
    public void A_Riot_ID_needs_a_name_and_a_tag(string text) => Assert.That(RiotAccount.TryParseRiotId(text, out _, out _), Is.False);

    // ── The client ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A fake Worker: lists <paramref name="ids"/> per queue (newest first, as Riot does: from <c>startTime</c>, a page of
    /// <c>count</c> from <c>start</c>) and serves <paramref name="games"/> (by id).
    /// </summary>
    private void ServeWorker(Dictionary<int, string[]> ids, IEnumerable<RiotMatch> games, Func<string[], (string[] Served, string[] Pending, int? RetryAfter)>? serve = null)
    {
        var byId = games.ToDictionary(g => g.Id);
        _http.Routes[Base + "v1/riot/account"] = _ => Ok(new { puuid = Me, gameName = "TBiggs", tagLine = "1414" });
        _http.Routes[Base + "v1/riot/match-ids"] = request =>
        {
            var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!;
            var queues = body["queues"]!.AsArray().Select(q => (int)q!).ToList();
            var (count, start, since) = ((int)body["count"]!, (int?)body["start"] ?? 0, (long?)body["startTime"]);
            return Ok(new
            {
                ids = ids.Where(p => queues.Contains(p.Key)).ToDictionary(p => p.Key.ToString(), p => p.Value
                    .Where(id => since is null || !byId.TryGetValue(id, out var g) || g.Start / 1000 >= since)
                    .Skip(start).Take(count).ToArray()),
            });
        };
        _http.Routes[Base + "v1/riot/matches"] = request =>
        {
            var asked = JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!["ids"]!.AsArray().Select(n => (string)n!).ToArray();
            var (served, pending, retryAfter) = serve?.Invoke(asked) ?? (asked, [], null);
            return Ok(new { matches = served.Where(byId.ContainsKey).Select(id => byId[id]), pending, retryAfter });
        };
        _http.Routes[Base + "v1/riot/profile"] = _ => Ok(new { ranks = new[] { new { queue = "RANKED_SOLO_5x5", tier = "BRONZE", division = "II", lp = 21, wins = 40, losses = 57 } },
            mastery = new[] { new { champion = 103, level = 12, points = 120000, lastPlayed = 1_796_000_000_000 } } });
    }

    private static HttpResponseMessage Ok(object body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))) };

    private string Body(string path) => _http.Requests.Last(r => r.RequestUri!.ToString() == Base + path).Content!.ReadAsStringAsync().Result;

    [Test]
    public async Task A_refresh_fetches_the_newest_games_once_and_keeps_them_on_the_device()
    {
        var games = Enumerable.Range(1, 70).Select(n => Game(n, RiotQueues.RankedSolo, 103, 238, n % 2 == 0)).Concat([Game(100, RiotQueues.Aram, 103, 86, true, null)]).ToList();
        ServeWorker(new() { [420] = games.Where(g => g.Queue == 420).Select(g => g.Id).Reverse().ToArray(), [450] = ["NA1_100"] }, games);

        var history = await Client().GetHistoryAsync(Account, forceRefresh: false, null, CancellationToken.None);

        Assert.That(history.Error, Is.Null);
        Assert.That(history.Matches, Has.Count.EqualTo(51), "the newest 50 Rift games and the ARAM game");
        Assert.That(history.Matches[0].Id, Is.EqualTo("NA1_100"), "newest first");
        Assert.That(history.Ranks.Single().Tier, Is.EqualTo("BRONZE"));
        Assert.That(history.Mastery.Single().Champion, Is.EqualTo(103));
        Assert.That(_http.Count("v1/riot/matches"), Is.EqualTo(6), "10 games a request");
        Assert.That(_http.Requests.All(r => r.Method == HttpMethod.Post && !r.RequestUri!.ToString().Contains(Me)), Is.True, "the PUUID is never in an address");
        Assert.That(Body("v1/riot/match-ids"), Does.Contain("\"queues\":[420,440,400,450]").And.Contain("\"count\":50"));

        // Within the hour, nothing is asked; a new client (the next launch) reads the device.
        _http.Requests.Clear();
        var again = await Client().GetHistoryAsync(Account, forceRefresh: false, null, CancellationToken.None);
        Assert.That(_http.Requests, Is.Empty);
        Assert.That(again.Matches.Select(m => m.Id), Is.EqualTo(history.Matches.Select(m => m.Id)));

        // A forced refresh only fetches games it doesn't have.
        games.Add(Game(101, RiotQueues.RankedSolo, 103, 238, true));
        ServeWorker(new() { [420] = ["NA1_101", .. games.Where(g => g.Queue == 420 && g.Id != "NA1_101").Select(g => g.Id).Reverse().Take(49)], [450] = ["NA1_100"] }, games);
        var forced = await Client().GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(_http.Count("v1/riot/matches"), Is.EqualTo(1));
        Assert.That(Body("v1/riot/matches"), Does.Contain("\"ids\":[\"NA1_101\"]"));
        Assert.That(forced.Matches, Has.Count.EqualTo(52), "older games stay: the history grows");
    }

    [Test]
    public async Task Games_saved_in_format_2_are_still_read_and_fetched_again_in_format_3()
    {
        var games = Enumerable.Range(1, 3).Select(n => Game(n, RiotQueues.RankedSolo, 103, 238, true)).ToList();
        ServeWorker(new() { [420] = ["NA1_3", "NA1_2", "NA1_1"] }, games);
        await Client().GetHistoryAsync(Account, false, null, CancellationToken.None);
        foreach (var file in Directory.GetFiles(Path.Combine(_paths.CacheDirectory, "riot", RiotClient.CacheFormat, "matches")))
        {
            var node = JsonNode.Parse(File.ReadAllText(file))!;
            node["v"] = 2;
            File.WriteAllText(file, node.ToJsonString());
        }

        // Read as they are (the newer figures are 0); the server failing to update them isn't an error.
        _http.Routes[Base + "v1/riot/matches"] = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{\"code\":\"unavailable\"}") };
        var offline = await Client().GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That((offline.Matches.Count, offline.Error), Is.EqualTo((3, (string?)null)));
        Assert.That(offline.Matches.All(m => m.V == 2), Is.True);

        // Then asked for again, all in one request, and kept in format 3; after that, not asked for again.
        ServeWorker(new() { [420] = ["NA1_3", "NA1_2", "NA1_1"] }, games);
        _http.Requests.Clear();
        var updated = await Client().GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(_http.Count("v1/riot/matches"), Is.EqualTo(1));
        Assert.That(Body("v1/riot/matches"), Does.Contain("\"ids\":[\"NA1_3\",\"NA1_2\",\"NA1_1\"]"));
        Assert.That(updated.Matches.All(m => m.V == RiotMatch.Format), Is.True);
        _http.Requests.Clear();
        await Client().GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(_http.Count("v1/riot/matches"), Is.EqualTo(0));
    }

    [Test]
    public async Task One_client_reads_a_saved_game_again_when_it_changes_on_disk()
    {
        var games = Enumerable.Range(1, 3).Select(n => Game(n, RiotQueues.RankedSolo, 103, 238, true)).ToList();
        ServeWorker(new() { [420] = ["NA1_3", "NA1_2", "NA1_1"] }, games);
        var client = Client();
        var first = await client.GetHistoryAsync(Account, false, null, CancellationToken.None);
        Assert.That(first.Matches.All(m => m.V == RiotMatch.Format), Is.True);

        // Changed behind the client's back (an older format): the same client sees it, and asks for it again.
        var file = Path.Combine(_paths.CacheDirectory, "riot", RiotClient.CacheFormat, "matches", "NA1_2.json");
        var node = JsonNode.Parse(File.ReadAllText(file))!;
        node["v"] = 2;
        File.WriteAllText(file, node.ToJsonString());
        _http.Routes[Base + "v1/riot/matches"] = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{\"code\":\"unavailable\"}") };
        var changed = await client.GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(changed.Matches.Single(m => m.Id == "NA1_2").V, Is.EqualTo(2));
        Assert.That(Body("v1/riot/matches"), Does.Contain("\"ids\":[\"NA1_2\"]"), "only the outdated game is asked for again");

        // Deleted: gone from the history.
        File.Delete(file);
        _http.Routes[Base + "v1/riot/matches"] = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{\"code\":\"unavailable\"}") };
        var deleted = await client.GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(deleted.Matches.Select(m => m.Id), Is.EqualTo(new[] { "NA1_3", "NA1_1" }));
    }

    [Test]
    public async Task Games_in_a_format_newer_than_the_app_knows_are_read_and_kept()
    {
        // The server moves ahead of an app not yet updated: its games still show, and stay on the device.
        var games = Enumerable.Range(1, 2).Select(n => Game(n, RiotQueues.RankedSolo, 103, 238, true) with { V = RiotMatch.Format + 1 }).ToList();
        ServeWorker(new() { [420] = ["NA1_2", "NA1_1"] }, games);
        var history = await Client().GetHistoryAsync(Account, false, null, CancellationToken.None);
        Assert.That((history.Matches.Count, history.Error), Is.EqualTo((2, (string?)null)));
        _http.Requests.Clear();
        var again = await Client().GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(_http.Count("v1/riot/matches"), Is.EqualTo(0), "not asked for again");
        Assert.That(again.Matches.All(m => m.V == RiotMatch.Format + 1), Is.True);
    }

    [Test]
    public async Task A_count_with_decimals_is_read_rounded_and_an_unreadable_reply_is_an_error_not_a_crash()
    {
        // Riot gives effective healing and shielding with decimals (it once took the app down).
        var games = new[] { Game(1, RiotQueues.Aram, 103, 238, true) };
        ServeWorker(new() { [450] = ["NA1_1"] }, games);
        _http.Routes[Base + "v1/riot/matches"] = _ =>
        {
            var node = JsonNode.Parse(JsonSerializer.Serialize(new { matches = games, pending = Array.Empty<string>() }, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
            node["matches"]![0]!["players"]![0]!["stats"] = JsonNode.Parse("{\"healShield\": 1234.56, \"snowballs\": 7}");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(node.ToJsonString()) };
        };
        var history = await Client().GetHistoryAsync(Account, false, null, CancellationToken.None);
        Assert.That(history.Error, Is.Null);
        Assert.That((history.Matches[0].Players[0].Stats!.HealShield, history.Matches[0].Players[0].Stats!.Snowballs), Is.EqualTo((1235, 7)));

        _http.Routes[Base + "v1/riot/match-ids"] = _ => Ok(new { ids = new Dictionary<string, string[]> { ["450"] = ["NA1_2", "NA1_1"] } });
        _http.Routes[Base + "v1/riot/matches"] = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"matches\": [{\"v\": \"four\"}]}") };
        var broken = await Client().GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(broken.Error, Is.Not.Null);
        Assert.That(broken.Matches, Has.Count.EqualTo(1), "the games already in are kept");
    }

    [Test]
    public async Task After_a_week_away_every_game_since_the_last_refresh_is_fetched()
    {
        var games = Enumerable.Range(1, 50).Select(n => Game(n, RiotQueues.RankedSolo, 103, 238, true)).ToList();
        ServeWorker(new() { [420] = games.Select(g => g.Id).Reverse().ToArray() }, games);
        var client = Client();
        Assert.That((await client.GetHistoryAsync(Account, false, null, CancellationToken.None)).Matches, Has.Count.EqualTo(50));

        // 100 games later (more than one page of 100 since the newest saved game, with the hour of overlap):
        games.AddRange(Enumerable.Range(51, 100).Select(n => Game(n, RiotQueues.RankedSolo, 103, 238, n % 2 == 0)));
        ServeWorker(new() { [420] = games.Select(g => g.Id).Reverse().ToArray() }, games);
        _http.Requests.Clear();
        var history = await client.GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);

        Assert.That(history.Matches, Has.Count.EqualTo(150), "no gap");
        Assert.That(history.Matches.Select(m => m.Id).Distinct().Count(), Is.EqualTo(150));
        Assert.That(_http.Count("v1/riot/match-ids"), Is.EqualTo(2), "a second page for the queue that filled the first");
        Assert.That(Body("v1/riot/match-ids"), Does.Contain("\"queues\":[420]").And.Contain("\"start\":100"), "only that queue asks again");
        Assert.That(_http.Count("v1/riot/matches"), Is.EqualTo(10), "the 100 new games, 10 a request");
    }

    [Test]
    public async Task When_Riot_is_busy_it_waits_as_told_and_finishes_the_rest()
    {
        var games = Enumerable.Range(1, 30).Select(n => Game(n, RiotQueues.RankedSolo, 103, 238, true)).ToList();
        var calls = 0;
        ServeWorker(new() { [420] = games.Select(g => g.Id).Reverse().ToArray() }, games, asked =>
            ++calls == 1 ? (asked[..5], asked[5..], 7) : (asked, [], null));
        var reports = new List<RiotHistory>();

        var history = await Client().GetHistoryAsync(Account, false, new Progress<RiotHistory>(reports.Add), CancellationToken.None);

        Assert.That(history.Matches, Has.Count.EqualTo(30));
        Assert.That(history.Pending, Is.Zero);
        Assert.That(history.Error, Is.Null);
        Assert.That(_waits, Is.EqualTo(new[] { TimeSpan.FromSeconds(7) }), "Riot's Retry-After");
        Assert.That(history.CheckedAt, Is.Not.Null);
    }

    [Test]
    public async Task Games_still_pending_are_fetched_at_the_next_refresh_even_within_the_hour()
    {
        var games = Enumerable.Range(1, 5).Select(n => Game(n, RiotQueues.RankedSolo, 103, 238, true)).ToList();
        var calls = 0;
        ServeWorker(new() { [420] = games.Select(g => g.Id).ToArray() }, games, asked => ++calls == 1 ? (asked[..2], asked[2..], 5) : ([], asked, 5));

        var history = await Client().GetHistoryAsync(Account, false, null, CancellationToken.None);
        Assert.That(history.Pending, Is.EqualTo(3));
        Assert.That(_waits, Has.Count.EqualTo(12), "a few tries, then it gives up until the next refresh");
        Assert.That(history.Error, Does.Contain("busy"));
        Assert.That(history.CheckedAt, Is.Null, "not counted as checked");

        ServeWorker(new() { [420] = games.Select(g => g.Id).ToArray() }, games);
        var next = await Client().GetHistoryAsync(Account, false, null, CancellationToken.None);
        Assert.That((next.Matches.Count, next.Pending, next.Error), Is.EqualTo((5, 0, (string?)null)));
    }

    [Test]
    public async Task A_server_problem_keeps_the_saved_games_and_says_what_failed()
    {
        var games = new[] { Game(1, RiotQueues.RankedSolo, 103, 238, true) };
        ServeWorker(new() { [420] = ["NA1_1"] }, games);
        await Client().GetHistoryAsync(Account, false, null, CancellationToken.None);

        _http.Routes[Base + "v1/riot/match-ids"] = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{\"code\":\"unavailable\"}") };
        var history = await Client().GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(history.Matches.Single().Id, Is.EqualTo("NA1_1"));
        Assert.That(history.Error, Does.Contain("aren't available"));

        _http.Offline = true;
        var offline = await Client().GetHistoryAsync(Account, forceRefresh: true, null, CancellationToken.None);
        Assert.That(offline.Matches, Has.Count.EqualTo(1));
        Assert.That(offline.Error, Does.Contain("Can't reach"));
    }

    [Test]
    public async Task Looking_up_a_Riot_ID_and_removing_the_account()
    {
        ServeWorker(new() { [420] = ["NA1_1"] }, [Game(1, RiotQueues.RankedSolo, 103, 238, true)]);
        var client = Client();
        var account = await client.FindAccountAsync("TBiggs", "1414", "na1");
        Assert.That(account, Is.EqualTo(Account));
        Assert.That(Body("v1/riot/account"), Is.EqualTo("{\"platform\":\"na1\",\"name\":\"TBiggs\",\"tag\":\"1414\"}"));

        _http.Routes[Base + "v1/riot/account"] = _ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"code\":\"not_found\"}") };
        var missing = (await Assert.ThrowsAsync<RiotException>(() => client.FindAccountAsync("Nobody", "000", "na1")))!;
        Assert.That(missing.NotFound, Is.True);

        await client.GetHistoryAsync(Account, false, null, CancellationToken.None);
        Assert.That(Directory.Exists(client.CacheFolder), Is.True);
        await client.ClearAsync(CancellationToken.None);
        Assert.That(Directory.Exists(client.CacheFolder), Is.False);
    }

    private sealed class MovableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Test]
    public async Task Players_ranks_are_asked_for_together_and_reused_for_ten_minutes()
    {
        var asked = new List<string>();
        _http.Routes[Base + "v1/riot/ranks"] = request =>
        {
            asked.Add(request.Content!.ReadAsStringAsync().Result);
            return Ok(new
            {
                players = new Dictionary<string, object[]>
                {
                    [Me] = [new { queue = "RANKED_SOLO_5x5", tier = "GOLD", division = "II", lp = 64, wins = 30, losses = 25, hotStreak = true, veteran = false, freshBlood = false, inactive = false }],
                    [Them] = [],
                },
                pending = Array.Empty<string>(),
            });
        };
        var clock = new MovableClock(DateTimeOffset.UtcNow);
        var client = Client(clock);

        var ranks = await client.GetRanksAsync("na1", [Me, Them, "removed"]);
        Assert.That(ranks[Me].Single(), Is.EqualTo(new RiotRank("RANKED_SOLO_5x5", "GOLD", "II", 64, 30, 25, HotStreak: true)));
        Assert.That(ranks[Them], Is.Empty, "unranked");
        Assert.That(ranks.ContainsKey("removed"), Is.False, "a player taken out has no PUUID to ask with");
        Assert.That(asked.Single(), Does.Not.Contain("removed"));

        clock.Now += TimeSpan.FromMinutes(9);
        await client.GetRanksAsync("na1", [Me, Them]);
        Assert.That(asked, Has.Count.EqualTo(1), "reused within ten minutes");
        clock.Now += TimeSpan.FromMinutes(2);
        await client.GetRanksAsync("na1", [Me]);
        Assert.That(asked, Has.Count.EqualTo(2), "asked again after");
        Assert.That(_http.Requests.All(r => !r.RequestUri!.ToString().Contains(Me)), Is.True, "PUUIDs only in the body");
    }

    [Test]
    public async Task Players_Riot_was_too_busy_for_are_asked_once_more_then_left_out()
    {
        var rounds = 0;
        _http.Routes[Base + "v1/riot/ranks"] = _ => ++rounds == 1
            ? Ok(new { players = new Dictionary<string, object[]> { [Me] = [] }, pending = new[] { Them }, retryAfter = 3 })
            : new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{\"code\":\"rate_limited\",\"retryAfter\":3}") };
        var ranks = await Client().GetRanksAsync("na1", [Me, Them]);
        Assert.That(ranks.Keys, Is.EqualTo(new[] { Me }));
        Assert.That((rounds, _waits.Single()), Is.EqualTo((2, TimeSpan.FromSeconds(3))));

        _http.Routes[Base + "v1/riot/ranks"] = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{\"code\":\"limited\"}") };
        await Assert.ThrowsAsync<RiotException>(() => Client().GetRanksAsync("na1", [Them]));
    }

    [Test]
    public void Your_games_with_a_player_count_beside_and_against_you_without_remakes()
    {
        RiotMatch With(long n, bool win, bool together, bool remake = false)
        {
            var game = Game(n, RiotQueues.RankedSolo, 103, 238, win, remake: remake);
            return game with { Players = [game.Players[0], game.Players[1] with { Team = together ? 100 : 200 }] };
        }
        var matches = new[] { With(1, true, true), With(2, false, true), With(3, true, false), With(4, true, false, remake: true), Game(5, RiotQueues.RankedSolo, 103, 238, true) with { Players = [Game(5, 420, 103, 238, true).Players[0]] } };
        Assert.That(PlayerTogether.For(matches, Me, Them), Is.EqualTo(new PlayerTogether(2, 1, 1, 1)));
        Assert.That(PlayerTogether.For(matches, Me, Me), Is.EqualTo(new PlayerTogether(0, 0, 0, 0)), "not with yourself");
    }

    // ── Post-game summaries, LP history, timelines, removed players ─────────────────────────────────

    private static readonly Dictionary<int, string> Names = new() { [103] = "Ahri", [238] = "Zed", [157] = "Yasuo", [86] = "Garen" };
    private static string? Name(int key) => Names.GetValueOrDefault(key);
    private const long Hour = 3_600_000;

    [Test]
    public void A_post_game_summary_counts_wins_against_that_opponent_and_adds_the_best_fact()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        long At(double hoursAgo) => now.ToUnixTimeMilliseconds() - (long)(hoursAgo * Hour);
        // Three wins against Zed weeks ago, a loss, then today's win: the first against Zed in 20 days.
        var history = History(
            Game(1, 420, 103, 238, true, start: At(24 * 22)), Game(2, 420, 103, 238, true, start: At(24 * 21)), Game(3, 420, 103, 238, true, start: At(24 * 20)),
            Game(4, 420, 103, 157, false, start: At(30)), Game(5, 420, 103, 238, false, start: At(28)),
            Game(6, 420, 103, 238, true, start: At(2)));
        var (recaps, rollup) = GameRecaps.For(history, At(29), now, Name);

        Assert.That(recaps.Select(r => r.MatchId), Is.EqualTo(new[] { "NA1_6" }), "only games from the last 24 hours get their own summary");
        Assert.That(recaps[0].Title, Is.EqualTo("Victory as Ahri"));
        Assert.That(recaps[0].Text, Is.EqualTo("5/2/7, your 4th win against Zed. First win against Zed in 19 days."));
        Assert.That(rollup, Is.Not.Null, "the loss to Zed 28 hours ago is in the roll-up");
        Assert.That(rollup!.Games, Is.EqualTo(1));
        Assert.That(rollup.Text, Does.StartWith("1 more game since"));
    }

    [Test]
    public void Streaks_and_firsts_are_noticed_and_aram_stays_apart()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        long At(double hoursAgo) => now.ToUnixTimeMilliseconds() - (long)(hoursAgo * Hour);
        var streak = History(Game(1, 420, 103, 157, true, start: At(5)), Game(2, 420, 103, 157, true, start: At(4)), Game(3, 420, 103, 157, true, start: At(3)));
        Assert.That(GameRecaps.For(streak, At(3.5), now, Name).Recaps[0].Text, Does.EndWith("3 wins in a row."));

        var ended = History(Game(1, 420, 103, 157, false, start: At(5)), Game(2, 420, 103, 157, false, start: At(4)), Game(3, 420, 103, 157, false, start: At(3)),
            Game(4, 420, 103, 157, true, start: At(1)));
        Assert.That(GameRecaps.For(ended, At(2), now, Name).Recaps[0].Text, Is.EqualTo("5/2/7, your 1st win against Yasuo. Ends a 3-game losing streak."));

        // ARAM: no lane opponent, and the Rift's streak doesn't carry over.
        var aram = History(Game(1, 420, 103, 157, true, start: At(5)), Game(2, 420, 103, 157, true, start: At(4)), Game(3, 420, 103, 157, true, start: At(3)),
            Game(4, RiotQueues.Aram, 86, 103, true, null, start: At(1)));
        var recap = GameRecaps.For(aram, At(2), now, Name).Recaps.Single();
        Assert.That((recap.Title, recap.Text), Is.EqualTo(("Victory as Garen", "5/2/7 in ARAM.")));

        // Remakes don't get one.
        Assert.That(GameRecaps.For(History(Game(1, 420, 103, 238, false, remake: true, start: At(1))), At(2), now, Name).Recaps, Is.Empty);
    }

    [TestCase(1, "1st")]
    [TestCase(2, "2nd")]
    [TestCase(3, "3rd")]
    [TestCase(11, "11th")]
    [TestCase(22, "22nd")]
    [TestCase(113, "113th")]
    public void English_ordinals(int n, string expected) => Assert.That(RosterControl.Core.Localization.L.Ordinal(n), Is.EqualTo(expected));

    [Test]
    public void The_lp_history_records_changes_and_notices_promotions()
    {
        var history = new List<RankSnapshot>();
        var t0 = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        RiotRank Solo(string tier, string division, int lp, int wins) => new("RANKED_SOLO_5x5", tier, division, lp, wins, 10);

        var first = RankHistory.Record(history, Me, [Solo("GOLD", "I", 80, 20)], t0);
        Assert.That(first.Single().Kind, Is.EqualTo(RankChangeKind.Placed));
        Assert.That(RankHistory.Record(history, Me, [Solo("GOLD", "I", 80, 20)], t0.AddHours(1)), Is.Empty);
        Assert.That(history, Has.Count.EqualTo(1), "an unchanged rank isn't saved again");

        RankHistory.Record(history, Me, [Solo("GOLD", "I", 99, 21)], t0.AddHours(2));
        var up = RankHistory.Record(history, Me, [Solo("PLATINUM", "IV", 15, 22)], t0.AddHours(3)).Single();
        Assert.That((up.Kind, up.Before!.Tier, up.After.Tier), Is.EqualTo((RankChangeKind.Promoted, "GOLD", "PLATINUM")));
        var down = RankHistory.Record(history, Me, [Solo("GOLD", "I", 75, 22)], t0.AddHours(4)).Single();
        Assert.That(down.Kind, Is.EqualTo(RankChangeKind.Demoted));
        Assert.That(history.Select(s => s.Ladder), Is.EqualTo(new[] { 1580, 1599, 1615, 1575 }), "one scale across tiers: Gold I 99 LP is just under Platinum IV 0");
        Assert.That(RankLadder.Value("MASTER", "I", 120), Is.EqualTo(2920));
        Assert.That(RankLadder.Value("CHALLENGER", "I", 900), Is.EqualTo(3700), "Master and up share one LP ladder");
    }

    [Test]
    public async Task A_timeline_is_asked_for_once_and_then_read_from_the_device()
    {
        var calls = 0;
        _http.Routes[Base + "v1/riot/timeline"] = _ =>
        {
            calls++;
            return Ok(new { timeline = new { v = 1, id = "NA1_7", frames = new[] { new { t = 0, p = new[] { new[] { 500, 0, 0, 1 } } } },
                events = new object[] { new { t = 10, k = "buy", p = 0, item = 1056 }, new { t = 90, k = "skill", p = 0, slot = 1 } } } });
        };
        var timeline = await Client().GetTimelineAsync("na1", "NA1_7", CancellationToken.None);
        Assert.That(timeline.Events.Select(e => (e.K, e.Item, e.Slot)), Is.EqualTo(new[] { ("buy", 1056, 0), ("skill", 0, 1) }));
        Assert.That(timeline.Frames[0].Gold(0), Is.EqualTo(500));
        Assert.That(Body("v1/riot/timeline"), Does.Contain("\"id\":\"NA1_7\""));
        var again = await Client().GetTimelineAsync("na1", "NA1_7", CancellationToken.None);
        Assert.That((calls, again.Events.Count), Is.EqualTo((1, 2)), "the second time comes from the device");
        Assert.That(Client().GetSavedTimeline("NA1_7")?.Events.Count, Is.EqualTo(2), "on the device, without asking");
        Assert.That(Client().GetSavedTimeline("NA1_9"), Is.Null);

        // Version 2 adds level-ups.
        _http.Routes[Base + "v1/riot/timeline"] = _ => Ok(new { timeline = new { v = 2, id = "NA1_9", frames = new[] { new { t = 0, p = new[] { new[] { 500, 0, 0, 1 } } } },
            events = new object[] { new { t = 371, k = "level", p = 0, level = 6 } } } });
        var v2 = await Client().GetTimelineAsync("na1", "NA1_9", CancellationToken.None);
        Assert.That(v2.Events.Single().Level, Is.EqualTo(6));
        Assert.That(Client().GetSavedTimeline("NA1_9")?.V, Is.EqualTo(2));

        // A game needing version 3 (positions, wards, the support quest): asked for again; if the server can't, the saved one does.
        _http.Routes[Base + "v1/riot/timeline"] = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{\"code\":\"unavailable\"}") };
        Assert.That((await Client().GetTimelineAsync("na1", "NA1_9", CancellationToken.None, minVersion: 3)).V, Is.EqualTo(2));
        _http.Routes[Base + "v1/riot/timeline"] = _ => Ok(new { timeline = new { v = 3, id = "NA1_9", frames = new[] { new { t = 0, p = new[] { new[] { 500, 0, 0, 1, 554, 581 } } } },
            events = new object[] { new { t = 371, k = "level", p = 0, level = 6 }, new { t = 400, k = "ward", p = 0, ward = "control" }, new { t = 420, k = "kill", p = 0, victim = 1, x = 7000, y = 7100 } } } });
        var v3 = await Client().GetTimelineAsync("na1", "NA1_9", CancellationToken.None, minVersion: 3);
        Assert.That((v3.V, v3.Frames[0].X(0), v3.Frames[0].Y(0), v3.Events[1].Ward, v3.Events[2].X), Is.EqualTo((3, 554, 581, "control", 7000)));
        Assert.That(Client().GetSavedTimeline("NA1_9")?.V, Is.EqualTo(3), "kept in the newer version");

        // Version 4 adds jungle CS and the monsters' helpers and places; a version newer than the app knows is read and kept too
        // (a server update mustn't stop an older app saving timelines).
        _http.Routes[Base + "v1/riot/timeline"] = _ => Ok(new { timeline = new { v = 4, id = "NA1_10", frames = new[] { new { t = 0, p = new[] { new[] { 900, 8, 450, 2, 555, 581, 6 } } } },
            events = new object[] { new { t = 600, k = "monster", p = 0, team = 100, monster = "DRAGON", assists = new[] { 1 }, x = 9866, y = 4414 } } } });
        var v4 = await Client().GetTimelineAsync("na1", "NA1_10", CancellationToken.None, minVersion: 4);
        Assert.That((v4.Frames[0].JungleCs(0), v4.Frames[0].Cs(0), v4.Events[0].Assists, v4.Events[0].X), Is.EqualTo((6, 8, (IReadOnlyList<int>?)new[] { 1 }, 9866)));
        _http.Routes[Base + "v1/riot/timeline"] = _ => Ok(new { timeline = new { v = 99, id = "NA1_11", frames = new[] { new { t = 0, p = new[] { new[] { 500, 0, 0, 1, 0, 0, 0, 7 } } } },
            events = Array.Empty<object>() } });
        Assert.That((await Client().GetTimelineAsync("na1", "NA1_11", CancellationToken.None, minVersion: 4)).V, Is.EqualTo(99));
        Assert.That(Client().GetSavedTimeline("NA1_11")?.V, Is.EqualTo(99));

        _http.Routes[Base + "v1/riot/timeline"] = _ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"code\":\"not_found\"}") };
        var ex = await Assert.ThrowsAsync<RiotException>(() => Client().GetTimelineAsync("na1", "NA1_8", CancellationToken.None));
        Assert.That(ex!.NotFound, Is.True);
    }

    [Test]
    public void A_removed_player_reads_as_removed()
    {
        var json = """{"puuid":"","name":"","tag":"","team":200,"position":"MIDDLE","champion":238,"win":false,"kills":1,"deaths":5,"assists":2,"level":14,"cs":150,"gold":9000,"damage":15000,"taken":12000,"vision":20,"items":[0,0,0,0,0,0,0],"spells":[4,14],"runes":null,"removed":true,"ph":"abc"}""";
        var player = JsonSerializer.Deserialize<RiotPlayer>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.That((player.Removed, player.Name, player.Champion), Is.EqualTo((true, "", 238)));
    }

    // ── Insights, played builds, goals ─────────────────────────────────────────────────────────────

    /// <summary>Games at given local times (UTC here), each 25 minutes, oldest first.</summary>
    private static RiotHistory At(params (DateTime Start, int Mine, int Theirs, bool Win)[] games) =>
        History([.. games.Select((g, i) => Game(i + 1, 420, g.Mine, g.Theirs, g.Win, start: new DateTimeOffset(g.Start, TimeSpan.Zero).ToUnixTimeMilliseconds()))]);

    [Test]
    public void Insights_count_weekdays_sittings_champions_and_opponents()
    {
        var monday = new DateTime(2026, 11, 30, 20, 0, 0);
        var history = At(
            (monday, 103, 238, true), (monday.AddMinutes(30), 103, 238, true), (monday.AddMinutes(60), 103, 157, false), (monday.AddMinutes(90), 103, 157, false),
            (monday.AddDays(5), 86, 238, true), (monday.AddDays(5).AddHours(3), 86, 238, false));
        var insights = new PlayerInsights(history, _ => true, TimeZoneInfo.Utc);

        Assert.That(insights.Games, Has.Count.EqualTo(6));
        var weekdays = insights.Weekdays();
        Assert.That((weekdays[0].Key, weekdays[0].Games, weekdays[0].Wins), Is.EqualTo((DayOfWeek.Monday, 4, 2)));
        Assert.That((weekdays[5].Key, weekdays[5].Games), Is.EqualTo((DayOfWeek.Saturday, 2)));
        Assert.That(insights.TimesOfDay()[5].Games, Is.EqualTo(6), "all six start between 20:00 and 24:00");
        // Monday's four games are one sitting; Saturday's two are three hours apart: two sittings.
        Assert.That(insights.Sessions().Select(s => s.Count), Is.EqualTo(new[] { 4, 1, 1 }));
        Assert.That(insights.SessionGames().Select(b => (b.Games, b.Wins)), Is.EqualTo(new[] { (3, 2), (1, 1), (1, 0), (1, 0), (0, 0) }));
        Assert.That(insights.Champions().Select(c => (c.Champion, c.Games, c.Wins)), Is.EqualTo(new[] { (103, 4, 2), (86, 2, 1) }));
        Assert.That(insights.Opponents().Select(o => (o.Key, o.Games, o.Wins)), Is.EqualTo(new[] { (238, 4, 3), (157, 2, 0) }));
        Assert.That(insights.Weeks().Select(w => w.Games), Is.EqualTo(new[] { 6 }), "the same Monday-to-Sunday week");
        Assert.That(insights.Form().Select(p => p.WinRate), Is.EqualTo(new[] { 3 / 5.0, 3 / 6.0 }), "from the fifth game");
        Assert.That(insights.Days(), Has.Count.EqualTo(2));
    }

    [Test]
    public void Played_builds_group_by_finished_items_and_runes_and_save_as_a_build()
    {
        static ItemInfo Info(int id, ItemTier tier) => new(id.ToString(), "Item " + id, "", "", 3000, [], [], [], "", true, true, tier);
        ItemInfo? Item(int id) => id switch
        {
            3089 or 6655 or 3135 => Info(id, ItemTier.Legendary),
            3020 => Info(id, ItemTier.Boots),
            _ => Info(id, ItemTier.Basic),
        };
        RiotMatch With(long n, bool win, params int[] items)
        {
            var g = Game(n, 420, 103, 238, win);
            return g with { Players = [g.Players[0] with { Items = [.. items, 3340] }, g.Players[1]] };
        }
        var history = History(With(1, true, 6655, 3020, 3089, 0, 0, 0), With(2, true, 3089, 6655, 3020, 0, 0, 0), With(3, false, 6655, 3135, 0, 0, 0, 0), With(4, true, 1056, 0, 0, 0, 0, 0));
        var builds = PlayedBuilds.For(history, 103, null, Item);
        Assert.That(builds.Select(b => (b.Games, b.Wins)), Is.EqualTo(new[] { (2, 2), (1, 0) }), "the same items in any order are one build; a game without two finished items isn't one");
        Assert.That(builds[0].Items, Is.EqualTo(new[] { 3089, 6655, 3020 }), "the newest game's inventory order");

        var build = PlayedBuilds.ToBuild(builds[0], "Ahri", "From your games", "16.23.1", key => key == 4 ? "SummonerFlash" : "SummonerDot");
        Assert.That(build.Runes.PrimaryPerks, Is.EqualTo(new[] { 8112, 8139, 8138, 8135 }));
        Assert.That(build.Runes.SubPerks, Is.EqualTo(new[] { 8304, 8347 }));
        Assert.That(build.Runes.Shards, Is.EqualTo(new[] { 5008, 5008, 5001 }));
        Assert.That(build.Items.Blocks[1].Items, Is.EqualTo(new[] { "3089", "6655", "3020" }));
        Assert.That(build.SummonerSpells, Is.EqualTo(new[] { "SummonerFlash", "SummonerDot" }));
    }

    [Test]
    public void Goals_measure_stats_win_rates_ranks_and_habits()
    {
        var now = DateTimeOffset.UtcNow;
        var today = now.UtcDateTime.Date.AddHours(1);
        var history = At([.. Enumerable.Range(0, 10).Select(i => (today.AddDays(-10 + i), 103, 238, i % 3 != 0)),
            (today.AddMinutes(30), 103, 238, false), (today.AddMinutes(60), 103, 238, false), (today.AddMinutes(90), 103, 238, false)]);
        history = history with { Ranks = [new RiotRank("RANKED_SOLO_5x5", "GOLD", "II", 50, 40, 30)] };

        // KDA: every game is 5/2/7 = 6.0.
        var kda = Goals.Progress(new Goal("k", Me, GoalKind.Stat, now, Stat: GoalStat.Kda, Target: 4, LastGames: 5), history, [], now, TimeZoneInfo.Utc);
        Assert.That((kda.Current, kda.Reached, kda.Games), Is.EqualTo((6.0, true, 5)));
        Assert.That(kda.Points, Has.Count.EqualTo(13));

        var wins = Goals.Progress(new Goal("w", Me, GoalKind.WinRate, now, Target: 0.6, LastGames: 10), history, [], now, TimeZoneInfo.Utc);
        Assert.That(wins.Current, Is.EqualTo(0.4).Within(1e-9), "4 of the last 10");
        Assert.That(wins.Reached, Is.False);

        var rank = Goals.Progress(new Goal("r", Me, GoalKind.Rank, now.AddDays(-30), Tier: "PLATINUM", Division: "IV"), history, [], now, TimeZoneInfo.Utc);
        Assert.That((rank.Current, rank.Target), Is.EqualTo((1450.0, 1600.0)), "Gold II 50 LP: Gold from 1200, II from +200");
        Assert.That(rank.GamesNeeded, Is.Null, "at 46% recently, not climbing");

        var habit = new Goal("h", Me, GoalKind.Habit, now, Habit: HabitKind.StopAfterLosses, Limit: 3);
        Assert.That(Goals.Progress(habit, history, [], now, TimeZoneInfo.Utc).Current, Is.EqualTo(3));
        Assert.That(Goals.HabitBroken(habit, history, now, TimeZoneInfo.Utc), Is.True);
        Assert.That(Goals.HabitBroken(habit with { Habit = HabitKind.MaxGamesPerDay, Limit = 5 }, history, now, TimeZoneInfo.Utc), Is.False, "3 games today");
    }

    [Test]
    public void Played_with_counts_teammates_in_two_or_more_games_and_leaves_removed_players_out()
    {
        RiotMatch With(long n, bool win, string mate, bool removed = false)
        {
            var g = Game(n, 420, 103, 238, win);
            var friend = Player(removed ? "" : mate, removed ? "" : "Friend" + mate, 100, "JUNGLE", 64, win, 3, 3, 9) with { Removed = removed };
            return g with { Players = [.. g.Players, friend] };
        }
        var history = History(With(1, true, "duo-a"), With(2, false, "duo-a"), With(3, true, "duo-a"), With(4, true, "once-b"), With(5, true, "", removed: true), With(6, true, "", removed: true));
        var mates = new PlayerInsights(history, _ => true).Teammates();
        Assert.That(mates.Select(t => (t.Puuid, t.Games, t.Wins)), Is.EqualTo(new[] { ("duo-a", 3, 2) }), "once isn't 'played with'; removed players can't be told apart");
        Assert.That(mates[0].RiotId, Is.EqualTo("Friendduo-a#NA1"));
        Assert.That(mates[0].Champions, Is.EqualTo(new[] { 64 }));
        // Their own numbers: 3/3/9 every game, in the jungle, half of the team's damage (20,000 each).
        Assert.That((mates[0].Kda, mates[0].Role, mates[0].DamageShare), Is.EqualTo((4.0, Core.Model.Position.Jungle, 0.5)));

        // Played against: the same opponent in all six games; the record is yours.
        var rivals = new PlayerInsights(history, _ => true).Rivals();
        Assert.That(rivals.Select(r => (r.Puuid, r.Games, r.Wins, r.Role)), Is.EqualTo(new[] { (Them, 6, 5, (Core.Model.Position?)Core.Model.Position.Middle) }));
    }

    [Test]
    public void The_nemesis_list_puts_the_enemy_champions_you_lose_to_most_first_with_how_they_beat_you()
    {
        var history = History(Game(1, 420, 103, 238, win: false), Game(2, 420, 103, 238, win: false), Game(3, 420, 103, 238, win: true),
            Game(4, 420, 103, 157, win: true), Game(5, 420, 103, 157, win: true), Game(6, 420, 103, 86, win: false));
        // Only the first game has a timeline: the opponent (player 1) killed you twice, a tower once.
        var killers = new Dictionary<string, IReadOnlyList<int>> { ["NA1_1"] = [1, 1, -1] };
        var nemeses = new PlayerInsights(history, _ => true).Nemeses(id => killers.GetValueOrDefault(id));

        Assert.That(nemeses.Select(n => (n.Champion, n.Games, n.Wins)), Is.EqualTo(new[] { (238, 3, 1), (157, 2, 2) }), "worst first; Garen once isn't enough");
        var zed = nemeses[0];
        Assert.That((zed.KillsOnYou, zed.TimelineGames), Is.EqualTo((2.0, 1)));
        Assert.That((zed.Kda, zed.DamageShare, zed.Role), Is.EqualTo((0.6, 1.0, (Core.Model.Position?)Core.Model.Position.Middle)), "1/5/2; alone on their team");
        Assert.That(new PlayerInsights(history, _ => true).Nemeses()[0].KillsOnYou, Is.NaN, "no timelines");
    }

    [Test]
    public void Duo_partners_are_the_champions_beside_you_in_the_partner_role()
    {
        RiotMatch Bot(long n, bool win, int support)
        {
            var g = Game(n, 420, 103, 238, win, position: "BOTTOM");
            return g with { Players = [.. g.Players, Player("sup" + n, "Sup", 100, "UTILITY", support, win, 0, 2, 12)] };
        }
        var history = History(Bot(1, true, 412), Bot(2, true, 412), Bot(3, false, 412), Bot(4, false, 89), Bot(5, false, 89));
        var insights = new PlayerInsights(history, _ => true);

        Assert.That(PlayerInsights.PartnerRole(Core.Model.Position.Bottom), Is.EqualTo(Core.Model.Position.Support));
        Assert.That(PlayerInsights.PartnerRole(Core.Model.Position.Middle), Is.EqualTo(Core.Model.Position.Jungle));
        Assert.That(PlayerInsights.PartnerRole(null), Is.Null);
        Assert.That(insights.Partners(Core.Model.Position.Support).Select(b => (b.Key, b.Games, b.Wins)), Is.EqualTo(new[] { (412, 3, 2), (89, 2, 0) }));
    }

    [Test]
    public void An_lp_change_says_how_many_ranked_games_it_covers()
    {
        var t = DateTimeOffset.UtcNow;
        var before = new RankSnapshot(Me, "RANKED_SOLO_5x5", "GOLD", "II", 64, 41, 33, t);
        Assert.That(RankHistory.GamesBetween(before, before with { Lp = 12, Tier = "GOLD", Division = "I", Wins = 43, At = t.AddHours(5) }), Is.EqualTo((2, 2)));
        Assert.That(RankHistory.GamesBetween(before, before with { Lp = 40, Wins = 42, Losses = 35 }), Is.EqualTo((3, 1)));
        Assert.That(RankHistory.GamesBetween(before, before with { Lp = 50 }), Is.EqualTo((0, 0)), "decay or an adjustment");
    }

    [Test]
    public void Lp_per_game_is_exact_after_one_game_and_estimated_across_several()
    {
        var t0 = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        RiotMatch Ranked(long n, bool win, double endHours) => Game(n, 420, 103, 238, win, start: t0.AddHours(endHours).ToUnixTimeMilliseconds() - 1500_000);
        var history = History(Ranked(1, true, 1), Ranked(2, true, 3), Ranked(3, false, 4), Ranked(4, true, 5));
        RankSnapshot Snap(double hours, string division, int lp, int wins, int losses) => new(Me, "RANKED_SOLO_5x5", "GOLD", division, lp, wins, losses, t0.AddHours(hours));
        // Checked after game 1 (one win: +22, exact), then not until after games 2-4 (2W 1L: +48 in one change).
        var snapshots = new[] { Snap(0.5, "II", 42, 40, 33), Snap(1.5, "II", 64, 41, 33), Snap(6, "I", 12, 43, 34) };

        var (points, games, typical) = LpPerGame.For(history, snapshots, Me, "RANKED_SOLO_5x5");
        Assert.That(typical, Is.EqualTo(new TypicalLp(22, 22, 1)), "no loss seen yet: it mirrors the gain");
        Assert.That(games.Select(g => (g.MatchId, g.Change, g.Estimated, g.Unusual)), Is.EqualTo(new[]
        {
            ("NA1_1", 22, false, false),
            // Usual gain and loss 22, both moved by 8⅔ so 2 wins and 1 loss make +48: more than a third off, so flagged.
            ("NA1_2", 31, true, true), ("NA1_3", -14, true, true), ("NA1_4", 31, true, true),
        }));
        Assert.That(games.Where(g => g.Estimated).Sum(g => g.Change), Is.EqualTo(48), "the shares add up to the real change");
        Assert.That(points.Select(p => p.Estimated), Is.EqualTo(new[] { false, false, true, true, false }), "a point for each game between, the last ends at the check");

        // Games not on the device: evenly spread points, no per-game numbers; a change that doesn't fit (decay) is split evenly.
        var (fewer, none, _) = LpPerGame.For(History(), snapshots, Me, "RANKED_SOLO_5x5");
        Assert.That((fewer.Count(p => p.Estimated), none.Count), Is.EqualTo((2, 0)));
        var decay = new[] { Snap(0, "II", 50, 40, 33), Snap(10, "II", 30, 42, 33) };
        var (_, split, _) = LpPerGame.For(History(Ranked(5, true, 2), Ranked(6, true, 3)), decay, Me, "RANKED_SOLO_5x5");
        Assert.That(split.Select(g => g.Change), Is.EqualTo(new[] { -10, -10 }), "two wins and −20 overall (decay too): no win share fits, so it's split evenly");
    }

    [Test]
    public void Lp_changes_follow_riots_promotion_demotion_and_decay_rules()
    {
        var t = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        RankSnapshot Snap(string tier, string division, int lp, int wins, int losses, double hours = 0) => new(Me, "RANKED_SOLO_5x5", tier, division, lp, wins, losses, t.AddHours(hours));
        var usual = new TypicalLp(25, 22, 5);
        // Promotion keeps the leftover and a division drop lands at 100 minus the shortfall: one scale, 100 LP a division.
        Assert.That(Snap("GOLD", "II", 15, 41, 30).Ladder - Snap("GOLD", "III", 90, 40, 30).Ladder, Is.EqualTo(25));
        Assert.That(Snap("SILVER", "IV", 85, 40, 31).Ladder - Snap("SILVER", "III", 5, 40, 30).Ladder, Is.EqualTo(-20));
        Assert.That(Snap("PLATINUM", "IV", 10, 41, 30).Ladder - Snap("GOLD", "I", 85, 40, 30).Ladder, Is.EqualTo(25), "a tier up keeps the leftover too");
        Assert.That(LpPerGame.Kind(Snap("GOLD", "III", 90, 40, 30), Snap("GOLD", "II", 15, 41, 30), usual), Is.EqualTo(LpSpanKind.Games));
        // Dropping a tier lands at 25, 50 or 75 LP: not the game's LP.
        Assert.That(LpPerGame.Kind(Snap("PLATINUM", "IV", 5, 40, 30), Snap("GOLD", "I", 50, 40, 31), usual), Is.EqualTo(LpSpanKind.TierDrop));
        Assert.That(LpPerGame.Kind(Snap("MASTER", "I", 10, 40, 30), Snap("DIAMOND", "I", 75, 40, 31), usual), Is.EqualTo(LpSpanKind.TierDrop));
        // No games: decay only from Diamond (50 a day) and Master up (75); otherwise a dodge or an adjustment.
        Assert.That(LpPerGame.Kind(Snap("DIAMOND", "II", 60, 40, 30), Snap("DIAMOND", "II", 10, 40, 30), usual), Is.EqualTo(LpSpanKind.Decay));
        Assert.That(LpPerGame.Kind(Snap("MASTER", "I", 200, 40, 30), Snap("MASTER", "I", 50, 40, 30), usual), Is.EqualTo(LpSpanKind.Decay));
        Assert.That(LpPerGame.Kind(Snap("GOLD", "II", 60, 40, 30), Snap("GOLD", "II", 50, 40, 30), usual), Is.EqualTo(LpSpanKind.Dodge));
        Assert.That(LpPerGame.Kind(Snap("GOLD", "II", 60, 40, 30), Snap("GOLD", "II", 70, 40, 30), usual), Is.EqualTo(LpSpanKind.Adjustment));
        // A new season: the record starts over, so no games can be worked out.
        Assert.That(LpPerGame.Kind(Snap("GOLD", "II", 60, 40, 30), Snap("SILVER", "I", 0, 3, 2), usual), Is.EqualTo(LpSpanKind.NewSeason));
        Assert.That(RankHistory.GamesBetween(Snap("GOLD", "II", 60, 40, 30), Snap("SILVER", "I", 0, 3, 2)), Is.EqualTo((0, 0)));

        // A game that dropped a tier shows at least the usual loss (more than the LP that was left), estimated, and
        // doesn't count toward the usual; the game before it was exact.
        var t0 = t;
        RiotMatch Ranked(long n, bool win, double endHours) => Game(n, 420, 103, 238, win, start: t0.AddHours(endHours).ToUnixTimeMilliseconds() - 1500_000);
        var snapshots = new[] { Snap("PLATINUM", "IV", 30, 40, 30, 0), Snap("PLATINUM", "IV", 9, 40, 31, 1.5), Snap("GOLD", "I", 75, 40, 32, 2.5) };
        var (_, games, typical) = LpPerGame.For(History(Ranked(1, false, 1), Ranked(2, false, 2)), snapshots, Me, "RANKED_SOLO_5x5");
        Assert.That(typical, Is.EqualTo(new TypicalLp(21, 21, 1)));
        Assert.That(games.Select(g => (g.MatchId, g.Change, g.Estimated, g.TierDrop)), Is.EqualTo(new[] { ("NA1_1", -21, false, false), ("NA1_2", -21, true, true) }));
    }

    [Test]
    public void The_usual_lp_is_the_players_own_middle_value_leaving_out_protected_games()
    {
        Assert.That(LpPerGame.Typical([]), Is.EqualTo(new TypicalLp(LpPerGame.DefaultGain, LpPerGame.DefaultLoss, 0)));
        // Wins of 24, 25, 26 and a doubled one (50, Aegis of Valor); losses of 21, 23 and a forgiven 0.
        var singles = new[] { (24, true), (-21, false), (50, true), (25, true), (0, false), (26, true), (-23, false) };
        Assert.That(LpPerGame.Typical(singles), Is.EqualTo(new TypicalLp(25, 22, 5)), "the doubled win and the free loss don't count");
        Assert.That(LpPerGame.Typical([(-18, false)]), Is.EqualTo(new TypicalLp(18, 18, 1)), "only losses seen: wins mirror them");
        // Only the latest changes count: LP per game drifts with MMR.
        var drift = Enumerable.Range(0, 30).Select(i => (i < 10 ? 10 : 28, true)).Append((-26, false));
        Assert.That(LpPerGame.Typical(drift).Gain, Is.EqualTo(28));

        var usual = new TypicalLp(25, 22, 5);
        Assert.That(LpPerGame.IsUnusual(26, 1, 1, usual), Is.False);
        Assert.That(LpPerGame.IsUnusual(50, 1, 1, usual), Is.True, "a doubled win");
        Assert.That(LpPerGame.IsUnusual(0, 1, 0, usual), Is.True, "a loss that cost nothing");
        Assert.That(LpPerGame.IsUnusual(-21 * 2 + 24, 3, 1, usual), Is.False, "1W 2L about as usual");
        Assert.That(LpPerGame.IsUnusual(75, 3, 2, usual), Is.True, "2W 1L for +75: something gave extra");
        Assert.That(LpPerGame.IsUnusual(50, 1, 1, new TypicalLp(20, 20, 0)), Is.False, "not until the usual is the player's own");
    }

    [Test]
    public void The_overlay_counter_counts_games_since_the_reset_in_the_picked_queues()
    {
        // Games 1-5 end an hour apart (game n ends at 1_796_000_000_000 + n hours + 25 min).
        var history = History(Game(1, 420, 103, 238, true), Game(2, 420, 103, 238, false), Game(3, 440, 103, 238, true),
            Game(4, 420, 103, 238, true, remake: true), Game(5, 450, 103, 238, false));
        var reset = DateTimeOffset.FromUnixTimeMilliseconds(1_796_000_000_000 + 3_600_000 + 1_600_000); // after game 1 ended
        var solo = new RecordOverlay { ResetAt = reset, Queues = [RiotQueues.RankedSolo] };
        Assert.That(OverlayRecord.Count(history, Me, solo, []), Is.EqualTo((0, 1, 0)), "game 1 was before the reset; the remake never counts");
        var ranked = new RecordOverlay { ResetAt = reset, Queues = [RiotQueues.RankedSolo, RiotQueues.RankedFlex] };
        Assert.That(OverlayRecord.Count(history, Me, ranked, []), Is.EqualTo((1, 1, 0)));
        var other = new RecordOverlay { ResetAt = default, Queues = [OverlayQueues.Other] };
        Assert.That(OverlayRecord.Count(History(Game(6, 490, 103, 238, true), Game(7, 420, 103, 238, true)), Me, other, []), Is.EqualTo((1, 0, 0)), "Quickplay is an other queue; Solo/Duo isn't");

        // A game the client said ended counts until Riot has it, then Riot's copy replaces it (no double count).
        var now = DateTimeOffset.UtcNow;
        var fromClient = new[] { new ClientGameResult(9, 420, true, false, now), new ClientGameResult(2, 420, false, false, now), new ClientGameResult(10, 420, false, true, now) };
        Assert.That(OverlayRecord.Count(history, Me, solo, fromClient), Is.EqualTo((1, 1, 1)), "game 9 waits for Riot; game 2 is Riot's already; 10 was a remake");
        Assert.That(OverlayRecord.GameId("NA1_5683061920"), Is.EqualTo(5683061920));

        // The same game reported twice counts once.
        Assert.That(OverlayRecord.Count(history, Me, solo, [.. fromClient, fromClient[0]]), Is.EqualTo((1, 1, 1)));

        // Reset pressed between Riot's end of game and the client's report: the client counted it, and so does Riot's copy.
        var riotEnd = DateTimeOffset.FromUnixTimeMilliseconds(1_796_000_000_000 + 3 * 3_600_000 + 1_500_000); // game 3 (Flex, a win)
        var between = new RecordOverlay { ResetAt = riotEnd.AddSeconds(5), Queues = [RiotQueues.RankedFlex] };
        var reported = new ClientGameResult(3, 440, true, false, riotEnd.AddSeconds(20));
        Assert.That(OverlayRecord.Count(History(), Me, between, [reported]), Is.EqualTo((1, 0, 1)), "the client's report, before Riot has it");
        Assert.That(OverlayRecord.Count(history, Me, between, [reported]), Is.EqualTo((1, 0, 0)), "Riot's copy: still 1-0, not 2-0 and not 0-0");
        Assert.That(OverlayRecord.Count(history, Me, between, []), Is.EqualTo((0, 0, 0)), "without the client's report, Riot's end time decides");
    }

    [Test]
    public void The_overlays_lp_change_is_from_the_last_check_before_the_reset()
    {
        var t = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        RankSnapshot Snap(double hours, int lp) => new(Me, "RANKED_SOLO_5x5", "GOLD", "II", lp, 40, 30, t.AddHours(hours));
        var snapshots = new[] { Snap(-5, 10), Snap(-1, 30), Snap(1, 55), Snap(2, 41) };
        Assert.That(OverlayRecord.LpChangeSince(snapshots, Me, "RANKED_SOLO_5x5", t), Is.EqualTo(11), "from 30 (before) to 41 (now)");
        Assert.That(OverlayRecord.LpChangeSince(snapshots, Me, "RANKED_SOLO_5x5", t.AddHours(-10)), Is.EqualTo(31), "history starts later: from its first check");
        Assert.That(OverlayRecord.LpChangeSince(snapshots, Me, "RANKED_FLEX_SR", t), Is.Null);
    }

    [Test]
    public void Overlay_looks_are_kept_in_range()
    {
        var style = new OverlayStyle { Preset = "huge", Layout = "diagonal", Align = "up", Font = "Comic<script>", Size = 900, BackgroundOpacity = -4, Radius = 99, Text = "#abc", Win = "green", Background = "12ab9F" };
        style.Normalize();
        Assert.That((style.Preset, style.Layout, style.Align, style.Font, style.Size, style.BackgroundOpacity, style.Radius), Is.EqualTo(("card", "horizontal", "left", "Comicscript", 300, 0, 40)));
        Assert.That((style.Text, style.Win, style.Background), Is.EqualTo(("#AABBCC", "#4ADE80", "#12AB9F")));
        Assert.That(style.Champion, Is.EqualTo(OverlayChampionModes.Off), "your champion: off until chosen");
        style.Champion = "hologram";
        style.Normalize();
        Assert.That(style.Champion, Is.EqualTo(OverlayChampionModes.Off));
        style.Champion = OverlayChampionModes.Splash;
        style.Normalize();
        Assert.That(style.Champion, Is.EqualTo("splash"));

        // When it's on screen: times in range, unknown transitions dropped, and a fade when none is left.
        var timing = new OverlayTiming { Periodic = true, ShowSeconds = 1, EveryMinutes = 999, TransitionMs = 10, Transitions = ["wipe", "explode", "wipe", "pop"] };
        timing.Normalize();
        Assert.That((timing.ShowSeconds, timing.EveryMinutes, timing.TransitionMs), Is.EqualTo((3, 120, 200)));
        Assert.That(timing.Transitions, Is.EqualTo(new[] { "wipe", "pop" }));
        timing.Transitions = ["explode"];
        timing.Normalize();
        Assert.That(timing.Transitions, Is.EqualTo(new[] { "fade" }));
        Assert.That(timing.Mode, Is.EqualTo(OverlayTimingModes.Periodic), "the old Periodic switch becomes the mode");
        Assert.That(new OverlayTiming { Mode = "sometimes" }.Also(t => t.Normalize()).Mode, Is.EqualTo(OverlayTimingModes.Always));
    }

    [Test]
    public void The_two_overlays_of_before_become_list_items_keeping_their_links()
    {
        // Saved by 1.17's first overlays: one counter, one badge, each with its look and timing.
        const string saved = """
            {"Enabled":true,"Port":47300,"Key":"0123456789abcdef01234567",
             "Record":{"Label":"Today","Queues":[420,440],"ShowWinRate":true,"Style":{"Preset":"bar","Accent":"#112233"},"Timing":{"Periodic":true,"EveryMinutes":7}},
             "Badge":{"NameOverride":"tbiggs_live","Style":{"Champion":"icon"}}}
            """;
        var settings = System.Text.Json.JsonSerializer.Deserialize<OverlaySettings>(saved)!;
        settings.Migrate(type => "Name of " + type);
        Assert.That(settings.Items!.Select(i => (i.Id, i.Type, i.Name)), Is.EqualTo(new[]
            { ("record", "record", "Name of record"), ("badge", "badge", "Name of badge") }), "the old links (…/record, …/badge) keep working");
        var record = settings.Items[0];
        Assert.That((record.Record!.Label, record.Record.ShowWinRate, record.Record.Queues), Is.EqualTo(("Today", true, new List<int> { 420, 440 })));
        Assert.That((record.Style.Preset, record.Style.Accent, record.Timing.Mode, record.Timing.EveryMinutes), Is.EqualTo(("bar", "#112233", "periodic", 7)));
        Assert.That((record.Record.Style, record.Record.Timing, record.Badge), Is.EqualTo(((OverlayStyle?)null, (OverlayTiming?)null, (BadgeOverlay?)null)),
            "moved to the item, not kept twice");
        Assert.That((settings.Items[1].Badge!.NameOverride, settings.Items[1].Style.Champion), Is.EqualTo(("tbiggs_live", "icon")));
        Assert.That((settings.Record, settings.Badge), Is.EqualTo(((RecordOverlay?)null, (BadgeOverlay?)null)));

        // Saved again and read back: the same list, nothing of the old shape.
        var again = System.Text.Json.JsonSerializer.Serialize(settings);
        Assert.That(again, Does.Not.Contain("\"Periodic\""));
        var reread = System.Text.Json.JsonSerializer.Deserialize<OverlaySettings>(again)!;
        reread.Migrate(type => "x");
        Assert.That(reread.Items!.Select(i => (i.Id, i.Name, i.Timing.Mode)), Is.EqualTo(new[] { ("record", "Name of record", "periodic"), ("badge", "Name of badge", "always") }));

        // A new install starts with none; removing them all keeps none.
        var fresh = new OverlaySettings();
        fresh.Migrate(type => type);
        Assert.That(fresh.Items, Is.Empty);
    }

    [Test]
    public void Overlay_items_keep_their_own_settings_and_valid_ids()
    {
        var goal = OverlayItem.Create(OverlayTypes.Goal, "My goal");
        Assert.That(OverlayIds.IsValid(goal.Id), Is.True);
        Assert.That((goal.Goal, goal.Record, goal.Slides), Is.EqualTo((goal.Goal, (RecordOverlay?)null, (List<OverlaySlide>?)null)));
        Assert.That(goal.Goal, Is.Not.Null);
        Assert.That(goal.Timing.Mode, Is.EqualTo(OverlayTimingModes.Always));
        Assert.That(OverlayItem.Create(OverlayTypes.LastGame, "x").Timing.Mode, Is.EqualTo(OverlayTimingModes.Change), "the last game pops up after each game");
        var roll = OverlayItem.Create(OverlayTypes.Randomizer, "x");
        Assert.That((roll.Timing.Mode, roll.Style.Preset), Is.EqualTo((OverlayTimingModes.Change, OverlayPresets.Large)));

        // A carousel: record and badge to start, its own slide time; only the types a slide can be.
        var carousel = OverlayItem.Create(OverlayTypes.Carousel, "Rotation");
        Assert.That(carousel.Slides!.Select(s => s.Type), Is.EqualTo(new[] { "record", "badge" }));
        carousel.Slides.Add(new OverlaySlide { Type = OverlayTypes.Randomizer });
        carousel.Slides.Add(new OverlaySlide { Type = OverlayTypes.Streak, Record = new RecordOverlay(), Style = new OverlayStyle { Champion = "splash" } });
        carousel.SlideSeconds = 1;
        carousel.Normalize();
        Assert.That(carousel.Slides.Select(s => s.Type), Is.EqualTo(new[] { "record", "badge", "streak" }), "no randomizer in a carousel");
        Assert.That((carousel.Slides[2].Record, carousel.Slides[2].Streak is not null, carousel.Slides[2].Style.Champion), Is.EqualTo(((RecordOverlay?)null, true, "splash")));
        Assert.That(carousel.SlideSeconds, Is.EqualTo(OverlayItem.MinSlideSeconds));
        var lastGame = new OverlaySlide { Type = OverlayTypes.LastGame, Style = new OverlayStyle { Champion = "icon" } };
        lastGame.Normalize();
        Assert.That(lastGame.Style.Champion, Is.EqualTo(OverlayChampionModes.Off), "the last game shows its own champion, not the one you're playing");

        // A copy is its own: a new id, the same settings, nothing shared.
        var copy = carousel.Duplicate("Rotation 2");
        Assert.That((copy.Id == carousel.Id, copy.Name, copy.Slides!.Count), Is.EqualTo((false, "Rotation 2", 3)));
        copy.Slides[0].Record!.Label = "changed";
        Assert.That(carousel.Slides[0].Record!.Label, Is.Empty);

        // Ids: kept when valid and unique; else new. Names: never blank, never too long.
        var settings = new OverlaySettings
        {
            Items = [new OverlayItem { Id = "badge", Type = "badge" }, new OverlayItem { Id = "badge", Type = "badge" }, new OverlayItem { Id = "emblem", Type = "badge" },
                new OverlayItem { Id = "Bad Id!", Type = "hologram", Name = new string('n', 60) }],
        };
        settings.Migrate(type => "The " + type);
        Assert.That(settings.Items!.Select(i => i.Id).Distinct().Count(), Is.EqualTo(4));
        Assert.That(settings.Items.All(i => OverlayIds.IsValid(i.Id)), Is.True);
        Assert.That(settings.Items[0].Id, Is.EqualTo("badge"));
        Assert.That((settings.Items[0].Name, settings.Items[3].Type, settings.Items[3].Name.Length), Is.EqualTo(("The badge", "record", OverlayItem.MaxNameLength)));
    }

    [Test]
    public void Dashboard_pages_each_keep_their_own_settings_and_older_dashboards_carry_over()
    {
        // A new dashboard: one page of each kind, Rank on Solo/Duo, each with its own id and its kind's games setting.
        var fresh = OverlayItem.Create(OverlayTypes.Dashboard, "Dashboard").Dashboard!;
        Assert.That(fresh.Items!.Select(p => p.Kind), Is.EqualTo(DashboardPages.All));
        Assert.That(fresh.Items.Select(p => p.Id).Distinct().Count(), Is.EqualTo(6));
        Assert.That(fresh.Items.Single(p => p.Kind == "rank").Queue, Is.EqualTo("solo"));
        Assert.That(fresh.Items.Select(p => p.Games), Is.EqualTo(new[] { 10, 20, 0, 40, 0, 0 }));

        // Saved before pages had their own settings (December 2026 test builds): the kinds ticked, one queue and period.
        const string old = """{"Type":"dashboard","Dashboard":{"Pages":["form","rank","goals","hologram"],"PageSeconds":30,"Queue":"flex","Period":"30d"}}""";
        var item = JsonSerializer.Deserialize<OverlayItem>(old)!;
        item.Normalize();
        var dash = item.Dashboard!;
        Assert.That(dash.Items!.Select(p => (p.Kind, p.Queue, p.Period)),
            Is.EqualTo(new[] { ("form", "flex", "30d"), ("rank", "flex", "30d"), ("goals", "flex", "30d") }));
        Assert.That((dash.PageSeconds, dash.AllowChanges, dash.Pages, dash.Queue, dash.Period), Is.EqualTo((30, false, (List<string>?)null, (string?)null, (string?)null)));
        var reread = JsonSerializer.Deserialize<OverlayItem>(JsonSerializer.Serialize(item))!;
        reread.Normalize();
        Assert.That(reread.Dashboard!.Items!.Select(p => p.Id), Is.EqualTo(dash.Items.Select(p => p.Id)), "kept once carried over");

        // Out of range or copied: put right. A copy's id is its own; an empty list stays empty (every page removed).
        var page = new DashboardPage { Id = dash.Items[0].Id, Kind = "rank", Queue = "aram", Period = "1y", Seconds = 900, Games = 3, Champions = 99, Role = "carry",
            Title = new string('t', 60), Goals = ["a", "a", ""] };
        dash.Items.Add(page);
        dash.Normalized();
        Assert.That((page.Queue, page.Period, page.Seconds, page.Games, page.Champions, page.Role, page.Title.Length, page.Goals.Count),
            Is.EqualTo(("solo", "7d", (int?)DashboardOverlay.MaxPageSeconds, 0, DashboardPage.MaxChampions, "", DashboardPage.MaxTitleLength, 1)));
        Assert.That(page.Id, Is.Not.EqualTo(dash.Items[0].Id));
        var form = DashboardPage.Create("form");
        form.Games = 2;
        form.Normalize();
        Assert.That(form.Games, Is.EqualTo(5));
        var copy = form.Copy();
        Assert.That((copy.Id == form.Id, copy.Kind, copy.Games), Is.EqualTo((false, "form", 5)));
        var none = new DashboardOverlay { Items = [] }.Normalized();
        Assert.That(none.Items, Is.Empty);
    }

    [Test]
    public void Streaks_and_the_last_game_come_from_riots_games_and_the_clients_newest()
    {
        // Games 1-6 an hour apart: W, L, W (Flex), W, W, then an ARAM loss.
        var history = History(Game(1, 420, 103, 238, true), Game(2, 420, 103, 238, false), Game(3, 440, 103, 238, true),
            Game(4, 420, 103, 238, true), Game(5, 420, 103, 238, true), Game(6, 450, 103, 238, false), Game(7, 420, 103, 238, false, remake: true));
        int[] solo = [RiotQueues.RankedSolo], ranked = [RiotQueues.RankedSolo, RiotQueues.RankedFlex];
        Assert.That(OverlayStreaks.Current(history, Me, solo, []), Is.EqualTo((2, true)), "games 5 and 4; the remake and ARAM don't count or break it");
        Assert.That(OverlayStreaks.Current(history, Me, ranked, []), Is.EqualTo((3, true)), "Flex game 3 too");
        Assert.That(OverlayStreaks.Current(history, Me, [RiotQueues.Aram], []), Is.EqualTo((1, false)));
        Assert.That(OverlayStreaks.Current(History(), Me, solo, []), Is.EqualTo((0, false)));

        // The client's newest game, before Riot has it: a loss ends the streak.
        var after = DateTimeOffset.FromUnixTimeMilliseconds(1_796_000_000_000 + 9 * 3_600_000);
        ClientGameResult[] lost = [new(99, 420, false, false, after, 103, 2, 7, 4, 140, 1500)];
        Assert.That(OverlayStreaks.Current(history, Me, solo, lost), Is.EqualTo((1, false)));

        var last = OverlayGames.Last(history, Me, solo, lost)!;
        Assert.That((last.GameId, last.Win, last.Match, last.Client!.Kills), Is.EqualTo(((long?)99, false, (RiotMatch?)null, (int?)2)));
        var riots = OverlayGames.Last(history, Me, solo, [])!;
        Assert.That((riots.GameId, riots.Win, riots.Me is not null), Is.EqualTo(((long?)5, true, true)), "Riot's newest in the queue, not the remake");
        Assert.That(OverlayGames.Last(history, Me, [1700], []), Is.Null);
        // Riot's copy replaces the client's report: once, not twice.
        Assert.That(OverlayGames.Recent(history, Me, [new ClientGameResult(5, 420, true, false, after)]).Count(g => g.GameId == 5), Is.EqualTo(1));
    }
}

internal static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}

