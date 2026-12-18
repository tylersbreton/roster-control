using System.Globalization;
using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>A spell's cooldown and cost per rank, from the game files.</summary>
public sealed record SpellBasics(IReadOnlyList<double> Cooldown, IReadOnlyList<double> Cost);

/// <summary>What a champion's game files say on one patch: base stats, ability numbers, cooldowns and costs.</summary>
/// <param name="Stats">By <see cref="PatchChangeKinds.StatKeys"/>.</param>
/// <param name="Values">Ability numbers per slot (P, Q, W, E, R).</param>
/// <param name="Basics">Cooldowns and costs per slot (Q, W, E, R).</param>
public sealed record ChampionSnapshot(
    IReadOnlyDictionary<string, double> Stats,
    IReadOnlyDictionary<char, IReadOnlyList<AbilityValue>> Values,
    IReadOnlyDictionary<char, SpellBasics> Basics);

/// <summary>
/// Compares a champion's numbers on two patches: every base stat, cooldown, cost and ability number that changed, and
/// whether each change helps or hurts. Higher is better except for cooldowns, costs and numbers named like them (cast
/// times, delays, self damage); a change that goes both ways (more damage at rank 1, less at rank 5) is "adjusted".
/// </summary>
public static class PatchDiff
{
    private static readonly char[] Slots = ['P', 'Q', 'W', 'E', 'R'];

    /// <summary>Ability numbers whose label has one of these are better lower.</summary>
    private static readonly string[] LowerIsBetter = ["cooldown", "cost", "cast time", "delay", "recharge", "self damage", "self-damage", "wind up", "windup"];

    /// <summary>...unless the label says it takes them away ("Cooldown reduction", "Mana refund"): those are better higher.</summary>
    private static readonly string[] Reduces = ["reduction", "reduced", "refund", "restore"];

    public static ChampionPatchChange? Compare(string champion, ChampionSnapshot before, ChampionSnapshot after)
    {
        var lines = new List<PatchChangeLine>();

        foreach (var key in PatchChangeKinds.StatKeys)
        {
            var had = before.Stats.TryGetValue(key, out var from);
            var has = after.Stats.TryGetValue(key, out var to);
            if (!had || !has || Same(from, to, 3)) continue;
            lines.Add(new PatchChangeLine("", PatchChangeKinds.Stat, key, null, null, [from], [to], to > from ? ChangeDirection.Buff : ChangeDirection.Nerf));
        }

        foreach (var slot in Slots)
        {
            var s = slot.ToString();
            if (before.Basics.TryGetValue(slot, out var b) && after.Basics.TryGetValue(slot, out var a))
            {
                if (SeriesLine(s, PatchChangeKinds.Cooldown, b.Cooldown, a.Cooldown) is { } cooldown) lines.Add(cooldown);
                if (SeriesLine(s, PatchChangeKinds.Cost, b.Cost, a.Cost) is { } cost) lines.Add(cost);
            }
            var old = before.Values.GetValueOrDefault(slot) ?? [];
            var now = after.Values.GetValueOrDefault(slot) ?? [];
            var removed = old.Where(o => !now.Any(n => n.Label == o.Label)).ToList();
            var added = now.Where(n => !old.Any(o => o.Label == n.Label)).ToList();
            foreach (var n in now)
            {
                if (old.FirstOrDefault(o => o.Label == n.Label) is not { } o)
                {
                    // Renamed in the files but the same number: not a change.
                    if (removed.Any(r => r.Text == n.Text)) continue;
                    lines.Add(new PatchChangeLine(s, PatchChangeKinds.Value, n.Label, null, n.Text, null, null, ChangeDirection.Adjusted));
                    continue;
                }
                if (o.Text == n.Text) continue;
                lines.Add(new PatchChangeLine(s, PatchChangeKinds.Value, n.Label, o.Text, n.Text, null, null, Direction(o.Formula, n.Formula, IsLowerBetter(n.Label))));
            }
            foreach (var o in removed)
            {
                if (added.Any(x => x.Text == o.Text)) continue;
                lines.Add(new PatchChangeLine(s, PatchChangeKinds.Value, o.Label, o.Text, null, null, null, ChangeDirection.Adjusted));
            }
        }

        if (lines.Count == 0) return null;
        var overall = lines.All(l => l.Direction == ChangeDirection.Buff) ? ChangeDirection.Buff
            : lines.All(l => l.Direction == ChangeDirection.Nerf) ? ChangeDirection.Nerf
            : ChangeDirection.Adjusted;
        return new ChampionPatchChange(champion, overall, lines);
    }

