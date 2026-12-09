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
