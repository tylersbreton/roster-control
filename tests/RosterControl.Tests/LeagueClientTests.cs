using System.Net;
using System.Text.Json.Nodes;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.LeagueClient;

namespace RosterControl.Tests;

/// <summary>Reading champ select from the League client (Windows, read only): the session JSON, the lockfile, new sessions.</summary>
public class LeagueClientTests
{
    // Champion keys (Data Dragon "key"): Annie 1, Ahri 103, Jinx 222, Lee Sin 64, Thresh 412, Zed 238, Yasuo 157, Katarina 55, Garen 86.
    private const int Annie = 1, Ahri = 103, Jinx = 222, LeeSin = 64, Thresh = 412, Zed = 238, Yasuo = 157, Katarina = 55, Garen = 86;

    private static JsonObject Member(int cell, int team, string position = "", int champion = 0, int intent = 0) => new()
    {
        ["cellId"] = cell, ["team"] = team, ["assignedPosition"] = position, ["championId"] = champion, ["championPickIntent"] = intent,
        ["summonerId"] = 1000 + cell, ["puuid"] = "p" + cell,
    };

    private static JsonObject Act(int id, int cell, string type, int champion = 0, bool completed = false, bool inProgress = false) => new()
    {
        ["id"] = id, ["actorCellId"] = cell, ["type"] = type, ["championId"] = champion, ["completed"] = completed, ["isInProgress"] = inProgress,
    };

    /// <summary>
    /// Ranked, you on blue in cell 3 (B4, Middle). Bans are done (red's revealed); B1 Jinx and R1 Katarina are locked; R2 is
    /// picking; Lee Sin (B2) is hovered.
    /// </summary>
    private static JsonObject Session(string phase = "BAN_PICK")
    {
        var blue = new JsonArray(Member(0, 1, "bottom", Jinx), Member(1, 1, "jungle", 0, LeeSin), Member(2, 1, "top"), Member(3, 1, "middle"), Member(4, 1, "utility"));
        var red = new JsonArray(Member(5, 2, champion: Katarina), Member(6, 2), Member(7, 2), Member(8, 2), Member(9, 2));
        var bans = new JsonArray();
        for (var i = 0; i < 10; i++) bans.Add(Act(i, i, "ban", i == 0 ? Zed : i == 5 ? Yasuo : 0, completed: true));
        // Picks in draft order: B1, R1, R2 R3, B2 B3, R4 R5, B4 B5 (pairs pick together).
        var picks = new JsonArray(
            new JsonArray(Act(10, 0, "pick", Jinx, completed: true)),
            new JsonArray(Act(11, 5, "pick", Katarina, completed: true)),
            new JsonArray(Act(12, 6, "pick", inProgress: true), Act(13, 7, "pick", inProgress: true)),
            new JsonArray(Act(14, 1, "pick", LeeSin), Act(15, 2, "pick")),
            new JsonArray(Act(16, 8, "pick"), Act(17, 9, "pick")),
            new JsonArray(Act(18, 3, "pick"), Act(19, 4, "pick")));
        var actions = new JsonArray(bans, new JsonArray(Act(99, -1, "ten_bans_reveal", completed: true)));
        foreach (var p in picks.ToList()) { picks.Remove(p); actions.Add(p); }
        return new JsonObject
        {
            ["actions"] = actions, ["myTeam"] = blue, ["theirTeam"] = red, ["localPlayerCellId"] = 3,
            ["benchEnabled"] = false, ["hasSimultaneousPicks"] = false, ["isSpectating"] = false,
            ["timer"] = new JsonObject { ["phase"] = phase },
            ["bans"] = new JsonObject { ["myTeamBans"] = new JsonArray(), ["theirTeamBans"] = new JsonArray(), ["numBans"] = 10 },
        };
    }

