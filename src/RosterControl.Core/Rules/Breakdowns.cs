using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>A whole that splits into parts, in a fixed order per kind.</summary>
public enum BreakdownKind
{
    /// <summary>Damage to champions: physical, magic, true.</summary>
    Damage,
    /// <summary>Damage coming at you: taken, mitigated.</summary>
    Defence,
    /// <summary>CS: lane minions, jungle monsters.</summary>
    Cs,
    /// <summary>Healing (yourself and allies), shields on allies.</summary>
    Sustain,
}

/// <summary>One breakdown: its parts' totals, in the kind's order.</summary>
public sealed record Breakdown(BreakdownKind Kind, IReadOnlyList<long> Parts)
{
    public long Total => Parts.Sum();
}

/// <summary>How your damage, damage taken, CS and healing split, over one game or many (Riot's end-of-game totals).</summary>
public static class Breakdowns
{
    /// <summary>The breakdowns with two parts or more in them, summed over the games that have the detailed stats.</summary>
    public static IReadOnlyList<Breakdown> Of(IEnumerable<RiotPlayer> games)
    {
        var sums = new long[4][];
        sums[0] = new long[3];
        sums[1] = new long[2];
        sums[2] = new long[2];
        sums[3] = new long[2];
        foreach (var p in games)
        {
            if (p.Stats is not { } s) continue;
            sums[0][0] += s.Physical;
            sums[0][1] += s.Magic;
            sums[0][2] += s.TrueDamage;
            sums[1][0] += p.Taken;
            sums[1][1] += s.Mitigated;
            sums[2][0] += s.LaneCs;
            sums[2][1] += s.JungleCs;
            sums[3][0] += s.Heal;
            sums[3][1] += s.Shield;
        }
        // A whole in one part says nothing about a split: left out.
        return Enum.GetValues<BreakdownKind>().Select(k => new Breakdown(k, sums[(int)k])).Where(b => b.Parts.Count(p => p > 0) >= 2).ToList();
    }
}
