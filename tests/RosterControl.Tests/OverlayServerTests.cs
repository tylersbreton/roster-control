using System.Net;
using System.Net.Sockets;
using RosterControl.Integrations;
using RosterControl.LeagueClient;

namespace RosterControl.Tests;

public class OverlayServerTests
{
    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    [Test]
    public async Task It_serves_the_overlays_only_with_the_key_and_streams_their_data()
    {
        using var server = new OverlayServer();
        var port = FreePort();
        server.Start(port, allowNetwork: false, key: "abc123def456");
        server.Publish("record", """{"kind":"record","record":{"wins":2,"losses":1}}""");
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(10) };

        var page = await http.GetAsync("k/abc123def456/record");
        Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(page.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
        Assert.That(await page.Content.ReadAsStringAsync(), Does.Contain("EventSource"));
        Assert.That((await http.GetAsync("k/wrong-key-000/record")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await http.GetAsync("k/abc123def456/settings")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await http.PostAsync("k/abc123def456/record", new StringContent("x"))).StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));

        var emblem = await http.GetAsync("k/abc123def456/emblem/gold.png");
        Assert.That((emblem.StatusCode, emblem.Content.Headers.ContentType?.MediaType), Is.EqualTo((HttpStatusCode.OK, "image/png")));
        Assert.That((await http.GetAsync("k/abc123def456/emblem/..%2Fsecret.png")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // Events: the latest state at once, then each change.
        using var events = await http.GetStreamAsync("k/abc123def456/record/events");
        using var reader = new StreamReader(events);
        async Task<string> NextData()
        {
            while (await reader.ReadLineAsync() is { } line)
                if (line.StartsWith("data: ", StringComparison.Ordinal)) return line[6..];
            return "";
        }
        Assert.That(await NextData(), Does.Contain("\"wins\":2"));
        for (var i = 0; i < 50 && server.Connected == 0; i++) await Task.Delay(20);
        Assert.That(server.Connected, Is.EqualTo(1));
        server.Publish("badge", """{"kind":"badge"}""");
        server.Publish("record", """{"kind":"record","record":{"wins":3,"losses":1}}""");
        Assert.That(await NextData(), Does.Contain("\"wins\":3"), "only its own overlay's changes");

        // Removed in the app: its open page is told, and its link stops working; the others keep theirs.
        server.Publish("a1b2c3d4", """{"kind":"goal"}""");
        Assert.That((await http.GetAsync("k/abc123def456/a1b2c3d4")).StatusCode, Is.EqualTo(HttpStatusCode.OK), "any overlay's id");
        server.Retain(["a1b2c3d4", "badge"]);
        Assert.That(await NextData(), Is.EqualTo("""{"removed":true}"""));
        Assert.That((await http.GetAsync("k/abc123def456/record")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await http.GetAsync("k/abc123def456/a1b2c3d4")).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        server.Stop();
        Assert.That(server.IsRunning, Is.False);
    }

    [Test]
    public void Routes_need_the_key_and_a_published_overlay()
    {
        static bool Known(string id) => id is "record" or "a1b2c3d4";
        Assert.That(OverlayServer.Route("/k/key1/a1b2c3d4", "key1", Known), Is.EqualTo(new OverlayServer.RouteMatch(OverlayServer.RouteKind.Page, "a1b2c3d4")));
        Assert.That(OverlayServer.Route("/k/key1/record/events", "key1", Known), Is.EqualTo(new OverlayServer.RouteMatch(OverlayServer.RouteKind.Events, "record")));
        Assert.That(OverlayServer.Route("/k/key1/ffff0000", "key1", Known).Kind, Is.EqualTo(OverlayServer.RouteKind.None), "not published");
        Assert.That(OverlayServer.Route("/k/key2/record", "key1", Known).Kind, Is.EqualTo(OverlayServer.RouteKind.None));
        Assert.That(OverlayServer.Route("/k/key1/emblem/gold.png", "key1", Known).Kind, Is.EqualTo(OverlayServer.RouteKind.Emblem));
    }

    [Test]
    public void Only_this_pc_unless_the_network_is_allowed()
    {
        using var server = new OverlayServer();
        var port = FreePort();
        server.Start(port, allowNetwork: false, key: "k");
        Assert.That(server.AllowsNetwork, Is.False);
        // The port is in use now: a second server can't take it.
        using var other = new OverlayServer();
        Assert.Throws<SocketException>(() => other.Start(port, false, "k"));
    }

    [Test]
    public void The_end_of_game_screen_gives_the_result()
    {
        var now = DateTimeOffset.UtcNow;
        var session = """{"phase":"EndOfGame","gameData":{"gameId":5683061920,"queue":{"id":420,"type":"RANKED_SOLO_5x5"}}}""";
        var won = """{"gameId":5683061920,"gameEndedInEarlySurrender":false,"teams":[{"isPlayerTeam":false,"isWinningTeam":false},{"isPlayerTeam":true,"isWinningTeam":true}]}""";
        Assert.That(LeagueClientWatcher.ParseEndOfGame(won, session, now), Is.EqualTo(new Core.Rules.ClientGameResult(5683061920, 420, true, false, now)));
        var lostByStats = """{"gameId":77,"localPlayer":{"stats":{"LOSE":1}}}""";
        Assert.That(LeagueClientWatcher.ParseEndOfGame(lostByStats, null, now), Is.EqualTo(new Core.Rules.ClientGameResult(77, 0, false, false, now)));
        var remake = """{"gameId":78,"gameEndedInEarlySurrender":true,"teams":[{"isPlayerTeam":true,"isWinningTeam":false}]}""";
        Assert.That(LeagueClientWatcher.ParseEndOfGame(remake, null, now)!.Remake, Is.True);
        Assert.That(LeagueClientWatcher.ParseEndOfGame("""{"gameId":79}""", null, now), Is.Null, "no result: wait for Riot");
        Assert.That(LeagueClientWatcher.ParseEndOfGame("not json", session, now), Is.Null);

        // For the last game overlay: the champion, K/D/A, CS (lane + jungle) and length, when the client gives them.
        var full = """
            {"gameId":80,"gameLength":1721,"localPlayer":{"championId":103,"stats":{"WIN":1,"CHAMPIONS_KILLED":9,"NUM_DEATHS":2,"ASSISTS":11,
             "MINIONS_KILLED":190,"NEUTRAL_MINIONS_KILLED":22}}}
            """;
        Assert.That(LeagueClientWatcher.ParseEndOfGame(full, session, now),
            Is.EqualTo(new Core.Rules.ClientGameResult(80, 420, true, false, now, 103, 9, 2, 11, 212, 1721)));
    }
}
