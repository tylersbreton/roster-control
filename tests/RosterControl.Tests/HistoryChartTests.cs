using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>The numbers behind My history's charts: a stat over the games, and LP and games per day.</summary>
public class HistoryChartTests
{
    private const string Me = "me";
    private static readonly DateTimeOffset Day0 = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private static RiotMatch Game(int n, bool win, int cs = 180, int kills = 5, int deaths = 2, int assists = 7, int duration = 1800,
        int queue = RiotQueues.RankedSolo, double share = 0.25, bool stats = true, DateTimeOffset? at = null, bool remake = false) => new(
        RiotMatch.Format, $"NA1_{n}", "na1", queue, 11, "CLASSIC", "16.23.1", "16.23", (at ?? Day0.AddHours(n)).ToUnixTimeMilliseconds(), duration, remake,
        [new RiotTeam(100, win, []), new RiotTeam(200, !win, [])],
        [
            new RiotPlayer(Me, "Me", "NA1", 100, "MIDDLE", 103, win, kills, deaths, assists, 15, cs, 12000, 20000, 15000, 30, [], [], null,
                Stats: stats ? new RiotPlayerStats(DamageShare: share, KillParticipation: 0.5) : null),
        ]);

    private static IReadOnlyList<(RiotMatch, RiotPlayer)> Mine(params RiotMatch[] games) => games.Select(g => (g, g.Player(Me)!)).ToList();

    [Test]
    public void Rates_over_several_games_are_pooled_not_averaged()
    {
        // 300 CS in 30 minutes and 100 in 10: 400 in 40 = 10 a minute (averaging the games' own rates gives the same 10
        // here, so the second pair checks it: 300/30 and 50/10 → 350/40 = 8.75, not (10 + 5) / 2 = 7.5).
        var games = Mine(Game(1, true, cs: 300, duration: 1800), Game(2, false, cs: 50, duration: 600));
        Assert.That(StatTrends.Of(TrendStat.CsPerMinute, games), Is.EqualTo(8.75).Within(1e-9));
        // KDA: (5+7)*2 over 2+0 deaths = 12, not the average of 6 and 12.
        games = Mine(Game(1, true), Game(2, true, deaths: 0));
        Assert.That(StatTrends.Of(TrendStat.Kda, games), Is.EqualTo(12).Within(1e-9));
        Assert.That(StatTrends.Of(TrendStat.WinRate, Mine(Game(1, true), Game(2, false), Game(3, true), Game(4, true))), Is.EqualTo(0.75));
        Assert.That(StatTrends.Of(TrendStat.DamageShare, Mine(Game(1, true, share: 0.2), Game(2, true, share: 0.3))), Is.EqualTo(0.25).Within(1e-9));
        Assert.That(StatTrends.Of(TrendStat.GoldPerMinute, Mine(Game(1, true))), Is.EqualTo(400).Within(1e-9));
        Assert.That(double.IsNaN(StatTrends.Of(TrendStat.Kda, [])), Is.True);
    }

    [Test]
    public void The_line_follows_the_last_ten_games_and_skips_games_without_the_stat()
    {
        var games = Enumerable.Range(1, 15).Select(i => Game(i, win: i > 5)).ToList();
        games.Add(Game(16, true, stats: false));
        games.Add(Game(17, true, remake: true));
        var points = StatTrends.For(Mine([.. games]), TrendStat.WinRate);
        Assert.That(points, Has.Count.EqualTo(16), "the remake has nothing");
        Assert.That(points.Select(p => p.Window), Is.EqualTo(Enumerable.Range(1, 16).Select(i => Math.Min(i, 10))));
        Assert.That(points[0].Rolling, Is.EqualTo(0));
        Assert.That(points[14].Rolling, Is.EqualTo(1), "games 6 to 15 were all won");
        Assert.That(points[9].Rolling, Is.EqualTo(0.5), "games 1 to 10: five won");

        var shares = StatTrends.For(Mine([.. games]), TrendStat.DamageShare);
        Assert.That(shares, Has.Count.EqualTo(15), "game 16 is from before Riot's stats were kept");
    }

    private static RankSnapshot Snap(string tier, string division, int lp, int wins, int losses, DateTimeOffset at) =>
        new(Me, "RANKED_SOLO_5x5", tier, division, lp, wins, losses, at);

    [Test]
    public void LP_per_day_is_counted_on_the_day_the_app_saw_it_and_games_on_the_day_they_were_played()
    {
        var today = new DateOnly(2026, 12, 5);
        var snapshots = new[]
        {
            Snap("GOLD", "II", 40, 10, 10, Day0),                             // Dec 1: history starts
            Snap("GOLD", "II", 60, 11, 10, Day0.AddHours(1)),                 // Dec 1: +20
            Snap("GOLD", "I", 10, 12, 10, Day0.AddHours(2)),                  // Dec 1: +50 (a promotion)
            Snap("GOLD", "II", 85, 12, 11, Day0.AddDays(2)),                  // Dec 3: −25
            Snap("SILVER", "I", 50, 0, 0, Day0.AddDays(3)),                   // Dec 4: a new season, left out
            Snap("SILVER", "I", 70, 1, 0, Day0.AddDays(3).AddHours(1)),       // Dec 4: +20
            Snap("PLATINUM", "IV", 0, 50, 50, Day0.AddDays(1)) with { Queue = "RANKED_FLEX_SR" },
        };
        var history = new RiotHistory(new RiotAccount("na1", Me, "Me", "NA1"),
            [Game(1, true, at: Day0.AddMinutes(30)), Game(2, true, at: Day0.AddMinutes(90)), Game(3, false, at: Day0.AddDays(1).AddHours(3)),
             Game(4, true, at: Day0.AddDays(3).AddMinutes(30)), Game(5, true, queue: RiotQueues.NormalDraft, at: Day0.AddDays(3)),
             Game(6, false, at: Day0.AddDays(3).AddHours(2), remake: true)],
            [], [], null, 0, null);

        var days = RankDays.For(snapshots, history, Me, "RANKED_SOLO_5x5", today, days: 14, zone: TimeZoneInfo.Utc);
        Assert.That(days.Select(d => d.Day.Day), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }), "from the first day with anything");
        Assert.That(days.Select(d => d.Lp), Is.EqualTo(new[] { 70, 0, -25, 20, 0 }));
        Assert.That(days.Select(d => d.Changed), Is.EqualTo(new[] { true, false, true, true, false }));
        Assert.That(days[3].SeasonReset, Is.True);
        Assert.That(days.All(d => d.Tracked), Is.True, "the history started on the first day");
        var later = RankDays.For(snapshots.Skip(3), history, Me, "RANKED_SOLO_5x5", today, days: 14, zone: TimeZoneInfo.Utc);
        Assert.That(later.Select(d => d.Tracked), Is.EqualTo(new[] { false, false, true, true, true }), "LP from Dec 3 on; games from Dec 1");
        Assert.That(days.Select(d => (d.Games, d.Wins)), Is.EqualTo(new[] { (2, 2), (1, 0), (0, 0), (1, 1), (0, 0) }),
            "the Dec 2 loss shows on its own day though its LP came on Dec 3; normals and remakes don't count");

        var lastThree = RankDays.For(snapshots, history, Me, "RANKED_SOLO_5x5", today, days: 3, zone: TimeZoneInfo.Utc);
        Assert.That(lastThree.Select(d => d.Day.Day), Is.EqualTo(new[] { 3, 4, 5 }));
        Assert.That(RankDays.For([], RiotHistory.Empty, Me, "RANKED_SOLO_5x5", today), Has.Count.EqualTo(1), "only today, empty");
    }
}
