using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>
/// A ranked queue's standing at one moment, as the app saw it on a refresh. Riot only gives the current rank, so the
/// app keeps these (on the device) to chart LP over time: the history starts when the account was connected.
/// </summary>
public sealed record RankSnapshot(string Puuid, string Queue, string Tier, string Division, int Lp, int Wins, int Losses, DateTimeOffset At)
{
    /// <summary>Position on one scale across tiers (<see cref="RankLadder.Value"/>), for the chart.</summary>
    public int Ladder => RankLadder.Value(Tier, Division, Lp);

    public bool SameStanding(RiotRank r) => Tier == r.Tier && Division == r.Division && Lp == r.Lp && Wins == r.Wins && Losses == r.Losses;
}

public enum RankChangeKind
{
    /// <summary>The first rank seen in a queue (placements done, or the history just started).</summary>
    Placed,
    Promoted,
    Demoted,
}

/// <summary>A change worth a notification: a new tier or division.</summary>
public sealed record RankChange(RankChangeKind Kind, RankSnapshot? Before, RankSnapshot After);

/// <summary>
/// Ranks on one scale: each tier from Iron to Diamond is 400 (four divisions of 100 LP), and Master, Grandmaster and
/// Challenger share one LP ladder from 2800 (they have no divisions, and Grandmaster and Challenger are LP cut-offs).
/// </summary>
public static class RankLadder
{
    public static readonly string[] Tiers = ["IRON", "BRONZE", "SILVER", "GOLD", "PLATINUM", "EMERALD", "DIAMOND", "MASTER", "GRANDMASTER", "CHALLENGER"];
    public static readonly string[] Divisions = ["IV", "III", "II", "I"];
    public const int ApexStart = 2800;

    public static bool IsApex(string tier) => tier is "MASTER" or "GRANDMASTER" or "CHALLENGER";

    public static int Value(string tier, string division, int lp)
    {
        if (IsApex(tier)) return ApexStart + lp;
        var t = Math.Max(0, Array.IndexOf(Tiers, tier));
        var d = Math.Max(0, Array.IndexOf(Divisions, division));
        return t * 400 + d * 100 + lp;
    }

    /// <summary>The rank at a point on the scale (the inverse of <see cref="Value"/>): an estimate's tier, division and LP.</summary>
    public static (string Tier, string Division, int Lp) FromValue(int value)
    {
        if (value >= ApexStart) return ("MASTER", "I", value - ApexStart);
        value = Math.Max(0, value);
        return (Tiers[value / 400], Divisions[value % 400 / 100], value % 100);
    }

    /// <summary>Tier and division as a comparable step (LP aside): Iron IV is 0, Diamond I is 27, Master and up 28+.</summary>
    public static int Step(string tier, string division) =>
        IsApex(tier) ? 28 + Array.IndexOf(Tiers, tier) - 7 : Math.Max(0, Array.IndexOf(Tiers, tier)) * 4 + Math.Max(0, Array.IndexOf(Divisions, division));

    /// <summary>Where each division starts on the scale (Iron IV … Diamond I, then Master), for the chart's lines.</summary>
    public static IEnumerable<(int Value, string Tier, string Division)> Steps()
    {
        for (var t = 0; t < 7; t++)
            for (var d = 0; d < 4; d++)
                yield return (t * 400 + d * 100, Tiers[t], Divisions[d]);
        yield return (ApexStart, "MASTER", "");
    }
}

public static class RankHistory
{
    /// <summary>
    /// The ranked games one LP change covers: the season's wins and losses that came between two snapshots. The app only
    /// records the rank when it checks (at start, hourly, on Refresh, after a game on Windows), so a change can span
    /// several games, played while it wasn't running.
    /// </summary>
    public static (int Games, int Wins) GamesBetween(RankSnapshot before, RankSnapshot after)
    {
        if (IsNewSeason(before, after)) return (0, 0);
        var wins = Math.Max(0, after.Wins - before.Wins);
        return (wins + Math.Max(0, after.Losses - before.Losses), wins);
    }

    /// <summary>The season's wins or losses went down: a new season started between the two (they count from 0 again).</summary>
    public static bool IsNewSeason(RankSnapshot before, RankSnapshot after) => after.Wins < before.Wins || after.Losses < before.Losses;

    /// <summary>Kept per account and queue, oldest dropped first.</summary>
    public const int MaxSnapshots = 2000;

    public static readonly IReadOnlyList<string> Queues = ["RANKED_SOLO_5x5", "RANKED_FLEX_SR"];