    [Test]
    public void A_ranked_draft_is_read_from_your_seat()
    {
        var s = ChampSelectParser.Parse(Session().ToJsonString())!;
        Assert.That(s.Side, Is.EqualTo(DraftSide.Blue));
        Assert.That(s.You!.Slot, Is.EqualTo(3));
        Assert.That(s.You.Role, Is.EqualTo(Position.Middle));
        Assert.That(s.Allies.Select(a => a.Role), Is.EqualTo(new Position?[] { Position.Bottom, Position.Jungle, Position.Top, Position.Middle, Position.Support }));
        Assert.That(s.Allies[0].ChampionKey, Is.EqualTo(Jinx));
        Assert.That(s.Allies[1].ChampionKey, Is.Zero, "Lee Sin is only hovered");
        Assert.That(s.Allies[1].HoverKey, Is.EqualTo(LeeSin));
        Assert.That(s.EnemyPicks, Is.EqualTo(new[] { Katarina, 0, 0, 0, 0 }));
        Assert.That(s.AllyBans, Is.EqualTo(new[] { Zed, 0, 0, 0, 0 }));
        Assert.That(s.EnemyBans, Is.EqualTo(new[] { Yasuo, 0, 0, 0, 0 }));
        Assert.That(s.Turn, Is.EqualTo(new ChampSelectTurn(ChampSelectTurnKind.Pick, DraftSide.Red, 1)), "R2 is picking");
        Assert.That(s.Finalizing, Is.False);
    }

    [Test]
    public void Your_hover_during_your_turn_and_your_ban_turn()
    {
        var session = Session();
        // Your turn, hovering Ahri (the client puts it on your pick action and championId).
        var actions = session["actions"]!.AsArray();
        foreach (var group in actions) foreach (var a in group!.AsArray()) if ((int)a!["actorCellId"]! is 6 or 7) { a["completed"] = true; a["isInProgress"] = false; }
        var mine = actions.SelectMany(g => g!.AsArray()).First(a => (int)a!["actorCellId"]! == 3 && (string)a["type"]! == "pick")!;
        mine["isInProgress"] = true;
        mine["championId"] = Ahri;
        session["myTeam"]![3]!["championId"] = Ahri;
        var s = ChampSelectParser.Parse(session.ToJsonString())!;
        Assert.That(s.You!.ChampionKey, Is.Zero);
        Assert.That(s.You.HoverKey, Is.EqualTo(Ahri));
        Assert.That(s.Turn, Is.EqualTo(new ChampSelectTurn(ChampSelectTurnKind.Pick, DraftSide.Blue, 3)));

        // During bans (all at once), the turn is your own ban; hidden enemy bans read as none.
        var bans = Session();
        foreach (var b in bans["actions"]![0]!.AsArray()) { b!["completed"] = false; b["isInProgress"] = true; b["championId"] = 0; }
        s = ChampSelectParser.Parse(bans.ToJsonString())!;
        Assert.That(s.Turn, Is.EqualTo(new ChampSelectTurn(ChampSelectTurnKind.Ban, DraftSide.Blue, 3)));
        Assert.That(s.EnemyBans, Is.All.Zero);
    }

