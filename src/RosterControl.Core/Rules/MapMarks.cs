using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>When in a game: early, mid or late (<see cref="MapMarks.Phase"/>).</summary>
public enum GamePhase { Early, Mid, Late }

/// <summary>A place on the map something happened: when (seconds), where (Riot's map units), and the game.</summary>
public sealed record MapMark(string MatchId, int T, int X, int Y, GamePhase Phase);

/// <summary>
/// Where the player died, and where they got kills and assists, in one game: from the kills' places in the timeline
/// (version 3 on; an older one has none). <see cref="Map"/> is Riot's map id (11 Summoner's Rift, 12 Howling Abyss).
/// </summary>
public sealed class MapMarks
{
    public MapMarks(RiotMatch match, RiotTimeline timeline, int me)
    {
        Map = match.Map;
        var deaths = new List<MapMark>();
        var takedowns = new List<MapMark>();
        foreach (var e in timeline.Events.Where(e => e.K == "kill" && (e.X != 0 || e.Y != 0)).OrderBy(e => e.T))
        {
            var mark = new MapMark(match.Id, e.T, e.X, e.Y, Phase(match.Map, e.T));
            if (e.Victim == me) deaths.Add(mark);
            else if (e.P == me || e.Assists?.Contains(me) == true) takedowns.Add(mark);
        }
        Deaths = deaths;
        Takedowns = takedowns;
        HasPlaces = timeline.V >= 3;
    }

    public int Map { get; }
    public bool HasPlaces { get; }
    public IReadOnlyList<MapMark> Deaths { get; }
    /// <summary>Kills and assists.</summary>
    public IReadOnlyList<MapMark> Takedowns { get; }

    /// <summary>
    /// Early, mid or late: on Summoner's Rift before 14 minutes (laning), before 25, then late; ARAM games are shorter
    /// (before 7, before 15).
    /// </summary>
    public static GamePhase Phase(int map, int seconds)
    {
        var (mid, late) = map == 12 ? (7 * 60, 15 * 60) : (LaneReport.EarlySeconds, 25 * 60);
        return seconds < mid ? GamePhase.Early : seconds < late ? GamePhase.Mid : GamePhase.Late;
    }

    /// <summary>
    /// The map's extent in Riot's units (for placing a mark on its picture): Summoner's Rift and the Howling Abyss, from
    /// Riot's documentation of the map coordinates.
    /// </summary>
    public static (int MinX, int MinY, int MaxX, int MaxY) Bounds(int map) => map == 12
        ? (-28, -19, 12_849, 12_858)
        : (-120, -120, 14_870, 14_980);
}