    /// <summary>
    /// Adds the account's current ranks to <paramref name="history"/> where they changed since its last snapshot in that
    /// queue, and returns the changes worth telling the player about: a first rank, a promotion or a demotion.
    /// </summary>
    public static IReadOnlyList<RankChange> Record(List<RankSnapshot> history, string puuid, IReadOnlyList<RiotRank> ranks, DateTimeOffset now)
    {
        var changes = new List<RankChange>();
        foreach (var rank in ranks.Where(r => Queues.Contains(r.Queue) && r.Tier.Length > 0))
        {
            var last = history.LastOrDefault(s => s.Puuid == puuid && s.Queue == rank.Queue);
            if (last is not null && last.SameStanding(rank)) continue;
            var snapshot = new RankSnapshot(puuid, rank.Queue, rank.Tier, rank.Division, rank.Lp, rank.Wins, rank.Losses, now);
            history.Add(snapshot);
            if (last is null)
            {
                changes.Add(new RankChange(RankChangeKind.Placed, null, snapshot));
                continue;
            }
            var step = RankLadder.Step(rank.Tier, rank.Division).CompareTo(RankLadder.Step(last.Tier, last.Division));
            if (step != 0) changes.Add(new RankChange(step > 0 ? RankChangeKind.Promoted : RankChangeKind.Demoted, last, snapshot));
        }
        foreach (var queue in Queues)
        {
            var extra = history.Count(s => s.Puuid == puuid && s.Queue == queue) - MaxSnapshots;
            for (var i = 0; extra > 0 && i < history.Count;)
            {
                if (history[i].Puuid == puuid && history[i].Queue == queue) { history.RemoveAt(i); extra--; }
                else i++;
            }
        }
        return changes;
    }
}

/// <summary>A point on the LP chart: a snapshot (exact) or a game in between (estimated).</summary>
public sealed record LpPoint(DateTimeOffset At, int Ladder, bool Estimated, string? MatchId = null, bool? Win = null, bool Unusual = false);

/// <summary>
/// A ranked game's LP change: exact when the rank was checked right after it, else estimated. Unusual: it (or the change
/// it's a share of) doesn't fit the player's usual gains and losses: Riot doesn't say why (autofill protection, a
/// teammate leaving, demotion protection, a dodge, decay), so the screen lists the possibilities rather than guessing.
/// </summary>
/// TierDrop: the change it's part of includes dropping a tier, after which Riot places the player at 25, 50 or 75 LP, so
/// the game shows the usual gain or loss instead of a share.
public sealed record GameLp(string MatchId, int Change, bool Estimated, bool Win, DateTimeOffset At, bool Unusual = false, bool TierDrop = false);

/// <summary>What one LP change between two checks was, as far as Riot's rules and the season's record tell.</summary>
public enum LpSpanKind
{
    /// <summary>Ranked games, about as usual.</summary>
    Games,
    /// <summary>Ranked games, far off the usual gains and losses.</summary>
    Unusual,
    /// <summary>Ranked games including a drop to a lower tier (Riot places you at 25, 50 or 75 LP).</summary>
    TierDrop,
    /// <summary>The season's record went back down: ranks were reset.</summary>
    NewSeason,
    /// <summary>No games, Diamond and up, a whole number of days' decay (50 LP in Diamond, 75 in Master and up).</summary>
    Decay,
    /// <summary>No games and LP lost otherwise: a dodge or an adjustment.</summary>
    Dodge,
    /// <summary>No games and LP gained: an adjustment.</summary>
    Adjustment,
}

/// <summary>The LP a win and a loss are usually worth for this player, and how many single-game changes say so (0: the default).</summary>
public sealed record TypicalLp(int Gain, int Loss, int From);

/// <summary>
/// LP game by game. The app only knows the rank when it checks, so one change can cover several games (played while it
/// wasn't running). Those games get an estimated share of it: the season's wins and losses say how many of each there
/// were, the player's usual gain and loss (see <see cref="Typical"/>; 20 LP each without any) set the shares, adjusted
/// so they add up exactly to the change. Estimates are flagged, and so are changes far off the usual, for the screen to say so.
/// </summary>
public static class LpPerGame
{
    /// <summary>LP a ranked win or loss is worth when the app hasn't seen any of the player's own yet.</summary>
    public const int DefaultGain = 20, DefaultLoss = 20;

    /// <summary>
    /// Tiers in order, Master and up as one (they share one LP ladder). Riot's rules (support pages, 2026): reaching 100
    /// LP promotes with the leftover kept, and losing more than you have drops a division to 100 minus the shortfall, so
    /// the ladder's 100 LP a division is exact across those. Dropping a tier (or from Master) instead lands at 25, 50 or
    /// 75 LP, so such a change isn't only the games' LP.
    /// </summary>
    static int TierIndex(RankSnapshot s) => RankLadder.IsApex(s.Tier) ? 7 : Math.Max(0, Array.IndexOf(RankLadder.Tiers, s.Tier));

