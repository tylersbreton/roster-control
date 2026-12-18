namespace RosterControl.Core.Rules;

/// <summary>
/// One minute of the average lead over the lane opponent: in the games won and in the games lost, and how many games of
/// each got that far (NaN when fewer than <see cref="LeadCurves.MinGames"/>).
/// </summary>
public sealed record LeadMinute(int Minute, double Wins, int WinGames, double Losses, int LossGames);

/// <summary>A lead minute by minute, averaged over many games, wins apart from losses (Insights → Roles).</summary>
public static class LeadCurves
{
    /// <summary>Games a side needs at a minute for its average to be drawn.</summary>
    public const int MinGames = 3;

    /// <summary>Each minute from 0 to <paramref name="lastMinute"/> that either side has enough games for.</summary>
    public static IReadOnlyList<LeadMinute> Average(IEnumerable<(bool Win, IReadOnlyList<(int T, int Lead)> Lead)> games, int lastMinute = 30)
    {
        var wins = new List<int>[lastMinute + 1];
        var losses = new List<int>[lastMinute + 1];
        for (var m = 0; m <= lastMinute; m++) (wins[m], losses[m]) = ([], []);
        foreach (var (win, lead) in games)
            foreach (var (t, value) in lead)
            {
                var minute = (int)Math.Round(t / 60.0);
                if (minute < 0 || minute > lastMinute || Math.Abs(t - minute * 60) > 30) continue;
                (win ? wins : losses)[minute].Add(value);
            }
        var minutes = new List<LeadMinute>();
        for (var m = 0; m <= lastMinute; m++)
        {
            double Avg(List<int> v) => v.Count >= MinGames ? v.Average() : double.NaN;
            if (wins[m].Count < MinGames && losses[m].Count < MinGames) continue;
            minutes.Add(new LeadMinute(m, Avg(wins[m]), wins[m].Count, Avg(losses[m]), losses[m].Count));
        }
        return minutes;
    }
}
