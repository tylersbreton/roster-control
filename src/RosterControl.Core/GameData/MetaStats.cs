using RosterControl.Core.Model;

namespace RosterControl.Core.GameData;

/// <summary>OP.GG ranked numbers for one champion in one role on one day (Emerald+, the patch so far).</summary>
/// <param name="Estimated">
/// A role OP.GG publishes no stats for (too few games): <see cref="Games"/> and <see cref="WinRate"/> are the champion's
/// record against the opponents OP.GG lists for the role, and the rates and role share are unknown (null).
/// </param>
public sealed record MetaStat(string Champion, Position Position, int Games, double WinRate, double? PickRate, double? BanRate, double? RoleRate,
    bool Estimated = false);

/// <summary>A lane matchup OP.GG lists for a champion: <see cref="Wins"/> are the champion's wins against <see cref="Opponent"/>.</summary>
public sealed record MetaMatchup(string Champion, Position Position, string Opponent, int Games, int Wins)
{
    public double WinRate => Games > 0 ? (double)Wins / Games : double.NaN;
}

/// <summary>Every champion's numbers for one day (a New York date; the nightly job runs at midnight Eastern).</summary>
public sealed record MetaDay(DateOnly Day, string? Patch, DateTimeOffset UpdatedAt, IReadOnlyList<MetaStat> Stats, IReadOnlyList<MetaMatchup> Matchups);

/// <param name="Days">Oldest first; at most the last <see cref="MetaHistory.MaxDays"/> days.</param>
/// <param name="Error">Why fresh data couldn't be fetched (the cached days are still returned), or null.</param>
public sealed record MetaHistory(IReadOnlyList<MetaDay> Days, string? Error)
{
    public const int MaxDays = 30;
    public static readonly MetaHistory Empty = new([], null);
}