    public static bool IsTierDrop(RankSnapshot from, RankSnapshot to) => TierIndex(to) < TierIndex(from);

    /// <summary>What a change between two checks was (see <see cref="LpSpanKind"/>).</summary>
    public static LpSpanKind Kind(RankSnapshot from, RankSnapshot to, TypicalLp typical)
    {
        if (RankHistory.IsNewSeason(from, to)) return LpSpanKind.NewSeason;
        var (games, wins) = RankHistory.GamesBetween(from, to);
        var delta = to.Ladder - from.Ladder;
        if (games == 0)
            return delta >= 0 ? LpSpanKind.Adjustment
                : TierIndex(from) >= 6 && (-delta % 50 == 0 || -delta % 75 == 0 || IsTierDrop(from, to)) ? LpSpanKind.Decay
                : LpSpanKind.Dodge;
        if (IsTierDrop(from, to)) return LpSpanKind.TierDrop;
        return IsUnusual(delta, games, wins, typical) ? LpSpanKind.Unusual : LpSpanKind.Games;
    }

    /// <summary>How many of the latest single-game changes set the usual gain and loss (they drift with MMR).</summary>
    public const int Recent = 20;

    /// <summary>
    /// The usual gain and loss: the middle (median) of the latest exact single-game changes, so one odd game doesn't pull
    /// it. Left out: wins worth well over the usual (Aegis of Valor doubles some autofilled wins) and losses that cost
    /// nothing (forgiven, or demotion protection). With only one side seen, the other mirrors it.
    /// </summary>
    public static TypicalLp Typical(IEnumerable<(int Delta, bool Win)> singles)
    {
        var recent = singles.TakeLast(Recent).ToList();
        var losses = recent.Where(s => !s.Win && s.Delta < 0).Select(s => -s.Delta).ToList();
        var gains = recent.Where(s => s.Win && s.Delta > 0).Select(s => s.Delta).ToList();
        if (gains.Count >= 3)
        {
            var middle = Median(gains);
            gains = [.. gains.Where(g => g < middle * 1.6)];
        }
        var from = gains.Count + losses.Count;
        if (from == 0) return new TypicalLp(DefaultGain, DefaultLoss, 0);
        var gain = gains.Count > 0 ? Median(gains) : Median(losses);
        var loss = losses.Count > 0 ? Median(losses) : gain;
        return new TypicalLp((int)Math.Round(gain), (int)Math.Round(loss), from);
    }

    /// <summary>
    /// Whether a change is far off what this player usually gets for its games: one game outside 0.6–1.6× the usual (or
    /// the wrong way), or several whose shares would each move by more than a third of the usual. Only once the usual is
    /// the player's own, not the default.
    /// </summary>
    public static bool IsUnusual(int delta, int games, int wins, TypicalLp typical)
    {
        if (typical.From == 0 || games < 1) return false;
        if (games == 1)
            return wins == 1 ? delta <= 0 || delta >= typical.Gain * 1.6 || delta <= typical.Gain * 0.6
                             : delta >= 0 || -delta >= typical.Loss * 1.6 || -delta <= typical.Loss * 0.6;
        var shift = (delta - wins * (double)typical.Gain + (games - wins) * (double)typical.Loss) / games;
        return typical.Gain + shift < 1 || typical.Loss - shift < 1 || Math.Abs(shift) > Math.Max(4, Math.Min(typical.Gain, typical.Loss) / 3.0);
    }

    static double Median(List<int> values)
    {
        var sorted = values.Order().ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }

