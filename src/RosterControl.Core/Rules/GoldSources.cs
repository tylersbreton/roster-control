using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>Where gold came from.</summary>
public enum GoldSource { Minions, Monsters, Passive, Kills, Shutdowns, Objectives, Other }

/// <summary>
/// Where a player's gold came from in a Summoner's Rift game, adding up to the gold they earned (the timeline's last
/// figure less the 500 to start with). Riot's own figures from timeline version 6: the bounties for their kills and
/// shutdowns, and for the epic monsters and buildings they took. Worked out from the game's gold values: minions (by the
/// minion CS each minute and the waves then), camps (by the jungle CS), and the gold everyone gets over time. Before
/// version 6 kills are worked out from the victim's level too, and shutdowns and objectives go into the rest. The rest
/// (<see cref="GoldSource.Other"/>) is assists, turret plates, the gold the whole team gets for a tower or monster, items
/// that make gold, and whatever the estimates are off by; if they come to more than was earned, they're scaled down.
/// </summary>
public sealed class GoldSources
{
    /// <summary>Gold to start with on Summoner's Rift.</summary>
    public const int StartingGold = 500;

    /// <summary>The gold everyone gets over time: 20.4 every 10 seconds from 1:05.</summary>
    public const double PassivePerSecond = 2.04;
    public const int PassiveFrom = 65;

    /// <summary>About what a camp's CS is worth: a camp gives about 85 gold for its 4 CS.</summary>
    public const double CampGoldPerCs = 21;

    private GoldSources(int earned, IReadOnlyDictionary<GoldSource, int> parts, bool fromRiot)
    {
        Earned = earned;
        Parts = parts;
        FromRiot = fromRiot;
    }

    public int Earned { get; }
    public IReadOnlyDictionary<GoldSource, int> Parts { get; }
    public int this[GoldSource source] => Parts.GetValueOrDefault(source);

    /// <summary>Kills, shutdowns and objectives are Riot's own figures (timeline version 6); estimated before.</summary>
    public bool FromRiot { get; }

    /// <summary>Whether a part is worked out rather than Riot's figure.</summary>
    public bool IsEstimated(GoldSource source) => source switch
    {
        GoldSource.Minions or GoldSource.Monsters or GoldSource.Passive or GoldSource.Other => true,
        _ => !FromRiot,
    };

    /// <summary>The average gold a minion gives at a time, over a run of waves then (cannons included).</summary>
    public static double MinionGold(int t) => t < 14 * 60 ? (9 * 20 + 9 * 14 + 50) / 19.0
        : t < 25 * 60 ? (5 * 20 + 6 * 14 + 59) / 12.0
        : t < 30 * 60 ? (2 * 20 + 3 * 14 + 66) / 6.0
        : (2 * 20 + 2 * 14 + 69) / 5.0;

    /// <summary>A champion kill's base gold for a victim at a level: 300 to level 6, then 10 more a level.</summary>
    public static int KillGold(int victimLevel) => 300 + 10 * Math.Max(0, victimLevel - 6);

    /// <summary>A player's (0-9) gold by where it came from; null off Summoner's Rift or without frames.</summary>
    public static GoldSources? For(RiotMatch match, RiotTimeline timeline, int player)
    {
        if (match.Map != 11 || player < 0 || player >= match.Players.Count) return null;
        var frames = timeline.Frames.OrderBy(f => f.T).ToList();
        if (frames.Count < 2) return null;
        var earned = Math.Max(0, frames[^1].Gold(player) - StartingGold);
        var end = frames[^1].T;
        double minions = 0, monsters = 0;
        for (var i = 1; i < frames.Count; i++)
        {
            var (a, b) = (frames[i - 1], frames[i]);
            var jungle = Math.Max(0, b.JungleCs(player) - a.JungleCs(player));
            var lane = Math.Max(0, b.Cs(player) - a.Cs(player) - jungle);
            minions += lane * MinionGold((a.T + b.T) / 2);
            monsters += jungle * CampGoldPerCs;
        }
        var passive = Math.Max(0, end - PassiveFrom) * PassivePerSecond;
        var fromRiot = timeline.V >= 6;
        double kills = 0, shutdowns = 0, objectives = 0;
        var firstBlood = timeline.Events.Where(e => e.K == "kill").MinBy(e => e.T);
        foreach (var e in timeline.Events)
        {
            if (e.P != player) continue;
            switch (e.K)
            {
                case "kill" when fromRiot:
                    kills += e.Bounty;
                    shutdowns += e.Shutdown;
                    break;
                case "kill":
                    kills += KillGold(timeline.At(e.T)?.Level(e.Victim) ?? 1) + (ReferenceEquals(e, firstBlood) ? 100 : 0);
                    break;
                case "monster" or "building" when fromRiot:
                    objectives += e.Bounty;
                    break;
            }
        }
        // The estimates can't come to more than was earned: scale them down to fit what Riot's figures leave.
        var known = kills + shutdowns + objectives;
        var estimated = minions + monsters + passive + (fromRiot ? 0 : kills);
        var room = earned - (fromRiot ? known : 0);
        if (estimated > room && estimated > 0)
        {
            var scale = Math.Max(0, room) / estimated;
            minions *= scale;
            monsters *= scale;
            passive *= scale;
            if (!fromRiot) kills *= scale;
        }
        var parts = new Dictionary<GoldSource, int>
        {
            [GoldSource.Minions] = (int)Math.Round(minions),
            [GoldSource.Monsters] = (int)Math.Round(monsters),
            [GoldSource.Passive] = (int)Math.Round(passive),
            [GoldSource.Kills] = (int)Math.Round(kills),
            [GoldSource.Shutdowns] = (int)Math.Round(shutdowns),
            [GoldSource.Objectives] = (int)Math.Round(objectives),
        };
        parts[GoldSource.Other] = Math.Max(0, earned - parts.Values.Sum());
        return new GoldSources(earned, parts, fromRiot);
    }
}

/// <summary>Gold by where it came from over many games: the average a game for the player and their lane opponents.</summary>
public sealed class GoldSourceTrends
{
    public GoldSourceTrends(IReadOnlyList<(GoldSources Mine, GoldSources? Theirs)> games)
    {
        Games = games.Count;
        FromRiot = games.Count(g => g.Mine.FromRiot);
        Mine = Average(games.Select(g => g.Mine).ToList());
        var theirs = games.Where(g => g.Theirs is not null).Select(g => g.Theirs!).ToList();
        OpponentGames = theirs.Count;
        Theirs = Average(theirs);
    }

    public int Games { get; }
    /// <summary>Games whose kills, shutdowns and objectives are Riot's figures.</summary>
    public int FromRiot { get; }
    public int OpponentGames { get; }
    public IReadOnlyDictionary<GoldSource, double> Mine { get; }
    public IReadOnlyDictionary<GoldSource, double> Theirs { get; }

    private static IReadOnlyDictionary<GoldSource, double> Average(IReadOnlyList<GoldSources> games) =>
        Enum.GetValues<GoldSource>().ToDictionary(s => s, s => games.Count == 0 ? 0 : games.Average(g => (double)g[s]));
}
