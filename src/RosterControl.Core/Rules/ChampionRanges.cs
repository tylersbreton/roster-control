using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>What a champion's range is of.</summary>
public enum RangeStat { WinRate, Kda, GoldLeadAt15 }

/// <summary>
/// A champion's figure over the player's games and the range it's likely in (90%): with few games the range is wide, so a
/// 70% win rate in 5 games can be told from one in 50.
/// </summary>
public sealed record ChampionRange(int Champion, int Games, double Value, double Low, double High)
{
    public double Width => High - Low;
}

/// <summary>
/// Ranges for the champions played: the win rate's by Wilson's interval, KDA's by resampling the games (a fixed seed, so
/// the same games give the same range), the gold lead at 15's from its spread. 90%: the figure over many more games would
/// land inside nine times in ten.
/// </summary>
public static class ChampionRanges
{
    /// <summary>The normal distribution's 95th percentile: 90% either side.</summary>
    public const double Z = 1.645;

    /// <summary>Resamples for a KDA range.</summary>
    private const int Resamples = 400;

    /// <summary>The win rate's range for wins out of games (Wilson's interval).</summary>
    public static (double Low, double High) Wilson(int wins, int games)
    {
        if (games <= 0) return (0, 1);
        var p = (double)wins / games;
        var z2 = Z * Z;
        var centre = (p + z2 / (2 * games)) / (1 + z2 / games);
        var half = Z * Math.Sqrt(p * (1 - p) / games + z2 / (4.0 * games * games)) / (1 + z2 / games);
        return (Math.Max(0, centre - half), Math.Min(1, centre + half));
    }

    /// <summary>The mean of some values and its range; null with fewer than two.</summary>
    public static (double Mean, double Low, double High)? Mean(IReadOnlyList<double> values)
    {
        if (values.Count < 2) return null;
        var mean = values.Average();
        var sd = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1));
        var half = Z * sd / Math.Sqrt(values.Count);
        return (mean, mean - half, mean + half);
    }

    /// <summary>
    /// KDA ((kills + assists) / deaths, deaths at least 1) over games and its range, by resampling the games; null with
    /// fewer than two.
    /// </summary>
    public static (double Kda, double Low, double High)? Kda(IReadOnlyList<(int Takedowns, int Deaths)> games, int seed)
    {
        if (games.Count < 2) return null;
        static double Of(IEnumerable<(int Takedowns, int Deaths)> g)
        {
            var list = g as IReadOnlyCollection<(int Takedowns, int Deaths)> ?? g.ToList();
            return (double)list.Sum(x => x.Takedowns) / Math.Max(1, list.Sum(x => x.Deaths));
        }
        var random = new Random(seed);
        var values = new double[Resamples];
        var pick = new (int, int)[games.Count];
        for (var r = 0; r < Resamples; r++)
        {
            for (var i = 0; i < pick.Length; i++) pick[i] = games[random.Next(games.Count)];
            values[r] = Of(pick);
        }
        Array.Sort(values);
        return (Of(games), values[(int)(Resamples * 0.05)], values[(int)(Resamples * 0.95) - 1]);
    }

    /// <summary>Win rate ranges, most played first, for champions with at least <paramref name="minGames"/> games.</summary>
    public static IReadOnlyList<ChampionRange> WinRates(IEnumerable<(RiotMatch Match, RiotPlayer Me)> games, int minGames = 2) =>
        games.GroupBy(g => g.Me.Champion).Where(g => g.Count() >= minGames).Select(g =>
        {
            var n = g.Count();
            var wins = g.Count(x => x.Me.Win);
            var (low, high) = Wilson(wins, n);
            return new ChampionRange(g.Key, n, (double)wins / n, low, high);
        }).OrderByDescending(r => r.Games).ThenBy(r => r.Champion).ToList();

    /// <summary>KDA ranges, most played first.</summary>
    public static IReadOnlyList<ChampionRange> Kdas(IEnumerable<(RiotMatch Match, RiotPlayer Me)> games, int minGames = 2) =>
        games.GroupBy(g => g.Me.Champion).Where(g => g.Count() >= minGames)
            .Select(g => (g.Key, Range: Kda(g.Select(x => (x.Me.Kills + x.Me.Assists, x.Me.Deaths)).ToList(), g.Key), Games: g.Count()))
            .Where(x => x.Range is not null)
            .Select(x => new ChampionRange(x.Key, x.Games, x.Range!.Value.Kda, x.Range.Value.Low, x.Range.Value.High))
            .OrderByDescending(r => r.Games).ThenBy(r => r.Champion).ToList();

    /// <summary>Gold lead at 15 ranges (games that got there with a lane opponent), most played first.</summary>
    public static IReadOnlyList<ChampionRange> GoldLeads(IEnumerable<LaneReport> reports, int minGames = 2) =>
        reports.Where(r => r.At(15)?.GoldLead is not null).GroupBy(r => r.Match.Players[r.Me].Champion)
            .Select(g => (g.Key, Range: Mean(g.Select(r => (double)r.At(15)!.GoldLead!.Value).ToList()), Games: g.Count()))
            .Where(x => x.Games >= minGames && x.Range is not null)
            .Select(x => new ChampionRange(x.Key, x.Games, x.Range!.Value.Mean, x.Range.Value.Low, x.Range.Value.High))
            .OrderByDescending(r => r.Games).ThenBy(r => r.Champion).ToList();
}
