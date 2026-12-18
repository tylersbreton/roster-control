using RosterControl.Core.Model;

namespace RosterControl.Core.GameData;

/// <summary>A champion's OP.GG numbers in one role: the last patch's final ones and the new patch's so far.</summary>
public sealed record MetaMove(Position Position, MetaStat Before, MetaStat After)
{
    public double WinChange => After.WinRate - Before.WinRate;

    /// <summary>A drop this big (1.5 points) in a champion of yours is flagged.</summary>
    public const double BigDrop = 0.015;

    /// <summary>Below this many games on the new patch, a drop is noise: shown but never flagged.</summary>
    public const int MinGamesToFlag = 1000;

    public bool IsBigDrop => WinChange <= -BigDrop && After.Games >= MinGamesToFlag;
}

/// <summary>
/// OP.GG's numbers on the previous patch's last day (its final numbers, since OP.GG's figures cover the patch so far)
/// against the newest day of the current patch. Only once the current patch has <see cref="MinDays"/> days: its first
/// day has too few games to compare.
/// </summary>
public sealed class PatchMeta
{
    public const int MinDays = 2;

    private PatchMeta(MetaDay before, MetaDay after, int days)
    {
        Before = before;
        After = after;
        Days = days;
    }

    public MetaDay Before { get; }
    public MetaDay After { get; }

    /// <summary>Days of the current patch so far.</summary>
    public int Days { get; }

    /// <summary>
    /// The comparison for <paramref name="patch"/> against <paramref name="previous"/> ("16.24", "16.23"); null when the
    /// history has no day of the previous patch, or fewer than <see cref="MinDays"/> of the current one.
    /// </summary>
    public static PatchMeta? For(MetaHistory history, string patch, string previous)
    {
        var current = history.Days.Where(d => d.Patch == patch).ToList();
        var before = history.Days.LastOrDefault(d => d.Patch == previous);
        if (before is null || current.Count < MinDays) return null;
        return new PatchMeta(before, current[^1], current.Count);
    }

    /// <summary>How many days of <paramref name="patch"/> the history has (to say when the comparison will be ready).</summary>
    public static int DaysOf(MetaHistory history, string patch) => history.Days.Count(d => d.Patch == patch);

    /// <summary>The champion's move in <paramref name="position"/>; null when either patch has no published numbers for it.</summary>
    public MetaMove? For(string champion, Position position)
    {
        var before = Find(Before, champion, position);
        var after = Find(After, champion, position);
        return before is null || after is null ? null : new MetaMove(position, before, after);
    }

    /// <summary>The role the champion is played in most on the new patch; null when it has none.</summary>
    public Position? MainRole(string champion) => After.Stats
        .Where(s => !s.Estimated && string.Equals(s.Champion, champion, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(s => s.Games)
        .Select(s => (Position?)s.Position)
        .FirstOrDefault();

    private static MetaStat? Find(MetaDay day, string champion, Position position) =>
        day.Stats.FirstOrDefault(s => !s.Estimated && s.Position == position && string.Equals(s.Champion, champion, StringComparison.OrdinalIgnoreCase));
}
