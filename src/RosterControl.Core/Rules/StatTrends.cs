using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>A stat that can be followed over a player's games (Insights' trend, the champion page's "Your games").</summary>
public enum TrendStat
{
    WinRate,
    CsPerMinute,
    Kda,
    VisionPerMinute,
    DamageShare,
    KillParticipation,
    GoldPerMinute,
}

/// <summary>
/// One game on a stat's trend: the game's own value, and the stat over the last <see cref="Window"/> games up to it
/// (fewer at the start), which is what the chart draws: a single game says little.
/// </summary>
public sealed record StatTrendPoint(RiotMatch Match, RiotPlayer Me, double Value, double Rolling, int Window);

/// <summary>
/// A stat over a player's games. Rates over several games are pooled, not averaged game by game: CS a minute is all the
/// CS over all the minutes, KDA all the kills and assists over all the deaths, so a short game or a deathless one
/// doesn't count for more than it should. Damage share and kill participation (Riot's, per game) are averaged.
/// </summary>
public static class StatTrends
{
    /// <summary>Games the line is smoothed over.</summary>
    public const int Window = 10;

    /// <summary>Whether a game has the stat: the share stats need format 2's stats, and remakes have nothing.</summary>
    public static bool Has(TrendStat stat, RiotMatch match, RiotPlayer me) => !match.Remake && match.Duration > 0 && stat switch
    {
        TrendStat.DamageShare or TrendStat.KillParticipation => me.Stats is not null,
        _ => true,
    };

    /// <summary>The stat in one game.</summary>
    public static double Value(TrendStat stat, RiotMatch match, RiotPlayer me) => Of(stat, [(match, me)]);

    /// <summary>The stat over several games (pooled, see the class); NaN with none.</summary>
    public static double Of(TrendStat stat, IReadOnlyCollection<(RiotMatch Match, RiotPlayer Me)> games)
    {
        var have = games.Where(g => Has(stat, g.Match, g.Me)).ToList();
        if (have.Count == 0) return double.NaN;
        var minutes = have.Sum(g => g.Match.Duration / 60.0);
        return stat switch
        {
            TrendStat.WinRate => (double)have.Count(g => g.Me.Win) / have.Count,
            TrendStat.CsPerMinute => have.Sum(g => g.Me.Cs) / minutes,
            TrendStat.Kda => (double)have.Sum(g => g.Me.Kills + g.Me.Assists) / Math.Max(1, have.Sum(g => g.Me.Deaths)),
            TrendStat.VisionPerMinute => have.Sum(g => g.Me.Vision) / minutes,
            TrendStat.GoldPerMinute => have.Sum(g => g.Me.Gold) / minutes,
            TrendStat.DamageShare => have.Average(g => g.Me.Stats!.DamageShare),
            TrendStat.KillParticipation => have.Average(g => g.Me.Stats!.KillParticipation),
            _ => double.NaN,
        };
    }

    /// <summary>
    /// Each game (oldest first) with the stat over the last <paramref name="window"/> games up to and including it. Games
    /// without the stat are left out.
    /// </summary>
    public static IReadOnlyList<StatTrendPoint> For(IEnumerable<(RiotMatch Match, RiotPlayer Me)> games, TrendStat stat, int window = Window)
    {
        var have = games.Where(g => Has(stat, g.Match, g.Me)).OrderBy(g => g.Match.Start).ToList();
        var points = new List<StatTrendPoint>(have.Count);
        for (var i = 0; i < have.Count; i++)
        {
            var from = Math.Max(0, i - window + 1);
            var span = have.GetRange(from, i - from + 1);
            points.Add(new StatTrendPoint(have[i].Match, have[i].Me, Value(stat, have[i].Match, have[i].Me), Of(stat, span), span.Count));
        }
        return points;
    }
}
