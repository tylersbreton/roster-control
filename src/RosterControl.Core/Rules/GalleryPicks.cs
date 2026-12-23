using System.Globalization;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>
/// Gallery picks for your rosters: once a week (from Monday), the most-copied new gallery builds for champions in your
/// rosters. Worked out on the device from the week's list everyone gets (<see cref="IBuildGallery.WeekAsync"/>), so
/// nothing about your rosters leaves it. Picked by copies only: the gallery knows nothing about how the builds do.
/// </summary>
public static class GalleryPicks
{
    /// <summary>How many builds a week's picks hold at most.</summary>
    public const int Max = 3;

    /// <summary>
    /// A champion in a roster group: <paramref name="Role"/> is the group's role, or null for a group without one.
    /// </summary>
    public readonly record struct Spot(string Champion, Position? Role);

    /// <summary>Every champion placed in the given groups, with its group's role.</summary>
    public static IReadOnlyList<Spot> SpotsOf(IEnumerable<RosterGroup> groups) =>
        groups.SelectMany(g => g.Entries.Select(e => new Spot(e.ChampionId, g.Role))).Distinct().ToList();

    /// <summary>
    /// A build is for your rosters when its champion is in a group for the build's role: a group without a role, or a
    /// build for any role, matches every role. Your own published builds and ones you copied are skipped. Most copied
    /// first (then newest), one build per champion, at most <see cref="Max"/>.
    /// </summary>
    public static IReadOnlyList<GalleryBuild> Choose(IEnumerable<GalleryBuild> week, IReadOnlyCollection<Spot> spots, IReadOnlySet<string> skip, int max = Max)
    {
        bool Matches(GalleryBuild b) => spots.Any(s => string.Equals(s.Champion, b.Champion, StringComparison.Ordinal) && (s.Role is null || b.Role is null || s.Role == b.Role));
        return week.Where(b => !b.Hidden && b.Copies > 0 && !skip.Contains(b.Id) && Matches(b))
            .OrderByDescending(b => b.Copies).ThenByDescending(b => b.CreatedAt).ThenBy(b => b.Id, StringComparer.Ordinal)
            .DistinctBy(b => b.Champion)
            .Take(max)
            .ToList();
    }

    /// <summary>The week a local time falls in, named by its Monday ("2026-12-21"): picks are worked out once per week.</summary>
    public static string WeekOf(DateTime local)
    {
        var monday = local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7));
        return monday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