    /// <param name="snapshots">One account's snapshots in one ranked queue, any order.</param>
    public static (IReadOnlyList<LpPoint> Points, IReadOnlyList<GameLp> Games, TypicalLp Typical) For(RiotHistory history, IReadOnlyList<RankSnapshot> snapshots, string puuid, string rankQueue)
    {
        var ordered = snapshots.Where(s => s.Puuid == puuid && s.Queue == rankQueue).OrderBy(s => s.At).ToList();
        var queue = rankQueue == "RANKED_FLEX_SR" ? RiotQueues.RankedFlex : RiotQueues.RankedSolo;
        var ranked = history.Matches
            .Where(m => m.Queue == queue && !m.Remake && m.Player(puuid) is not null)
            .Select(m => (Match: m, End: m.StartedAt.AddSeconds(m.Duration), Win: m.Player(puuid)!.Win))
            .OrderBy(g => g.End).ToList();

        // Each span between two snapshots: its games (when they're all on the device, in order) and its change.
        var spans = new List<(RankSnapshot From, RankSnapshot To, int Games, int Wins, List<(RiotMatch Match, DateTimeOffset End, bool Win)> Stored)>();
        for (var i = 1; i < ordered.Count; i++)
        {
            var (games, wins) = RankHistory.GamesBetween(ordered[i - 1], ordered[i]);
            var stored = ranked.Where(g => g.End > ordered[i - 1].At && g.End <= ordered[i].At).ToList();
            spans.Add((ordered[i - 1], ordered[i], games, wins, stored));
        }

        // Usual gain and loss: from changes that were one game (oldest first, so the latest count most).
        // A tier drop's change isn't the game's LP, so it doesn't count.
        var typical = Typical(spans.Where(s => s.Games == 1 && !IsTierDrop(s.From, s.To)).Select(s => (s.To.Ladder - s.From.Ladder, s.Wins == 1)));
        double typicalGain = typical.Gain, typicalLoss = typical.Loss;

        var points = new List<LpPoint>();
        var perGame = new List<GameLp>();
        if (ordered.Count > 0) points.Add(new LpPoint(ordered[0].At, ordered[0].Ladder, false));
        foreach (var span in spans)
        {
            var delta = span.To.Ladder - span.From.Ladder;
            var tierDrop = IsTierDrop(span.From, span.To);
            var exact = span.Games == 1 && span.Stored.Count == 1 && !tierDrop;
            if (span.Games == 1 && span.Stored.Count == 1 && tierDrop)
            {
                // One game that dropped a tier: it cost more than the LP left (at least the usual loss); Riot then placed
                // the player at 25, 50 or 75 LP.
                var g = span.Stored[0];
                var change = g.Win ? (int)Math.Round(typicalGain) : -Math.Max((int)Math.Round(typicalLoss), span.From.Lp + 1);
                perGame.Add(new GameLp(g.Match.Id, change, true, g.Win, g.End, TierDrop: true));
            }
            else if (span.Games > 1)
            {
                var losses2 = span.Games - span.Wins;
                // Shares: typical gain and loss moved by the same amount so wins and losses add up to the change.
                var shift = (delta - span.Wins * typicalGain + losses2 * typicalLoss) / span.Games;
                double gain = typicalGain + shift, loss = typicalLoss - shift;
                var even = gain < 1 || loss < 1; // a change that doesn't fit wins up and losses down (decay, an adjustment)
                // Far off the usual: something Riot doesn't report changed some of them.
                var unusual = !tierDrop && IsUnusual(delta, span.Games, span.Wins, typical);
                // The games in order: the ones on the device when all of them are, else evenly spread wins then losses.
                List<(DateTimeOffset At, bool Win, string? Id)> games = span.Stored.Count == span.Games
                    ? [.. span.Stored.Select(g => (g.End, g.Win, (string?)g.Match.Id))]
                    : [.. Enumerable.Range(0, span.Games).Select(k => (span.From.At + (span.To.At - span.From.At) * (k + 1) / (span.Games + 1), k < span.Wins, (string?)null))];
                var running = span.From.Ladder;
                double exactTotal = 0;
                for (var k = 0; k < games.Count; k++)
                {
                    exactTotal += even ? (double)delta / span.Games : games[k].Win ? gain : -loss;
                    // Rounded so the shares add up to the change exactly.
                    var next = k == games.Count - 1 ? span.To.Ladder : span.From.Ladder + (int)Math.Round(exactTotal);
                    // After a tier drop the shares aren't the games' LP: each game gets the usual gain or loss instead
                    // (the chart still follows the shares, to end at the real rank).
                    var share = tierDrop ? (games[k].Win ? (int)Math.Round(typicalGain) : -(int)Math.Round(typicalLoss)) : next - running;
                    if (games[k].Id is { } id) perGame.Add(new GameLp(id, share, true, games[k].Win, games[k].At, unusual, tierDrop));
                    if (k < games.Count - 1) points.Add(new LpPoint(games[k].At, next, true, games[k].Id, games[k].Win, unusual));
                    running = next;
                }
            }
            else if (exact)
            {
                var g = span.Stored[0];
                perGame.Add(new GameLp(g.Match.Id, delta, false, g.Win, g.End, IsUnusual(delta, 1, g.Win ? 1 : 0, typical)));
            }
            points.Add(new LpPoint(span.To.At, span.To.Ladder, false));
        }
        return (points, perGame, typical);
    }
}