    [Test]
    public void Swaps_and_trades_follow_the_client()
    {
        // Pick order swap: you (cell 3) and cell 1 swap turns, so you become B2.
        var session = Session();
        var acts = session["actions"]!.AsArray().SelectMany(g => g!.AsArray()).Where(a => (string)a!["type"]! == "pick").ToList();
        acts.First(a => (int)a!["actorCellId"]! == 1)!["actorCellId"] = 99;
        acts.First(a => (int)a!["actorCellId"]! == 3)!["actorCellId"] = 1;
        acts.First(a => (int)a!["actorCellId"]! == 99)!["actorCellId"] = 3;
        var s = ChampSelectParser.Parse(session.ToJsonString())!;
        Assert.That(s.You!.Slot, Is.EqualTo(1));
        Assert.That(s.Allies.Single(a => a.Slot == 3).HoverKey, Is.EqualTo(LeeSin), "Lee Sin's player now picks fourth");

        // Role swap: the client changes assignedPosition.
        session = Session();
        session["myTeam"]![2]!["assignedPosition"] = "middle";
        session["myTeam"]![3]!["assignedPosition"] = "top";
        Assert.That(ChampSelectParser.Parse(session.ToJsonString())!.You!.Role, Is.EqualTo(Position.Top));

        // Finalization: everyone is locked in, and a champion trade shows in myTeam.
        session = Session("FINALIZATION");
        var team = session["myTeam"]!.AsArray();
        team[0]!["championId"] = Ahri;
        team[3]!["championId"] = Jinx;
        team[1]!["championId"] = LeeSin;
        team[2]!["championId"] = Garen;
        team[4]!["championId"] = Thresh;
        s = ChampSelectParser.Parse(session.ToJsonString())!;
        Assert.That(s.Finalizing, Is.True);
        Assert.That(s.Turn, Is.Null);
        Assert.That(s.Allies.Select(a => a.ChampionKey), Is.EqualTo(new[] { Ahri, LeeSin, Garen, Jinx, Thresh }));
        Assert.That(s.Allies.All(a => a.HoverKey == 0), Is.True);
    }

    [Test]
    public void Red_side_is_read_from_the_team()
    {
        var session = Session();
        // The same draft seen from red: your team is "myTeam" in cells 5–9.
        var blue = session["myTeam"]!.AsArray();
        var red = session["theirTeam"]!.AsArray();
        session["myTeam"] = new JsonArray(red.Select((m, i) => (JsonNode)Member(5 + i, 2, new[] { "top", "jungle", "middle", "bottom", "utility" }[i], i == 0 ? Katarina : 0)).ToArray());
        session["theirTeam"] = new JsonArray(blue.Select((m, i) => (JsonNode)Member(i, 1, champion: i == 0 ? Jinx : 0)).ToArray());
        session["localPlayerCellId"] = 7;
        var s = ChampSelectParser.Parse(session.ToJsonString())!;
        Assert.That(s.Side, Is.EqualTo(DraftSide.Red));
        Assert.That(s.You!.Slot, Is.EqualTo(2), "cell 7 picks third for red");
        Assert.That(s.Allies[0].ChampionKey, Is.EqualTo(Katarina));
        Assert.That(s.EnemyPicks[0], Is.EqualTo(Jinx));
        Assert.That(s.AllyBans[0], Is.EqualTo(Yasuo));
        Assert.That(s.EnemyBans[0], Is.EqualTo(Zed));
        Assert.That(s.Turn, Is.EqualTo(new ChampSelectTurn(ChampSelectTurnKind.Pick, DraftSide.Red, 2)), "R2 and R3 pick together, and R3 is you: your turn");
    }

    [Test]
    public void Modes_that_arent_drafts_are_ignored()
    {
        var aram = Session();
        aram["benchEnabled"] = true;
        Assert.That(ChampSelectParser.Parse(aram.ToJsonString()), Is.Null, "ARAM");
        var blind = Session();
        blind["hasSimultaneousPicks"] = true;
        Assert.That(ChampSelectParser.Parse(blind.ToJsonString()), Is.Null, "blind pick");
        var arena = Session();
        arena["myTeam"] = new JsonArray(Member(0, 1), Member(1, 1));
        Assert.That(ChampSelectParser.Parse(arena.ToJsonString()), Is.Null, "two to a team");
        Assert.That(ChampSelectParser.Parse("not json"), Is.Null);
        Assert.That(ChampSelectParser.Parse("{}"), Is.Null);
        var custom = Session();
        foreach (var m in custom["myTeam"]!.AsArray()) m!["assignedPosition"] = "";
        Assert.That(ChampSelectParser.Parse(custom.ToJsonString())!.You!.Role, Is.Null, "a tournament draft without roles is still a draft");
    }

    private static string Gameflow(int mapId, string mode, int queue) =>
        new JsonObject
        {
            ["phase"] = "ChampSelect",
            ["map"] = new JsonObject { ["id"] = mapId, ["gameMode"] = mode },
            ["gameData"] = new JsonObject { ["queue"] = new JsonObject { ["id"] = queue, ["mapId"] = mapId, ["gameMode"] = mode } },
        }.ToJsonString();

