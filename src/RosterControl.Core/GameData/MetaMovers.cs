using RosterControl.Core.Model;

namespace RosterControl.Core.GameData;

/// <summary>A champion's rate on each day of the current patch, and how far it moved.</summary>
/// <param name="Values">Oldest first, one per day the champion has numbers (the patch's days only).</param>
public sealed record MetaMover(string Champion, Position Position, IReadOnlyList<(DateOnly Day, double Value)> Values, int Games)
{
    public double From => Values[0].Value;
    public double To => Values[^1].Value;
    public double Change => To - From;
    public DateOnly Since => Values[0].Day;
}

/// <summary>The champions that rose and fell most since the current patch's first day.</summary>
public sealed record MetaMoverList(string? Patch, DateOnly? Since, IReadOnlyList<MetaMover> Risers, IReadOnlyList<MetaMover> Fallers)
{
    public static readonly MetaMoverList Empty = new(null, null, [], []);
}

/// <summary>
/// Biggest movers in OP.GG's win or pick rate over the current patch. OP.GG's numbers cover the patch so far, so a day's
/// number is the patch's to date: the first day of the patch is compared with the newest. Champions with few games move
/// on noise, so a champion needs <paramref name="minGames"/> on the newest day, and its first day is the first one it had
/// at least a tenth of that (the patch's first days have few games).
/// </summary>
public static class MetaMovers
{
    /// <summary>Win rate or pick rate (ban rates move with the meta's talk, not with play).</summary>
    public static MetaMoverList For(MetaHistory history, Func<MetaStat, double?> value, Func<string, Position?> roleFor,
        int minGames = 2000, int count = 5)
    {
        if (history.Days.Count == 0) return MetaMoverList.Empty;
        var newest = history.Days[^1];
        // The current patch's days: the newest run of days with the newest day's patch.
        var days = new List<MetaDay>();
        for (var i = history.Days.Count - 1; i >= 0 && history.Days[i].Patch == newest.Patch; i--) days.Insert(0, history.Days[i]);
        if (days.Count < 2) return new MetaMoverList(newest.Patch, days[0].Day, [], []);

        var movers = new List<MetaMover>();
        foreach (var stat in newest.Stats)
        {
            if (stat.Estimated || stat.Games < minGames || roleFor(stat.Champion) != stat.Position || value(stat) is null) continue;
            var values = new List<(DateOnly, double)>();
            foreach (var day in days)
            {
                var s = day.Stats.FirstOrDefault(x => x.Position == stat.Position && !x.Estimated && string.Equals(x.Champion, stat.Champion, StringComparison.OrdinalIgnoreCase));
                if (s is null || value(s) is not { } v || (values.Count == 0 && s.Games < minGames / 10)) continue;
                values.Add((day.Day, v));
            }
            if (values.Count >= 2) movers.Add(new MetaMover(stat.Champion, stat.Position, values, stat.Games));
        }
        return new MetaMoverList(newest.Patch, days[0].Day,
            movers.Where(m => m.Change > 0).OrderByDescending(m => m.Change).Take(count).ToList(),
            movers.Where(m => m.Change < 0).OrderBy(m => m.Change).Take(count).ToList());
    }
}
