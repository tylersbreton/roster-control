using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>A stretch of a game: the CS taken in it and what there was to take (estimated).</summary>
public sealed record CsPhase(int From, int To, int Cs, double Available)
{
    /// <summary>The CS taken as a share of what there was; over 1 when taking more than one lane's (or side's) worth.</summary>
    public double Share => Available <= 0 ? double.NaN : Cs / Available;
}

/// <summary>
/// How much of the farm there was a player took, by phase (0–10, 10–20 and 20 minutes on): top, mid and the ADC against
/// one lane's minions (the waves come on a fixed schedule), a jungler against their own side's six camps (as if each was
/// taken the moment it was up). Supports aren't counted. From the timeline's CS split into minions and camps (version 4 on).
/// What there was is an estimate: it leaves out super minions, the Rift Scuttler, epic monsters, and the walk to lane.
/// </summary>
public sealed class CsEfficiency
{
    /// <summary>The phases' edges, in seconds.</summary>
    public static readonly IReadOnlyList<int> Edges = [10 * 60, 20 * 60];

    /// <summary>A wave reaches its lane about this long (seconds) after it spawns.</summary>
    public const int WalkSeconds = 30;

    /// <summary>A camp's CS (every camp gives 4).</summary>
    public const int CampCs = 4;

    /// <summary>A phase shorter than this (seconds) at the end of a game isn't counted.</summary>
    private const int ShortestPhase = 120;

    private static readonly (int First, int Respawn)[] Camps =
    [
        (55, 300), // Blue Sentinel
        (55, 300), // Red Brambleback
        (67, 135), // Gromp
        (55, 135), // Murk Wolves
        (55, 135), // Raptors
        (67, 135), // Krugs
    ];

    private CsEfficiency(bool isJungle, IReadOnlyList<CsPhase> phases)
    {
        IsJungle = isJungle;
        Phases = phases;
    }

    /// <summary>A jungler's (camps), not a laner's (minions).</summary>
    public bool IsJungle { get; }
    public IReadOnlyList<CsPhase> Phases { get; }

    /// <summary>The share over the whole game.</summary>
    public double Overall
    {
        get
        {
            var available = Phases.Sum(p => p.Available);
            return available <= 0 ? double.NaN : Phases.Sum(p => p.Cs) / available;
        }
    }

    public CsPhase? Phase(int index) => index >= 0 && index < Phases.Count ? Phases[index] : null;

    /// <summary>A player's (0-9) farm, or null for a support, without a role, off Summoner's Rift or before timeline version 4.</summary>
    public static CsEfficiency? For(RiotMatch match, RiotTimeline timeline, int player)
    {
        if (timeline.V < 4 || match.Map != 11 || player < 0 || player >= match.Players.Count) return null;
        if (match.Players[player].Role is not { } role || role == Position.Support) return null;
        var frames = timeline.Frames.OrderBy(f => f.T).ToList();
        if (frames.Count < 2) return null;
        var jungle = role == Position.Jungle;
        int CsAt(RiotTimelineFrame f) => jungle ? f.JungleCs(player) : f.Cs(player) - f.JungleCs(player);
        int At(int t) => frames.LastOrDefault(f => f.T <= t + 30) is { } f ? CsAt(f) : 0;
        var end = Math.Min(match.Duration, frames[^1].T);
        var phases = new List<CsPhase>();
        var from = 0;
        foreach (var edge in Edges.Append(int.MaxValue))
        {
            var to = Math.Min(edge, end);
            if (to - from < ShortestPhase) break;
            var cs = Math.Max(0, (to == end ? CsAt(frames[^1]) : At(to)) - At(from));
            phases.Add(new CsPhase(from, to, cs, jungle ? CampsBetween(from, to) : MinionsBetween(from, to)));
            from = to;
            if (to == end) break;
        }
        return phases.Count == 0 ? null : new CsEfficiency(jungle, phases);
    }

    /// <summary>
    /// Waves' spawn times and minions: from 0:30 every 30 seconds, every 25 from 14:00 and every 20 from 30:00; three melee
    /// and three casters, a cannon every third wave, every second from 14:00 and every wave from 25:00 (a melee fewer with a
    /// cannon from 14:00, a caster fewer from 30:00).
    /// </summary>
    public static IEnumerable<(int T, int Minions)> Waves(int until)
    {
        var wave = 0;
        for (var t = 30; t <= until; t += t < 14 * 60 ? 30 : t < 30 * 60 ? 25 : 20)
        {
            wave++;
            var cannon = t < 14 * 60 ? wave % 3 == 0 : t < 25 * 60 ? wave % 2 == 0 : true;
            var melee = cannon && t >= 14 * 60 ? 2 : 3;
            var casters = t >= 30 * 60 ? 2 : 3;
            yield return (t, melee + casters + (cannon ? 1 : 0));
        }
    }

    /// <summary>One lane's minions reaching it between two times (seconds).</summary>
    public static double MinionsBetween(int from, int to) =>
        Waves(to).Where(w => w.T + WalkSeconds >= from && w.T + WalkSeconds < to).Sum(w => w.Minions);

    /// <summary>A side's camps' CS up between two times: each camp at its first spawn and again each respawn after.</summary>
    public static double CampsBetween(int from, int to)
    {
        var cs = 0;
        foreach (var (first, respawn) in Camps)
            for (var t = first; t < to; t += respawn)
                if (t >= from) cs += CampCs;
        return cs;
    }
}

/// <summary>
/// Farm over many games: each phase's share for the player and their lane opponents (in games with one), and the overall
/// share game by game for a trend.
/// </summary>
public sealed class CsTrends
{
    public CsTrends(IReadOnlyList<(RiotMatch Match, CsEfficiency Mine, CsEfficiency? Theirs)> games)
    {
        Games = games.Count;
        IsJungle = games.Count > 0 && games.All(g => g.Mine.IsJungle);
        double Share(IEnumerable<CsPhase?> phases)
        {
            var list = phases.OfType<CsPhase>().ToList();
            var available = list.Sum(p => p.Available);
            return available <= 0 ? double.NaN : list.Sum(p => p.Cs) / available;
        }
        Mine = Enumerable.Range(0, CsEfficiency.Edges.Count + 1).Select(i => Share(games.Select(g => g.Mine.Phase(i)))).ToList();
        Theirs = Enumerable.Range(0, CsEfficiency.Edges.Count + 1).Select(i => Share(games.Select(g => g.Theirs?.Phase(i)))).ToList();
        PhaseGames = Enumerable.Range(0, CsEfficiency.Edges.Count + 1).Select(i => games.Count(g => g.Mine.Phase(i) is not null)).ToList();
        ByGame = games.OrderBy(g => g.Match.Start).Select(g => (g.Match, g.Mine.Overall)).Where(g => !double.IsNaN(g.Overall)).ToList();
    }

    public int Games { get; }
    public bool IsJungle { get; }
    /// <summary>Each phase's share (0–10, 10–20, 20 on); NaN for a phase no game reached.</summary>
    public IReadOnlyList<double> Mine { get; }
    public IReadOnlyList<double> Theirs { get; }
    public IReadOnlyList<int> PhaseGames { get; }
    /// <summary>The whole game's share game by game, oldest first.</summary>
    public IReadOnlyList<(RiotMatch Match, double Overall)> ByGame { get; }
}