    internal static bool IsLowerBetter(string label) =>
        LowerIsBetter.Any(word => label.Contains(word, StringComparison.OrdinalIgnoreCase))
        && !Reduces.Any(word => label.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>A cooldown or cost per rank that changed (lower is better); null when the same or not there on both.</summary>
    private static PatchChangeLine? SeriesLine(string slot, string kind, IReadOnlyList<double> from, IReadOnlyList<double> to)
    {
        if (from.Count == 0 || to.Count == 0) return null;
        if (from.All(v => v == 0) && to.All(v => v == 0)) return null;
        var n = Math.Max(from.Count, to.Count);
        int ups = 0, downs = 0;
        for (var i = 0; i < n; i++)
        {
            var f = from[Math.Min(i, from.Count - 1)];
            var t = to[Math.Min(i, to.Count - 1)];
            if (Same(f, t, 2)) continue;
            if (t > f) ups++;
            else downs++;
        }
        if (ups == 0 && downs == 0) return null;
        var direction = ups > 0 && downs > 0 ? ChangeDirection.Adjusted : downs > 0 ? ChangeDirection.Buff : ChangeDirection.Nerf;
        return new PatchChangeLine(slot, kind, kind, null, null, from, to, direction);
    }

    /// <summary>Which way an ability number moved: by its value per rank, per level and its ratios.</summary>
    internal static ChangeDirection Direction(AbilityFormula? before, AbilityFormula? after, bool lowerIsBetter)
    {
        if (before is null || after is null || before.IsPercent != after.IsPercent) return ChangeDirection.Adjusted;
        int ups = 0, downs = 0;
        void Count(IReadOnlyList<double> a, IReadOnlyList<double> b)
        {
            if (a.Count == 0 || b.Count == 0) return;
            for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
            {
                var x = a[Math.Min(i, a.Count - 1)];
                var y = b[Math.Min(i, b.Count - 1)];
                if (Same(x, y, 4)) continue;
                if (y > x) ups++;
                else downs++;
            }
        }
        Count(before.Base, after.Base);
        if ((before.ByLevel is null) != (after.ByLevel is null)) return ChangeDirection.Adjusted;
        if (before.ByLevel is { } bl && after.ByLevel is { } al) Count(bl, al);
        foreach (var ratio in after.Ratios)
        {
            var old = before.Ratios.FirstOrDefault(r => r.Stat == ratio.Stat && r.Formula == ratio.Formula);
            if (old is null) ups++;
            else Count(old.Coefficient, ratio.Coefficient);
        }
        downs += before.Ratios.Count(r => !after.Ratios.Any(x => x.Stat == r.Stat && x.Formula == r.Formula));
        if (ups > 0 == downs > 0) return ChangeDirection.Adjusted; // both ways, or only the text changed
        var higher = ups > 0;
        return higher != lowerIsBetter ? ChangeDirection.Buff : ChangeDirection.Nerf;
    }

    private static bool Same(double a, double b, int digits) => Math.Round(a, digits) == Math.Round(b, digits);

    /// <summary>"7" when every rank is the same, else "7/6.5/6" (in the given culture).</summary>
    public static string Series(IReadOnlyList<double> values, CultureInfo culture)
    {
        var texts = values.Select(v => Math.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.##", culture)).ToList();
        return texts.Distinct().Count() == 1 ? texts[0] : string.Join("/", texts);
    }
}