    [Test]
    public void A_game_ends_once_when_the_game_flow_reaches_the_end_screen()
    {
        Assert.That(LeagueClientWatcher.IsGameEnd("InProgress", "EndOfGame"), Is.True);
        Assert.That(LeagueClientWatcher.IsGameEnd("PreEndOfGame", "EndOfGame"), Is.True);
        Assert.That(LeagueClientWatcher.IsGameEnd(null, "EndOfGame"), Is.True, "the app started on the end screen");
        Assert.That(LeagueClientWatcher.IsGameEnd("EndOfGame", "EndOfGame"), Is.False, "not again on every poll");
        Assert.That(LeagueClientWatcher.IsGameEnd("EndOfGame", "Lobby"), Is.False);
        Assert.That(LeagueClientWatcher.IsGameEnd("Lobby", null), Is.False);
    }

    [Test]
    public void The_champion_you_play_comes_from_the_game_and_your_pick()
    {
        Assert.That(LeagueClientWatcher.IsInGame("InProgress") && LeagueClientWatcher.IsInGame("GameStart") && LeagueClientWatcher.IsInGame("Reconnect"), Is.True);
        Assert.That(LeagueClientWatcher.IsInGame("ChampSelect") || LeagueClientWatcher.IsInGame("EndOfGame") || LeagueClientWatcher.IsInGame(null), Is.False);
        Assert.That(LeagueClientWatcher.ParsePuuid("""{"puuid":"me-123","gameName":"x"}"""), Is.EqualTo("me-123"));
        Assert.That(LeagueClientWatcher.ParsePuuid("not json"), Is.Null);

        // Yours by PUUID among every player's selection, with the skin.
        var session = """
            {"phase":"InProgress","gameData":{"gameId":1,"playerChampionSelections":[
              {"puuid":"someone","championId":103,"selectedSkinIndex":4},
              {"puuid":"me-123","championId":222,"selectedSkinIndex":1}],
              "teamOne":[{"puuid":"me-123","championId":222}],"teamTwo":[]}}
            """;
        Assert.That(LeagueClientWatcher.ParseInGame(session, "me-123", null), Is.EqualTo(new InGameChampion(222, 1)));
        // Only the team list says: the champion, and the skin from your pick when it's the same champion.
        var teams = """{"gameData":{"teamOne":[{"puuid":"me-123","championId":222}],"teamTwo":[]}}""";
        Assert.That(LeagueClientWatcher.ParseInGame(teams, "me-123", (222, 222007)), Is.EqualTo(new InGameChampion(222, 7)));
        Assert.That(LeagueClientWatcher.ParseInGame(teams, "me-123", (103, 103004)), Is.EqualTo(new InGameChampion(222, 0)), "traded away: the game's champion");
        // The session doesn't say (or no PUUID): your champ select pick.
        Assert.That(LeagueClientWatcher.ParseInGame("""{"gameData":{}}""", "me-123", (157, 157002)), Is.EqualTo(new InGameChampion(157, 2)));
        Assert.That(LeagueClientWatcher.ParseInGame(session, null, (157, 0)), Is.EqualTo(new InGameChampion(157, 0)));
        Assert.That(LeagueClientWatcher.ParseInGame(null, "me-123", null), Is.Null);
        Assert.That(LeagueClientWatcher.ParseInGame("{", "me-123", null), Is.Null);

        // Your pick in champ select: any map, the local player's cell.
        var select = """{"localPlayerCellId":2,"benchEnabled":true,"myTeam":[{"cellId":1,"championId":12,"selectedSkinId":12001},{"cellId":2,"championId":222,"selectedSkinId":222003}]}""";
        Assert.That(ChampSelectParser.LocalPick(select), Is.EqualTo(((int, int)?)(222, 222003)));
        Assert.That(ChampSelectParser.LocalPick("""{"localPlayerCellId":2,"myTeam":[{"cellId":2,"championId":0}]}"""), Is.Null, "not picked yet");
    }

