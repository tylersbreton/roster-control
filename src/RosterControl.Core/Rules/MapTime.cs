using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>A part of Summoner's Rift, seen from the player's own side.</summary>
public enum MapZone { Base, Lane, Jungle, River, EnemyJungle, EnemyLane, EnemyBase }

/// <summary>Where a player was at a minute mark: the time, the place in Riot's units, the zone and the phase.</summary>
public sealed record MapSample(int T, int X, int Y, MapZone Zone, GamePhase Phase);

/// <summary>
/// Where a player spent a Summoner's Rift game: their place at each minute mark of the timeline (version 3 on), each put
/// in a <see cref="MapZone"/>. A minute mark is a sample, not the whole minute; one where Riot had no place is left out.
/// </summary>
public sealed class MapTime
{
    /// <summary>A base reaches this far (Riot's units) from its corner: past the inhibitor turrets.</summary>
    private const int BaseReach = 4700;

    /// <summary>The river: this far either side of the line from corner to corner (in x + y).</summary>
    private const int RiverReach = 1200;

    /// <summary>A side lane is this close to the map's edge; mid this close to its diagonal (in x - y).</summary>
    private const int SideLaneReach = 2300;
    private const int MidLaneReach = 1200;

    public MapTime(RiotMatch match, RiotTimeline timeline, int player)
    {
        Player = player;
        var team = player >= 0 && player < match.Players.Count ? match.Players[player].Team : 100;
        Team = team;
        Samples = timeline.V < 3 ? [] : timeline.Frames.Where(f => f.T > 0 && f.HasPlace(player))
            .Select(f => new MapSample(f.T, f.X(player), f.Y(player), Zone(f.X(player), f.Y(player), team), MapMarks.Phase(11, f.T))).ToList();
    }

    public int Player { get; }
    /// <summary>100 (blue, bottom left) or 200 (red, top right).</summary>
    public int Team { get; }
    public IReadOnlyList<MapSample> Samples { get; }

    /// <summary>The place turned so the player's base is at the bottom left (red side games are turned around).</summary>
    public static (int X, int Y) FromBlueSide(int x, int y, int team)
    {
        if (team != 200) return (x, y);
        var (minX, minY, maxX, maxY) = MapMarks.Bounds(11);
        return (minX + maxX - x, minY + maxY - y);
    }

    /// <summary>The zone a place is in, for a player on <paramref name="team"/>.</summary>
    public static MapZone Zone(int x, int y, int team)
    {
        (x, y) = FromBlueSide(x, y, team);
        var (minX, minY, maxX, maxY) = MapMarks.Bounds(11);
        double Far(double dx, double dy) => dx * dx + dy * dy;
        if (Far(x - minX, y - minY) < (double)BaseReach * BaseReach) return MapZone.Base;
        if (Far(maxX - x, maxY - y) < (double)BaseReach * BaseReach) return MapZone.EnemyBase;
        var middle = (minX + maxX + minY + maxY) / 2;
        var ours = x + y < middle;
        var lane = x - minX < SideLaneReach || maxY - y < SideLaneReach || y - minY < SideLaneReach || maxX - x < SideLaneReach
            || Math.Abs(x - y) < MidLaneReach;
        if (lane) return ours ? MapZone.Lane : MapZone.EnemyLane;
        if (Math.Abs(x + y - middle) < RiverReach) return MapZone.River;
        return ours ? MapZone.Jungle : MapZone.EnemyJungle;
    }

    /// <summary>Whether a zone is on the enemy's half of the map.</summary>
    public static bool IsEnemyHalf(MapZone zone) => zone is MapZone.EnemyBase or MapZone.EnemyJungle or MapZone.EnemyLane;
}

/// <summary>The share of minute marks in each zone, from the samples counted.</summary>
public sealed record ZoneShares(int Samples, IReadOnlyDictionary<MapZone, double> Shares)
{
    public double this[MapZone zone] => Shares.GetValueOrDefault(zone, double.NaN);
    public double EnemyHalf => Samples == 0 ? double.NaN : Shares.Where(s => MapTime.IsEnemyHalf(s.Key)).Sum(s => s.Value);

    public static ZoneShares Of(IEnumerable<MapSample> samples)
    {
        var list = samples.ToList();
        return new ZoneShares(list.Count, Enum.GetValues<MapZone>().ToDictionary(z => z, z => list.Count == 0 ? double.NaN : (double)list.Count(s => s.Zone == z) / list.Count));
    }
}

/// <summary>One cell of a heat map: its column and row (from the top left) and how many minute marks fell in it.</summary>
public sealed record HeatCell(int Column, int Row, int Count);

/// <summary>
/// Where a player spends their time over many games (or one): the share of minute marks in each zone for them and their
/// lane opponents in the same games, and a heat map, for a phase (or all of the game) and for wins, losses or both. The heat
/// map is seen from the blue side when <paramref name="blueSide"/> (red side games turned around), as on the map otherwise.
/// </summary>
public sealed class MapTimeTrends
{
    /// <summary>The heat map's cells across and down.</summary>
    public const int Cells = 24;

    public MapTimeTrends(IReadOnlyList<(MapTime Mine, MapTime? Theirs, bool Win)> games, GamePhase? phase = null, bool? wins = null, bool blueSide = true)
    {
        var picked = games.Where(g => wins is null || g.Win == wins).ToList();
        bool In(MapSample s) => phase is null || s.Phase == phase;
        var mine = picked.SelectMany(g => g.Mine.Samples.Where(In).Select(s => (Sample: s, g.Mine.Team))).ToList();
        Games = picked.Count(g => g.Mine.Samples.Any(In));
        Mine = ZoneShares.Of(mine.Select(m => m.Sample));
        Theirs = ZoneShares.Of(picked.Where(g => g.Theirs is not null).SelectMany(g => g.Theirs!.Samples.Where(In)));
        var (minX, minY, maxX, maxY) = MapMarks.Bounds(11);
        var cells = new Dictionary<(int, int), int>();
        foreach (var (s, team) in mine)
        {
            var (x, y) = blueSide ? MapTime.FromBlueSide(s.X, s.Y, team) : (s.X, s.Y);
            var column = Math.Clamp((int)((double)(x - minX) / (maxX - minX) * Cells), 0, Cells - 1);
            var row = Math.Clamp((int)((1 - (double)(y - minY) / (maxY - minY)) * Cells), 0, Cells - 1);
            cells[(column, row)] = cells.GetValueOrDefault((column, row)) + 1;
        }
        Heat = cells.Select(c => new HeatCell(c.Key.Item1, c.Key.Item2, c.Value)).OrderBy(c => c.Row).ThenBy(c => c.Column).ToList();
    }

    /// <summary>Games with at least one minute mark counted.</summary>
    public int Games { get; }
    public ZoneShares Mine { get; }
    /// <summary>The lane opponents' shares in the same games (no samples when there were none).</summary>
    public ZoneShares Theirs { get; }
    public IReadOnlyList<HeatCell> Heat { get; }
}
