using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

public enum DraftSide
{
    Blue,
    Red,
}

/// <summary>Ranked draft (Solo/Duo and Flex): five bans each, then picks B1, R1, R2, B2, B3, R3, R4, B4, B5, R5.</summary>
public static class DraftOrder
{
    /// <summary>The ten picks in order: the side and that team's pick number (0–4).</summary>
    public static readonly IReadOnlyList<(DraftSide Side, int Index)> Picks =
    [
        (DraftSide.Blue, 0), (DraftSide.Red, 0), (DraftSide.Red, 1), (DraftSide.Blue, 1), (DraftSide.Blue, 2),
        (DraftSide.Red, 2), (DraftSide.Red, 3), (DraftSide.Blue, 3), (DraftSide.Blue, 4), (DraftSide.Red, 4),
    ];

    /// <summary>Where a team's pick comes in the draft: 1–10.</summary>
    public static int Number(DraftSide side, int index) => Picks.ToList().IndexOf((side, index)) + 1;

    public static DraftSide Other(this DraftSide side) => side == DraftSide.Blue ? DraftSide.Red : DraftSide.Blue;
}

/// <summary>An enemy pick and the role it is (thought to be) played in.</summary>
public sealed record DraftEnemy(string ChampionId, Position? Role);

/// <summary>The draft so far, as seen from your seat.</summary>
/// <param name="Role">The role you're playing.</param>
/// <param name="Bans">Every ban, both teams.</param>
/// <param name="Allies">Your team's picks other than yours.</param>
/// <param name="Enemies">The enemy picks with their roles (set by you, or guessed with <see cref="DraftAdvisor.GuessRoles"/>).</param>
public sealed record DraftState(Position Role, IReadOnlyCollection<string> Bans, IReadOnlyCollection<string> Allies, IReadOnlyList<DraftEnemy> Enemies)
{
    /// <summary>The enemy in your role, once picked.</summary>
    public string? LaneOpponent => Enemies.FirstOrDefault(e => e.Role == Role)?.ChampionId;

    public bool IsTaken(string championId) =>
        Bans.Concat(Allies).Concat(Enemies.Select(e => e.ChampionId)).Contains(championId, StringComparer.OrdinalIgnoreCase);
}

/// <summary>A likely lane opponent that beats the option, and how likely you are to meet it.</summary>
/// <param name="Share">Its share of the likely lane opponents' picks (0–1).</param>
/// <param name="WinRate">The option's win rate against it (OP.GG), when known.</param>
public sealed record DraftThreat(string ChampionId, double Share, double? WinRate, bool FromNote);

/// <summary>One champion you could pick, scored for the draft so far.</summary>
/// <param name="Verdict">With your lane opponent picked: +1 good into them, −1 weak, 0 even or unknown (your note decides).</param>
/// <param name="ExpectedWinRate">
/// Against your lane opponent once picked; before that, the average against everyone who could still play your lane,
/// weighted by how often each is picked (OP.GG). Null without OP.GG's numbers.
/// </param>
/// <param name="HeadToHead">The lane opponent is picked and OP.GG has numbers for the pair (else the champion's overall win rate).</param>
/// <param name="Risk">Share of the likely lane opponents (by pick rate) that beat it: your weak notes, or OP.GG 48% or less.</param>
/// <param name="Coverage">Share of the likely lane opponents OP.GG has head-to-head numbers for.</param>
/// <param name="Reasons">Your notes against the enemy picks, and the lane matchup.</param>
/// <param name="Threats">The most likely lane opponents that beat it (blind), most picked first.</param>
/// <param name="Value">What the options are ranked by: expected win rate, less <see cref="DraftAdvisor.RiskWeight"/> × risk, plus a point per net note against the other enemies.</param>
public sealed record DraftOption(
    string ChampionId,
    RosterEntry? Entry,
    int Verdict,
    double? ExpectedWinRate,
    bool HeadToHead,
    double Risk,
    double Coverage,
    IReadOnlyList<CounterReason> Reasons,
    IReadOnlyList<DraftThreat> Threats,
    double Value)
{
    public bool InPool => Entry is not null;
}

/// <param name="Pool">
/// Your champions for the role that are still available, best first (good into the lane opponent, then those OP.GG has
/// numbers for, by value; your priority and stars break near ties).
/// </param>
/// <param name="Outside">Up to <see cref="DraftAdvisor.OutsideCount"/> champions outside your pool that rank above your best (every champion, best first, when the pool is empty).</param>
/// <param name="Blind">Your lane opponent isn't picked yet: the options are scored against everyone who could still play it.</param>
/// <param name="LikelyOpponents">Who could still be your lane opponent and how likely (blind only), most likely first.</param>
public sealed record DraftAdvice(IReadOnlyList<DraftOption> Pool, IReadOnlyList<DraftOption> Outside, bool Blind, IReadOnlyList<(string ChampionId, double Share)> LikelyOpponents);