    [Test]
    public void Only_Summoners_Rift_drafts_count()
    {
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(11, "CLASSIC", 420)), Is.True, "ranked solo/duo");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(11, "CLASSIC", 440)), Is.True, "ranked flex");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(11, "CLASSIC", 400)), Is.True, "normal draft");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(11, "CLASSIC", 700)), Is.True, "Clash");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(12, "ARAM", 450)), Is.False, "ARAM");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(11, "URF", 1900)), Is.False, "URF is on the Rift but isn't a draft");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(11, "ONEFORALL", 1020)), Is.False, "One for All");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(11, "SWIFTPLAY", 480)), Is.False, "Swiftplay");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(11, "PRACTICETOOL", 0)), Is.False, "Practice Tool");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(30, "CHERRY", 1700)), Is.False, "Arena");
        Assert.That(ChampSelectParser.IsSummonersRift(Gameflow(21, "NEXUSBLITZ", 1300)), Is.False, "Nexus Blitz");
        Assert.That(ChampSelectParser.IsSummonersRift("{}"), Is.Null, "the client didn't say: asked again");
        Assert.That(ChampSelectParser.IsSummonersRift("oops"), Is.Null);
    }

    // ── Item by item: each reads only its own part of the client ─────────────────────────────────────

    /// <summary>A League client on a fake connection: answers what it's set to answer and records every request.</summary>
    private sealed class FakeClient : HttpMessageHandler
    {
        private readonly object _gate = new();
        private readonly List<string> _requests = [];
        public volatile string Phase = "Lobby";
        public volatile bool InChampSelect;
        public int Finds;

        public string[] Requests
        {
            get
            {
                lock (_gate) return [.. _requests];
            }
        }

        public void Clear()
        {
            lock (_gate) _requests.Clear();
        }

        public ClientConnection? Find(CancellationToken ct)
        {
            Interlocked.Increment(ref Finds);
            return new ClientConnection(new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("https://127.0.0.1:1/") });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            lock (_gate) _requests.Add(path);
            string? body = path switch
            {
                "lol-champ-select/v1/session" => InChampSelect ? Session().ToJsonString() : null,
                "lol-gameflow/v1/gameflow-phase" => $"\"{Phase}\"",
                "lol-gameflow/v1/session" => """{"gameData":{"gameId":77,"queue":{"id":420,"mapId":11,"gameMode":"CLASSIC"},"playerChampionSelections":[{"puuid":"me","championId":103,"selectedSkinIndex":2}]},"map":{"id":11},"gameMode":"CLASSIC"}""",
                "lol-summoner/v1/current-summoner" => """{"puuid":"me"}""",
                "lol-end-of-game/v1/eog-stats-block" => """{"gameId":77,"teams":[{"isPlayerTeam":true,"isWinningTeam":true}]}""",
                _ => null,
            };
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private static void WaitFor(Func<bool> condition, string what)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until) Assert.Fail("Timed out waiting for " + what);
            Thread.Sleep(5);
        }
    }

    /// <summary>Lets the loop go round a good number of times.</summary>
    private static void Rounds(FakeClient client, int rounds = 30)
    {
        var start = client.Requests.Length;
        WaitFor(() => client.Requests.Length >= start + rounds, rounds + " requests");
    }

    private static LeagueClientWatcher Watcher(FakeClient client) => new(null, client.Find) { Pace = 0.002 };

    [Test]
    public void With_nothing_on_the_client_isnt_looked_for()
    {
        var client = new FakeClient();
        using var watcher = Watcher(client);
        watcher.SetFeatures(LeagueClientFeatures.None);
        Thread.Sleep(100);
        Assert.That(watcher.Loop, Is.Null);
        Assert.That(watcher.IsRunning, Is.False);
        Assert.That(client.Finds, Is.Zero, "no process, lockfile or port");
        Assert.That(client.Requests, Is.Empty);

        // On, then every item off: it stops, and nothing more is read.
        watcher.SetFeatures(LeagueClientFeatures.All);
        Rounds(client, 5);
        var loop = watcher.Loop!;
        watcher.SetFeatures(LeagueClientFeatures.None);
        Assert.That(watcher.IsRunning, Is.False);
        Assert.That(watcher.Features, Is.EqualTo(LeagueClientFeatures.None));
        Assert.That(loop.Wait(TimeSpan.FromSeconds(10)), Is.True);
        var finds = client.Finds;
        client.Clear();
        Thread.Sleep(100);
        Assert.That(client.Requests, Is.Empty);
        Assert.That(client.Finds, Is.EqualTo(finds));
    }

    [Test]
    public void Draft_sync_alone_reads_only_champ_select()
    {
        var client = new FakeClient { Phase = "InProgress", InChampSelect = true };
        using var watcher = Watcher(client);
        var ended = 0;
        watcher.GameEnded += () => Interlocked.Increment(ref ended);
        watcher.SetFeatures(LeagueClientFeatures.Draft);
        WaitFor(() => watcher.Current is not null, "the champ select");
        client.InChampSelect = false;
        client.Phase = "EndOfGame";
        Rounds(client);
        Assert.That(client.Requests.Distinct(), Is.EquivalentTo(new[] { "lol-champ-select/v1/session", "lol-gameflow/v1/session" }),
            "the session, and once per champ select its map and mode");
        Assert.That(watcher.Current, Is.Null);
        Assert.That(watcher.InGame, Is.Null);
        Assert.That(ended, Is.Zero);
    }

    [Test]
    public void After_a_game_alone_reads_the_game_flow_and_the_end_screen()
    {
        var client = new FakeClient { Phase = "InProgress", InChampSelect = true };
        using var watcher = Watcher(client);
        var results = new List<ClientGameResult>();
        watcher.GameFinished += r => { lock (results) results.Add(r); };
        watcher.SetFeatures(LeagueClientFeatures.AfterGame);
        Rounds(client);
        client.Phase = "EndOfGame";
        WaitFor(() => { lock (results) return results.Count == 1; }, "the game's result");
        Rounds(client);
        Assert.That(results[0].GameId, Is.EqualTo(77));
        Assert.That(results[0].Win, Is.True);
        Assert.That(client.Requests.Distinct(), Is.EquivalentTo(new[] { "lol-gameflow/v1/gameflow-phase", "lol-end-of-game/v1/eog-stats-block", "lol-gameflow/v1/session" }));
        Assert.That(client.Requests.Count(r => r == "lol-end-of-game/v1/eog-stats-block"), Is.EqualTo(1), "once per game");
        Assert.That(watcher.Current, Is.Null, "champ select isn't read");
        Assert.That(watcher.InGame, Is.Null, "nor the game under way");
    }

    [Test]
    public void Your_champion_alone_reads_the_game_under_way()
    {
        var client = new FakeClient { Phase = "InProgress", InChampSelect = true };
        using var watcher = Watcher(client);
        var ended = 0;
        watcher.GameEnded += () => Interlocked.Increment(ref ended);
        watcher.SetFeatures(LeagueClientFeatures.InGame);
        WaitFor(() => watcher.InGame is not null, "your champion");
        Assert.That(watcher.InGame, Is.EqualTo(new InGameChampion(103, 2)));
        client.Phase = "EndOfGame";
        WaitFor(() => watcher.InGame is null, "the game to end");
        Rounds(client);
        Assert.That(client.Requests.Distinct(), Is.EquivalentTo(new[] { "lol-gameflow/v1/gameflow-phase", "lol-summoner/v1/current-summoner", "lol-gameflow/v1/session" }));
        Assert.That(ended, Is.Zero, "the end screen isn't read");
        Assert.That(watcher.Current, Is.Null);
    }

    [Test]
    public void Turning_an_item_off_clears_what_it_showed_and_stops_its_reads()
    {
        var client = new FakeClient { Phase = "InProgress" };
        using var watcher = Watcher(client);
        watcher.SetFeatures(LeagueClientFeatures.All);
        WaitFor(() => watcher.InGame is not null, "your champion");
        watcher.SetFeatures(LeagueClientFeatures.Draft | LeagueClientFeatures.AfterGame);
        Assert.That(watcher.InGame, Is.Null, "cleared at once");
        Thread.Sleep(50);
        client.Clear();
        Rounds(client);
        Assert.That(client.Requests, Has.None.EqualTo("lol-summoner/v1/current-summoner"));
        Assert.That(watcher.InGame, Is.Null);
        Assert.That(watcher.IsRunning, Is.True);

        client.InChampSelect = true;
        WaitFor(() => watcher.Current is not null, "the champ select");
        watcher.SetFeatures(LeagueClientFeatures.AfterGame);
        Assert.That(watcher.Current, Is.Null, "Draft sync off: the Draft page stops following");
        Thread.Sleep(50);
        client.Clear();
        Rounds(client);
        Assert.That(client.Requests, Has.None.EqualTo("lol-champ-select/v1/session"));
    }

    [Test]
    public void Stopping_ends_the_loop_at_once()
    {
        using var watcher = new LeagueClientWatcher();
        Assert.That(watcher.Loop, Is.Null, "nothing runs until it's turned on");
        watcher.Start();
        Assert.That(watcher.IsRunning, Is.True);
        var loop = watcher.Loop!;
        watcher.Stop();
        Assert.That(watcher.IsRunning, Is.False);
        Assert.That(loop.Wait(TimeSpan.FromSeconds(10)), Is.True, "the loop ends (any wait or request is cancelled)");
        Assert.That(watcher.Current, Is.Null);
    }

    [Test]
    public void The_lockfile_gives_the_port_and_password()
    {
        Assert.That(Lockfile.Parse("LeagueClient:12345:54321:s3cr3t-Pa_ss:https"), Is.EqualTo(new LcuEndpoint(54321, "s3cr3t-Pa_ss")));
        Assert.That(Lockfile.Parse("LeagueClient:12345:notaport:x:https"), Is.Null);
        Assert.That(Lockfile.Parse(""), Is.Null);
        Assert.That(Lockfile.Parse(null), Is.Null);
        Assert.That(ChampSelectParser.PositionOf("utility"), Is.EqualTo(Position.Support));
        Assert.That(ChampSelectParser.PositionOf("bottom"), Is.EqualTo(Position.Bottom));
        Assert.That(ChampSelectParser.PositionOf("NONE"), Is.Null);
    }

    [Test]
    public void Each_champ_select_is_numbered_and_only_changes_are_raised()
    {
        // Draft sync on, with no client to find (the loop finds nothing, so it publishes only null).
        using var watcher = new LeagueClientWatcher(null, _ => null) { Pace = 100 };
        watcher.SetFeatures(LeagueClientFeatures.Draft);
        Thread.Sleep(50);
        var seen = new List<ChampSelectState?>();
        watcher.Changed += seen.Add;
        var first = ChampSelectParser.Parse(Session().ToJsonString())!;
        watcher.Publish(first);
        watcher.Publish(first);
        Assert.That(seen, Has.Count.EqualTo(1), "the same state isn't raised twice");
        Assert.That(seen[0]!.Session, Is.EqualTo(1));
        watcher.Publish(first with { EnemyPicks = [Katarina, Annie, 0, 0, 0] });
        Assert.That(seen[^1]!.Session, Is.EqualTo(1), "the same champ select");
        watcher.Publish(null);
        Assert.That(seen[^1], Is.Null);
        watcher.Publish(first);
        Assert.That(seen[^1]!.Session, Is.EqualTo(2), "a new champ select after the last one ended (a dodge, a new game)");
        watcher.Stop();
        Assert.That(seen[^1], Is.Null);
        watcher.Publish(first);
        Assert.That(seen[^1], Is.Null, "nothing after Stop");
    }
}
