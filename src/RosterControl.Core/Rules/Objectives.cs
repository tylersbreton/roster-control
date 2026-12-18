using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>An epic objective: Riot's name for it on a team (<see cref="RiotTeam.Objectives"/>) and in a timeline.</summary>
public sealed record ObjectiveKind(string Team, string Monster);

/// <summary>
/// One objective in one game: how many each team took (the game's own figures, any format from 2), whether your team took
/// the first, and from the timeline when the first fell and how many of your team's you were in on (a kill or an assist)
/// or near (<see cref="JungleReport.NearDistance"/> at the minute before or after). <see cref="HasTimeline"/> false: no
/// times and no part.
/// </summary>
public sealed record GameObjective(ObjectiveKind Kind, int Ours, int Theirs, bool? FirstOurs, int? FirstT, bool HasTimeline, int YouIn, int YouNear)
{
    public int Taken => Ours + Theirs;
}

/// <summary>
/// One objective over many games: your team's share of all taken, how often your team took the first and the win rate
/// either way, and (from the games with timelines) how many of your team's you were in on or near.
/// </summary>
public sealed record ObjectiveTrend(ObjectiveKind Kind, int Games, int Ours, int Theirs, int FirstGames, int FirstWins, int TheirFirstGames, int TheirFirstWins,
    int OursTimed, int YouIn, int YouNear)
{
    public int Taken => Ours + Theirs;
    public double Share => Taken == 0 ? double.NaN : (double)Ours / Taken;
    public double FirstRate => FirstGames + TheirFirstGames == 0 ? double.NaN : (double)FirstGames / (FirstGames + TheirFirstGames);
    public double WinAfterFirst => FirstGames == 0 ? double.NaN : (double)FirstWins / FirstGames;
    public double WinAfterTheirFirst => TheirFirstGames == 0 ? double.NaN : (double)TheirFirstWins / TheirFirstGames;
    /// <summary>The share of your team's (in games with timelines) you were in on or near.</summary>
    public double There => OursTimed == 0 ? double.NaN : (double)(YouIn + YouNear) / OursTimed;
}

/// <summary>
/// Objective control on Summoner's Rift: dragons, Void Grubs, Rift Herald, Baron and Atakhan, game by game and over many.
/// </summary>
public static class Objectives
{
    public static readonly IReadOnlyList<ObjectiveKind> All =
    [
        new("dragon", "DRAGON"), new("horde", "HORDE"), new("riftHerald", "RIFTHERALD"), new("baron", "BARON_NASHOR"), new("atakhan", "ATAKHAN"),
    ];

    /// <summary>The game's objectives that anyone took, for the player at <paramref name="me"/>; <paramref name="epics"/> from its timeline, if any.</summary>
    public static IReadOnlyList<GameObjective> ForGame(RiotMatch match, int me, IReadOnlyList<EpicTake>? epics)
    {
        if (match.Map != 11 || match.Remake || me < 0 || me >= match.Players.Count) return [];
        var myTeam = match.Players[me].Team;
        var mine = match.Teams.FirstOrDefault(t => t.Id == myTeam);
        var theirs = match.Teams.FirstOrDefault(t => t.Id != myTeam);
        var lines = new List<GameObjective>();
        foreach (var kind in All)
        {
            var ours = mine?.Objective(kind.Team) ?? new RiotObjective(false, 0);
            var their = theirs?.Objective(kind.Team) ?? new RiotObjective(false, 0);
            var takes = epics?.Where(e => e.Monster == kind.Monster).ToList();
            var oursCount = ours.Kills;
            var theirCount = their.Kills;
            // A game without the team figures (none taken by either, say) still has the timeline's.
            if (oursCount + theirCount == 0 && takes is { Count: > 0 })
            {
                oursCount = takes.Where(t => t.Ours).Sum(t => t.Count);
                theirCount = takes.Where(t => !t.Ours).Sum(t => t.Count);
            }
            if (oursCount + theirCount == 0) continue;
            var first = takes?.MinBy(t => t.T);
            bool? firstOurs = ours.First ? true : their.First ? false : first?.Ours;
            var oursTakes = takes?.Where(t => t.Ours).ToList() ?? [];
            lines.Add(new GameObjective(kind, oursCount, theirCount, firstOurs, first?.T, takes is not null,
                oursTakes.Where(t => t.You).Sum(t => t.Count), oursTakes.Where(t => !t.You && t.Near).Sum(t => t.Count)));
        }
        return lines;
    }

    /// <summary>Each objective over the games (with their timelines' epics where there are any).</summary>
    public static IReadOnlyList<ObjectiveTrend> Trends(IEnumerable<(RiotMatch Match, int Me, IReadOnlyList<EpicTake>? Epics)> games)
    {
        var all = games.Select(g => (g.Match, Win: g.Match.Players[g.Me].Win, Lines: ForGame(g.Match, g.Me, g.Epics))).ToList();
        return All.Select(kind =>
        {
            var lines = all.Select(g => (g.Win, Line: g.Lines.FirstOrDefault(l => l.Kind == kind))).Where(g => g.Line is not null).ToList();
            var timed = lines.Where(g => g.Line!.HasTimeline).ToList();
            return new ObjectiveTrend(kind, lines.Count, lines.Sum(g => g.Line!.Ours), lines.Sum(g => g.Line!.Theirs),
                lines.Count(g => g.Line!.FirstOurs == true), lines.Count(g => g.Line!.FirstOurs == true && g.Win),
                lines.Count(g => g.Line!.FirstOurs == false), lines.Count(g => g.Line!.FirstOurs == false && g.Win),
                timed.Sum(g => g.Line!.Ours), timed.Sum(g => g.Line!.YouIn), timed.Sum(g => g.Line!.YouNear));
        }).Where(t => t.Games > 0).ToList();
    }
}
