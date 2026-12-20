using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>What happened on a game's timeline row.</summary>
public enum GameEventKind
{
    /// <summary>You killed <see cref="GameEvent.Player"/>.</summary>
    Kill,
    /// <summary>You helped kill <see cref="GameEvent.Player"/>.</summary>
    Assist,
    /// <summary><see cref="GameEvent.Player"/> killed you (−1: a minion or tower).</summary>
    Death,
    /// <summary>An epic monster (<see cref="GameEvent.Monster"/>).</summary>
    Monster,
    Tower,
    Inhibitor,
    /// <summary>You finished a legendary item (<see cref="GameEvent.Item"/>).</summary>
    Item,
    /// <summary>You reached <see cref="GameEvent.Level"/> 6, 11 or 16 (an ultimate rank).</summary>
    Level,
}

/// <summary>One mark on a game's timeline; <see cref="Ours"/>: it went your team's way.</summary>
public sealed record GameEvent(int T, GameEventKind Kind, bool Ours, int Player = -1, int Item = 0, string? Monster = null, int Level = 0, bool You = false);

/// <summary>
/// A game on one time axis, for you: your kills, assists and deaths, the epic monsters and buildings either team took,
/// the legendary items you finished (an undo takes its buy back) and the levels your ultimate ranks up.
/// </summary>
public static class GameEvents
{
    private static readonly HashSet<string> Epic = ["DRAGON", "ELDER_DRAGON", "RIFTHERALD", "HORDE", "BARON_NASHOR", "ATAKHAN"];

    public static IReadOnlyList<GameEvent> For(RiotMatch match, RiotTimeline timeline, int me, Func<int, bool>? isLegendary)
    {
        var players = match.Players;
        bool Valid(int p) => p >= 0 && p < players.Count;
        if (!Valid(me)) return [];
        var myTeam = players[me].Team;
        var events = new List<GameEvent>();
        foreach (var e in timeline.Events)
        {
            switch (e.K)
            {
                case "kill" when Valid(e.Victim):
                    if (e.P == me) events.Add(new GameEvent(e.T, GameEventKind.Kill, true, e.Victim));
                    else if (e.Assists?.Contains(me) == true) events.Add(new GameEvent(e.T, GameEventKind.Assist, true, e.Victim));
                    if (e.Victim == me) events.Add(new GameEvent(e.T, GameEventKind.Death, false, Valid(e.P) ? e.P : -1));
                    break;
                case "monster" when e.Monster is { } m && Epic.Contains(m):
                    var monster = e.Sub == "ELDER_DRAGON" ? "ELDER_DRAGON" : m;
                    events.Add(new GameEvent(e.T, GameEventKind.Monster, e.Team == myTeam, e.P, Monster: monster,
                        You: e.P == me || e.Assists?.Contains(me) == true));
                    break;
                case "building" when e.Building is "TOWER_BUILDING" or "INHIBITOR_BUILDING":
                    // The building's team is the one that lost it.
                    events.Add(new GameEvent(e.T, e.Building == "TOWER_BUILDING" ? GameEventKind.Tower : GameEventKind.Inhibitor, e.Team != myTeam,
                        You: e.P == me || e.Assists?.Contains(me) == true));
                    break;
            }
        }
        if (isLegendary is not null)
            events.AddRange(AdcReport.Bought(timeline, me).Where(b => b.K == "buy" && isLegendary(b.Item))
                .Select(b => new GameEvent(b.T, GameEventKind.Item, true, Item: b.Item)));
        foreach (var level in new[] { 6, 11, 16 })
            if (LevelAt(timeline, me, level) is { } t) events.Add(new GameEvent(t, GameEventKind.Level, true, Level: level));
        return events.OrderBy(e => e.T).ToList();
    }

    /// <summary>When the player reached a level: the level-up event, else the frame (the minute) they got there in.</summary>
    internal static int? LevelAt(RiotTimeline timeline, int player, int level)
    {
        if (level == 6) return LaneReport.Level6(timeline, player);
        if (timeline.Events.Where(e => e.K == "level" && e.P == player && e.Level >= level).MinBy(e => e.T) is { } up) return up.T;
        return timeline.Frames.FirstOrDefault(f => f.Level(player) >= level)?.T;
    }
}
