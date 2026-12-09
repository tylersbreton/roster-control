using System.Text.Json;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.LeagueClient;

/// <summary>
/// Turns the client's champ select session (GET /lol-champ-select/v1/session) into what the Draft page shows. Only
/// drafts with picks in turn are kept: blind pick, ARAM (a bench) and modes without five players a side aren't drafts.
/// </summary>
/// <remarks>
/// The session lists "actions" (bans and picks, in the order they happen, each by a player's cell), "myTeam" (your
/// team: cell, locked champion, hovered champion "championPickIntent", "assignedPosition") and "theirTeam" (the enemy:
/// cell and locked champion only — the client doesn't show enemy hovers). A team's pick order is the order of its
/// players' pick actions, so pick order swaps move players to other slots; champion trades show in myTeam's
/// championId; role swaps in assignedPosition. Reading the whole session each time picks all of these up.
/// </remarks>
public static class ChampSelectParser
{
    private sealed record Action(int Order, int Cell, string Type, int Champion, bool Completed, bool InProgress);

    public static ChampSelectState? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Parse(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Your champion and skin in a champ select session (any map or mode: the stream overlays show it in the game that
    /// follows): "myTeam"'s entry for "localPlayerCellId", its "championId" and "selectedSkinId". Null when not picked yet.
    /// </summary>
    public static (int Champion, int SkinId)? LocalPick(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var s = doc.RootElement;
            if (s.ValueKind != JsonValueKind.Object) return null;
            var local = Int(s, "localPlayerCellId", -1);
            foreach (var p in Items(s, "myTeam"))
                if (Int(p, "cellId", -1) == local && Int(p, "championId") is var champion and > 0)
                    return (champion, Int(p, "selectedSkinId"));
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static ChampSelectState? Parse(JsonElement s)
    {
        if (s.ValueKind != JsonValueKind.Object) return null;
        if (Bool(s, "benchEnabled") || Bool(s, "isSpectating") || Bool(s, "hasSimultaneousPicks")) return null;
        var my = Items(s, "myTeam");
        var their = Items(s, "theirTeam");
        if (my.Count != 5) return null;

        var actions = new List<Action>();
        foreach (var group in Items(s, "actions"))
            if (group.ValueKind == JsonValueKind.Array)
                foreach (var a in group.EnumerateArray())
                    actions.Add(new Action(actions.Count, Int(a, "actorCellId", -1), Str(a, "type") ?? "", Int(a, "championId"),
                        Bool(a, "completed"), Bool(a, "isInProgress")));
        if (!actions.Any(a => a.Type == "pick")) return null;

        var myCells = my.Select(p => Int(p, "cellId", -1)).ToList();
        var enemyCells = their.Select(p => Int(p, "cellId", -1))
            .Concat(actions.Where(a => a.Type == "pick" && !myCells.Contains(a.Cell)).Select(a => a.Cell))
            .Where(c => c >= 0).Distinct().ToList();
        var localCell = Int(s, "localPlayerCellId", -1);
        var team = Int(my[0], "team");
        var side = team == 2 ? DraftSide.Red : team == 1 ? DraftSide.Blue : myCells.Min() >= 5 ? DraftSide.Red : DraftSide.Blue;
        var phase = Str(s.TryGetProperty("timer", out var timer) ? timer : default, "phase") ?? "";
        var finalizing = phase is "FINALIZATION" or "GAME_STARTING";

        Action? PickOf(int cell) => actions.FirstOrDefault(a => a.Type == "pick" && a.Cell == cell);
        // A team's pick order: by when each player picks (pick order swaps change that), else by cell.
        List<int> Order(IEnumerable<int> cells) => cells.OrderBy(c => PickOf(c)?.Order ?? int.MaxValue).ThenBy(c => c).Take(5).ToList();
        var allyOrder = Order(myCells);
        var enemyOrder = Order(enemyCells);

        var allies = new List<ChampSelectAlly>();
        foreach (var p in my)
        {
            var cell = Int(p, "cellId", -1);
            var pick = PickOf(cell);
            var champion = Int(p, "championId");
            var locked = finalizing || pick?.Completed == true;
            var lockedKey = locked ? (champion != 0 ? champion : pick?.Champion ?? 0) : 0;
            var intent = Int(p, "championPickIntent");
            var hover = locked ? 0 : intent != 0 ? intent : pick is { InProgress: true, Champion: > 0 } ? pick.Champion : champion;
            allies.Add(new ChampSelectAlly(allyOrder.IndexOf(cell), lockedKey, hover, PositionOf(Str(p, "assignedPosition")), cell == localCell));
        }

        var enemyPicks = new int[5];
        for (var i = 0; i < enemyOrder.Count; i++)
        {
            var cell = enemyOrder[i];
            var member = their.FirstOrDefault(p => Int(p, "cellId", -1) == cell);
            var pick = PickOf(cell);
            var champion = member.ValueKind == JsonValueKind.Object ? Int(member, "championId") : 0;
            var locked = finalizing || pick is null || pick.Completed;
            enemyPicks[i] = locked ? (champion != 0 ? champion : pick?.Completed == true ? pick.Champion : 0) : 0;
        }

        var bans = actions.Where(a => a.Type == "ban").ToList();
        int[] Bans(bool ally, string listName)
        {
            var result = new int[5];
            var mine = bans.Where(a => myCells.Contains(a.Cell) == ally).Take(5).ToList();
            if (mine.Count > 0)
            {
                for (var i = 0; i < mine.Count; i++) result[i] = mine[i].Completed ? mine[i].Champion : 0;
            }
            else if (s.TryGetProperty("bans", out var list) && list.TryGetProperty(listName, out var ids) && ids.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var id in ids.EnumerateArray().Take(5)) result[i++] = id.TryGetInt32(out var v) ? v : 0;
            }
            return result;
        }

        // Whose turn: yours when you're acting (bans are often all at once), else the first action under way.
        var current = actions.Where(a => a.InProgress && !a.Completed && a.Type is "ban" or "pick").ToList();
        var turnAction = current.FirstOrDefault(a => a.Cell == localCell) ?? current.FirstOrDefault();
        ChampSelectTurn? turn = null;
        if (turnAction is not null && !finalizing)
        {
            var ally = myCells.Contains(turnAction.Cell);
            var turnSide = ally ? side : side.Other();
            turn = turnAction.Type == "ban"
                ? new ChampSelectTurn(ChampSelectTurnKind.Ban, turnSide, Math.Min(4, bans.Where(a => myCells.Contains(a.Cell) == ally).ToList().IndexOf(turnAction)))
                : new ChampSelectTurn(ChampSelectTurnKind.Pick, turnSide, Math.Max(0, (ally ? allyOrder : enemyOrder).IndexOf(turnAction.Cell)));
        }

        return new ChampSelectState(0, side, allies.OrderBy(a => a.Slot).ToList(), enemyPicks, Bans(true, "myTeamBans"), Bans(false, "theirTeamBans"), turn, finalizing);
    }

    /// <summary>Summoner's Rift's map id in the client.</summary>
    public const int SummonersRift = 11;

    /// <summary>
    /// From the game flow session (GET /lol-gameflow/v1/session): true for Summoner's Rift in its classic mode (ranked,
    /// normal draft, Clash, custom tournament draft); false for every other map or mode (ARAM, URF, One for All, Arena,
    /// Nexus Blitz, Swiftplay, the Practice Tool…); null when the client doesn't say.
    /// </summary>
    public static bool? IsSummonersRift(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var map = root.TryGetProperty("map", out var m) ? m : default;
            var queue = root.TryGetProperty("gameData", out var g) && g.ValueKind == JsonValueKind.Object && g.TryGetProperty("queue", out var q) ? q : default;
            var mapId = Int(queue, "mapId", Int(map, "id", -1));
            if (mapId <= 0) mapId = Int(map, "id", -1);
            var mode = Str(queue, "gameMode") is { Length: > 0 } qm ? qm : Str(map, "gameMode");
            if (mapId <= 0 || string.IsNullOrEmpty(mode)) return null;
            return mapId == SummonersRift && mode == "CLASSIC";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The client's assignedPosition ("top", "jungle", "middle", "bottom", "utility").</summary>
    public static Position? PositionOf(string? value) => value?.ToLowerInvariant() switch
    {
        "top" => Position.Top,
        "jungle" => Position.Jungle,
        "middle" or "mid" => Position.Middle,
        "bottom" or "adc" => Position.Bottom,
        "utility" or "support" => Position.Support,
        _ => null,
    };

    private static List<JsonElement> Items(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : [];

    private static int Int(JsonElement e, string name, int fallback = 0) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : fallback;

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
