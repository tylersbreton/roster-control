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

/// <summary>A champion's record against one opponent in a role: OP.GG's number from either champion's list.</summary>
public sealed record MetaVersus(double WinRate, int Games);

/// <summary>
/// The newest day's OP.GG numbers, indexed for lookups by champion, role and opponent (Counter Picks, bans, the roster's
/// win-rate badges, sorting by win rate). Champion ids are Data Dragon ids, compared without case.
/// </summary>
public sealed class MetaIndex
{
    /// <summary>A matchup at or above this counts as good when you have no note for it.</summary>
    public const double Good = 0.52;

    /// <summary>A matchup at or below this counts as weak when you have no note for it.</summary>
    public const double Weak = 0.48;

    /// <summary>The newest day is older than this (days) when the nightly collection seems to have stopped.</summary>
    public const int StaleAfterDays = 2;

    private readonly Dictionary<(string, Position), MetaStat> _stats = [];
    private readonly Dictionary<(string, Position, string), MetaMatchup> _matchups = [];
    private readonly Dictionary<(string, Position), List<MetaMatchup>> _lists = [];
    private readonly Dictionary<string, Position> _main = [];
    private readonly Dictionary<Position, List<MetaStat>> _byRole = [];

    public MetaIndex(MetaDay day)
    {
        Day = day;
        foreach (var s in day.Stats) _stats[(Key(s.Champion), s.Position)] = s;
        foreach (var m in day.Matchups)
        {
            _matchups[(Key(m.Champion), m.Position, Key(m.Opponent))] = m;
            if (!_lists.TryGetValue((Key(m.Champion), m.Position), out var list)) _lists[(Key(m.Champion), m.Position)] = list = [];
            list.Add(m);
        }
        foreach (var g in day.Stats.GroupBy(s => Key(s.Champion)))
            _main[g.Key] = g.OrderBy(s => s.Estimated).ThenByDescending(s => s.Games).First().Position;
        foreach (var g in day.Stats.Where(s => !s.Estimated).GroupBy(s => s.Position))
            _byRole[g.Key] = g.OrderByDescending(s => s.PickRate ?? 0).ThenByDescending(s => s.Games).ToList();
    }

    /// <summary>The newest day of <paramref name="history"/>, or null when there is none.</summary>
    public static MetaIndex? Latest(MetaHistory history) => history.Days.Count > 0 ? new MetaIndex(history.Days[^1]) : null;

    public MetaDay Day { get; }

    public static string Key(string champion) => champion.ToLowerInvariant();

    /// <summary>The champion's numbers in a role (published, or estimated from its matchups).</summary>
    public MetaStat? Stat(string champion, Position position) => _stats.GetValueOrDefault((Key(champion), position));

    /// <summary>The role the champion is played in most (published roles before estimated ones).</summary>
    public Position? MainRole(string champion) => _main.TryGetValue(Key(champion), out var p) ? p : null;

    /// <summary>The role to look numbers up in: <paramref name="role"/>, or the champion's main role when there is none.</summary>
    public Position? RoleFor(string champion, Position? role) => role ?? MainRole(champion);

    /// <summary>Champions with published numbers in a role, most picked first (who you'll meet there).</summary>
    public IReadOnlyList<MetaStat> Published(Position position) => _byRole.GetValueOrDefault(position) ?? [];

    /// <summary>Every champion with numbers, each once.</summary>
    public IEnumerable<string> Champions => Day.Stats.Select(s => s.Champion).DistinctBy(Key);

    /// <summary>The opponents OP.GG lists for the champion in a role.</summary>
    public IReadOnlyList<MetaMatchup> Matchups(string champion, Position position) => _lists.GetValueOrDefault((Key(champion), position)) ?? [];

    /// <summary>
    /// The champion's win rate against <paramref name="opponent"/> in a role: from the champion's own list, or else the
    /// opponent's list turned around (its losses are the champion's wins).
    /// </summary>
    public MetaVersus? Versus(string champion, Position position, string opponent)
    {
        if (_matchups.TryGetValue((Key(champion), position, Key(opponent)), out var m) && m.Games > 0)
            return new MetaVersus(m.WinRate, m.Games);
        if (_matchups.TryGetValue((Key(opponent), position, Key(champion)), out var t) && t.Games > 0)
            return new MetaVersus(1 - t.WinRate, t.Games);
        return null;
    }

    /// <summary>True when the newest day is more than <see cref="StaleAfterDays"/> days before today in New York.</summary>
    public bool IsStale(DateTimeOffset now) => MetaClock.NewYorkDate(now).DayNumber - Day.Day.DayNumber > StaleAfterDays;
}

/// <summary>The nightly job's calendar: days are New York dates (it runs at midnight Eastern).</summary>
public static class MetaClock
{
    private static readonly TimeZoneInfo NewYork = FindNewYork();

    /// <summary>Today's date in New York.</summary>
    public static DateOnly NewYorkDate(DateTimeOffset utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, NewYork).DateTime);

    private static TimeZoneInfo FindNewYork()
    {
        foreach (var id in new[] { "America/New_York", "Eastern Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("Eastern", TimeSpan.FromHours(-5), "Eastern", "Eastern");
    }
}