/// <summary>
/// Suggests your pick at any point in the draft. Once your lane opponent is picked, the options are ranked by the
/// lane matchup (your note decides, else OP.GG's win rate). Before that ("blind"), by the expected win rate against
/// everyone OP.GG says is commonly played in your role and is still available, weighted by pick rate, less a penalty
/// for the share of them that counter it. Your notes against the other enemy picks count a little either way.
/// OP.GG's numbers are lane against lane, so enemies in other roles only count through your notes.
/// </summary>
public static class DraftAdvisor
{
    /// <summary>How much counter risk costs: 10% of likely opponents countering it costs one point of win rate.</summary>
    public const double RiskWeight = 0.1;

    /// <summary>Each net Good/Weak note against an enemy outside your lane: half a point of win rate.</summary>
    public const double NoteWeight = 0.005;

    /// <summary>Champions outside your pool shown when they rank above your best.</summary>
    public const int OutsideCount = 3;

    /// <summary>Options within this much of each other count as tied, and your priority and stars decide (0.5 points).</summary>
    public const double TieBand = 0.005;

    /// <param name="outsideCount">How many champions outside the pool to return (more for suggestions from every champion).</param>
    public static DraftAdvice Advise(DraftState state, IReadOnlyCollection<ScopedEntry> pool, IReadOnlyCollection<Matchup> matchups, MetaIndex? meta, int outsideCount = OutsideCount)
    {
        var byPair = MatchupResolver.Index(matchups);
        var role = state.Role;
        var lane = state.LaneOpponent;

        // Blind: who could still play your lane (OP.GG's champions for the role that aren't banned or picked), by pick rate.
        var likely = new List<(string ChampionId, double Share)>();
        if (lane is null && meta is not null)
        {
            var open = meta.Published(role).Where(s => !state.IsTaken(s.Champion)).Select(s => (s.Champion, Weight: s.PickRate ?? 0)).ToList();
            var total = open.Sum(o => o.Weight);
            if (total > 0) likely = open.Where(o => o.Weight > 0).Select(o => (o.Champion, o.Weight / total)).ToList();
        }

        DraftOption Score(string championId, RosterEntry? entry)
        {
            var reasons = new List<CounterReason>();
            var overall = meta?.Stat(championId, role)?.WinRate;
            var verdict = 0;
            double? expected = overall;
            var headToHead = false;
            double risk = 0, coverage = 0;
            var threats = new List<DraftThreat>();

            if (lane is not null)
            {
                var reason = MatchupResolver.Combined(championId, lane, role, byPair, meta, role);
                if (reason is not null)
                {
                    reasons.Add(reason);
                    verdict = reason.Favorable ? 1 : -1;
                    risk = reason.Favorable ? 0 : 1;
                }
                if (meta?.Versus(championId, role, lane) is { } v)
                {
                    expected = v.WinRate;
                    headToHead = true;
                    coverage = 1;
                }
            }
            else if (likely.Count > 0)
            {
                var baseline = overall ?? 0.5;
                double sum = 0;
                foreach (var (opponent, share) in likely)
                {
                    if (string.Equals(opponent, championId, StringComparison.OrdinalIgnoreCase)) continue;
                    var versus = meta!.Versus(championId, role, opponent);
                    if (versus is not null) coverage += share;
                    sum += share * (versus?.WinRate ?? baseline);
                    var reason = MatchupResolver.Combined(championId, opponent, role, byPair, meta, role);
                    if (reason is { Favorable: false })
                    {
                        risk += share;
                        threats.Add(new DraftThreat(opponent, share, versus?.WinRate, !reason.FromMeta));
                    }
                }
                var self = likely.FirstOrDefault(l => string.Equals(l.ChampionId, championId, StringComparison.OrdinalIgnoreCase)).Share;
                expected = self < 1 ? sum / (1 - self) : baseline;
                if (self is > 0 and < 1)
                {
                    risk /= 1 - self;
                    coverage /= 1 - self;
                }
            }

            // Your notes against the enemies in other roles (OP.GG has nothing on those: its numbers are lane against lane).
            var notes = 0;
            foreach (var enemy in state.Enemies.Where(e => !string.Equals(e.ChampionId, lane, StringComparison.OrdinalIgnoreCase)))
            {
                if (MatchupResolver.Reason(championId, enemy.ChampionId, role, byPair) is not { } note) continue;
                reasons.Add(note);
                notes += note.Favorable ? 1 : -1;
            }

            var value = (expected ?? 0.5) - RiskWeight * (lane is null ? risk : 0) + NoteWeight * notes;
            return new DraftOption(championId, entry, verdict, expected, headToHead, risk, coverage,
                reasons, threats.OrderByDescending(t => t.Share).ToList(), value);
        }

        var options = pool
            .Where(e => !state.IsTaken(e.Entry.ChampionId))
            .DistinctBy(e => MetaIndex.Key(e.Entry.ChampionId))
            .Select(e => Score(e.Entry.ChampionId, e.Entry))
            .OrderByDescending(o => o.Verdict)
            .ThenByDescending(o => o.ExpectedWinRate is not null) // an unknown isn't an even matchup: known numbers first
            .ThenByDescending(o => Band(o.Value))
            .ThenBy(o => o.Entry!.Priority)
            .ThenByDescending(o => o.Entry!.Proficiency)
            .ThenByDescending(o => o.Value)
            .ThenBy(o => o.ChampionId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var outside = new List<DraftOption>();
        if (meta is not null)
        {
            var yours = pool.Select(e => e.Entry.ChampionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var best = options.FirstOrDefault();
            outside = meta.Published(role)
                .Where(s => !yours.Contains(s.Champion) && !state.IsTaken(s.Champion))
                .Select(s => Score(s.Champion, null))
                .Where(o => best is null || o.Verdict > best.Verdict || (o.Verdict == best.Verdict && Band(o.Value) > Band(best.Value)))
                .OrderByDescending(o => o.Verdict)
                .ThenByDescending(o => o.Value)
                .ThenBy(o => o.ChampionId, StringComparer.OrdinalIgnoreCase)
                .Take(outsideCount)
                .ToList();
        }

        return new DraftAdvice(options, outside, lane is null, likely.OrderByDescending(l => l.Share).ToList());
    }

    private static long Band(double value) => (long)Math.Round(value / TieBand);

    /// <summary>
    /// How likely a champion is to be played in a role: OP.GG's share of its games in that role, a little for roles it's
    /// only estimated in, else whether Data Dragon/Meraki list the role for it.
    /// </summary>
    public static double RoleLikelihood(MetaIndex? meta, string championId, IReadOnlyCollection<Position> knownPositions, Position role)
    {
        if (meta?.Stat(championId, role) is { } stat) return stat.Estimated ? 0.03 : Math.Max(stat.RoleRate ?? 0.5, 0.05);
        if (meta?.MainRole(championId) is not null) return 0.005;
        return knownPositions.Contains(role) ? 0.5 : 0.01;
    }

    /// <summary>
    /// Gives each pick without a role the most likely one, each role at most once per team: the assignment with the
    /// highest combined likelihood. Roles you set are kept (and not given to anyone else).
    /// </summary>
    /// <param name="fixedRoles">The role you set for each pick, or null to guess.</param>
    public static IReadOnlyList<Position?> GuessRoles(IReadOnlyList<string> champions, IReadOnlyList<Position?> fixedRoles, Func<string, Position, double> likelihood)
    {
        var result = fixedRoles.ToArray();
        var open = PositionInfo.All.Where(p => !fixedRoles.Contains(p)).ToList();
        var guess = Enumerable.Range(0, champions.Count).Where(i => fixedRoles[i] is null).ToList();
        if (guess.Count == 0 || open.Count == 0) return result;

        double bestScore = double.NegativeInfinity;
        Position?[] best = new Position?[guess.Count];
        var current = new Position?[guess.Count];
        var used = new bool[open.Count];

        void Search(int k, double score)
        {
            if (k == guess.Count)
            {
                if (score > bestScore)
                {
                    bestScore = score;
                    Array.Copy(current, best, current.Length);
                }
                return;
            }
            var any = false;
            for (var r = 0; r < open.Count; r++)
            {
                if (used[r]) continue;
                any = true;
                used[r] = true;
                current[k] = open[r];
                Search(k + 1, score + Math.Log(Math.Max(likelihood(champions[guess[k]], open[r]), 1e-6)));
                used[r] = false;
            }
            if (!any)
            {
                // More picks than free roles (you set two picks to the same role): the rest stay unknown.
                current[k] = null;
                Search(k + 1, score);
            }
        }

        Search(0, 0);
        for (var i = 0; i < guess.Count; i++) result[guess[i]] = best[i];
        return result;
    }
}

public enum DamageKind
{
    Physical,
    Magic,
}

/// <summary>A team's damage so far: magic-leaning champions (Data Dragon rates their magic above their attack) vs the rest.</summary>
public sealed record DamageMix(int Physical, int Magic)
{
    /// <summary>The picks needed before a one-sided team is worth a warning.</summary>
    public const int WarnFrom = 3;

    public static DamageKind Of(ChampionInfo champion) => champion.Stats?.AdaptiveAp == true ? DamageKind.Magic : DamageKind.Physical;

    public static DamageMix Of(IEnumerable<ChampionInfo> team)
    {
        var kinds = team.Select(Of).ToList();
        return new DamageMix(kinds.Count(k => k == DamageKind.Physical), kinds.Count(k => k == DamageKind.Magic));
    }

    public int Count => Physical + Magic;

    /// <summary>The kind of damage the team has none of, once it has <see cref="WarnFrom"/> picks.</summary>
    public DamageKind? Missing => Count < WarnFrom ? null : Magic == 0 ? DamageKind.Magic : Physical == 0 ? DamageKind.Physical : null;
}
