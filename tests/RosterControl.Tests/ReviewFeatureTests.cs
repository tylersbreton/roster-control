using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>Key moments in a game, objective control, and the weekly review.</summary>
public class ReviewFeatureTests
{
    private static readonly string[] Roles = ["TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY"];

    /// <summary>Ten players, blue (0-4, the player is 2, mid) then red (5-9); blue wins unless <paramref name="win"/> says otherwise.</summary>
    private static RiotMatch Game(string id = "NA1_1", long start = 1_796_000_000_000, bool win = true, int queue = RiotQueues.RankedSolo,
        IReadOnlyDictionary<string, RiotObjective>? blue = null, IReadOnlyDictionary<string, RiotObjective>? red = null, int champion = 1002,
        int cs = 150, int deaths = 1)
    {
        var players = Enumerable.Range(0, 10).Select(i =>
            new RiotPlayer(i == 2 ? "me" : $"p{i}", $"P{i}", "NA1", i < 5 ? 100 : 200, Roles[i % 5], i == 2 ? champion : 1000 + i, (i < 5) == win,
                1, i == 2 ? deaths : 1, 1, 12, i == 2 ? cs : 150, 9_000, 10_000, 15000, 20, [], [], null)).ToList();
        return new RiotMatch(RiotMatch.Format, id, "na1", queue, 11, "CLASSIC", "16.23.1", "16.23", start, 1800, false,
            [new RiotTeam(100, win, [], blue), new RiotTeam(200, !win, [], red)], players);
    }

    /// <summary>A frame a minute to 30; blue's gold is <paramref name="blueGold"/> at each minute (red earns 400 a minute each).</summary>
    private static RiotTimeline Timeline(Func<int, int>? blueGold = null, params RiotTimelineEvent[] events)
    {
        var frames = Enumerable.Range(0, 31).Select(m => new RiotTimelineFrame(m * 60, Enumerable.Range(0, 10).Select(i =>
            (IReadOnlyList<int>)[i < 5 && blueGold is not null ? blueGold(m) / 5 : 500 + m * 400, m * 8, m * 400, 1 + m / 2, 7000, 7000, 0, 0]).ToList())).ToList();
        return new RiotTimeline(5, "NA1_1", frames, events);
    }

    private static IReadOnlyDictionary<string, RiotObjective> Objectives(params (string Name, bool First, int Kills)[] list) =>
        list.ToDictionary(o => o.Name, o => new RiotObjective(o.First, o.Kills));

    [Test]
    public void Key_moments_find_first_blood_multikills_shutdowns_fights_and_objectives()
    {
        var events = new List<RiotTimelineEvent>
        {
            new(100, "kill", P: 7, Victim: 2, Assists: []),                       // first blood, theirs, on you
            // Their mid (7) on a streak of three, then you shut them down.
            new(200, "kill", P: 7, Victim: 0, Assists: []), new(300, "kill", P: 7, Victim: 1, Assists: []), new(400, "kill", P: 7, Victim: 3, Assists: []),
            new(500, "kill", P: 2, Victim: 7, Assists: [1]),
            // A fight: your triple kill, 4–1.
            new(1000, "kill", P: 2, Victim: 5, Assists: []), new(1005, "kill", P: 2, Victim: 6, Assists: []), new(1012, "kill", P: 2, Victim: 8, Assists: [0]),
            new(1015, "kill", P: 9, Victim: 4, Assists: []), new(1020, "kill", P: 0, Victim: 9, Assists: []),
            new(700, "monster", P: 1, Team: 100, Monster: "DRAGON", Sub: "FIRE_DRAGON", Assists: [2]),
            new(900, "monster", P: 6, Team: 200, Monster: "DRAGON", Sub: "WATER_DRAGON"),   // not the first: left out
            // You die, and they take Baron 40 seconds later.
            new(1500, "kill", P: 6, Victim: 2, Assists: []),
            new(1540, "monster", P: 6, Team: 200, Monster: "BARON_NASHOR"),
            new(600, "building", Team: 200, Building: "TOWER_BUILDING", Lane: "MID_LANE"),
        };
        var moments = KeyMoments.For(Game(), Timeline(null, [.. events]), 2);

        Assert.That(moments.Select(m => m.T), Is.Ordered);
        Assert.That(moments.Count, Is.LessThanOrEqualTo(KeyMoments.Max));
        var blood = moments.Single(m => m.Kind == MomentKind.FirstBlood);
        Assert.That((blood.T, blood.Ours, blood.You), Is.EqualTo((100, false, true)));
        // Theirs: four kills (first blood too) ended by you; yours: four, ended at 25:00.
        var shutdowns = moments.Where(m => m.Kind == MomentKind.Shutdown).ToList();
        Assert.That(shutdowns.Select(m => (m.T, m.Ours, m.Count, m.Player)), Is.EqualTo(new[] { (500, true, 4, 7), (1500, false, 4, 6) }));
        var triple = moments.Single(m => m.Kind == MomentKind.Multikill);
        Assert.That((triple.T, triple.Count), Is.EqualTo((1000, 3)));
        var fight = moments.Single(m => m.Kind == MomentKind.Teamfight);
        Assert.That((fight.OurKills, fight.TheirKills, fight.Ours, fight.You, fight.Until), Is.EqualTo((4, 1, true, true, 1020)));
        var objectives = moments.Where(m => m.Kind == MomentKind.Objective).ToList();
        Assert.That(objectives.Select(o => (o.Monster, o.Ours, o.You)), Is.EqualTo(new[] { ("DRAGON", true, true), ("BARON_NASHOR", false, false) }));
        Assert.That(objectives[1].Strong, Is.True);
        var death = moments.Single(m => m.Kind == MomentKind.DeathBeforeObjective);
        Assert.That((death.T, death.Monster, death.Until), Is.EqualTo((1500, "BARON_NASHOR", 1540)));
        var tower = moments.Single(m => m.Kind == MomentKind.FirstTower);
        Assert.That(tower.Ours, Is.True);
    }

    [Test]
    public void The_game_timeline_has_your_kills_deaths_objectives_items_and_ultimate_levels()
    {
        var events = new RiotTimelineEvent[]
        {
            new(100, "kill", P: 2, Victim: 7, Assists: []),
            new(200, "kill", P: 0, Victim: 8, Assists: [2]),
            new(300, "kill", P: 7, Victim: 2, Assists: []),
            new(400, "kill", P: -1, Victim: 2),                                    // a tower
            new(500, "monster", P: 1, Team: 100, Monster: "DRAGON", Sub: "FIRE_DRAGON", Assists: [2]),
            new(600, "building", Team: 200, Building: "TOWER_BUILDING"),           // theirs fell
            new(700, "buy", P: 2, Item: 3089),
            new(710, "buy", P: 2, Item: 1001),                                      // not legendary
            new(900, "buy", P: 2, Item: 3157), new(905, "undo", P: 2, Item: 3157), // taken back
            new(1500, "monster", P: 7, Team: 200, Monster: "BARON_NASHOR"),
            new(1600, "building", Team: 100, Building: "INHIBITOR_BUILDING"),       // ours fell
        };
        var list = GameEvents.For(Game(), Timeline(null, events), 2, id => id >= 3000);

        Assert.That(list.Select(e => e.T), Is.Ordered);
        Assert.That(list.Select(e => (e.T, e.Kind, e.Ours)), Is.EqualTo(new[]
        {
            (100, GameEventKind.Kill, true), (200, GameEventKind.Assist, true), (300, GameEventKind.Death, false), (400, GameEventKind.Death, false),
            (500, GameEventKind.Monster, true), (600, GameEventKind.Tower, true), (600, GameEventKind.Level, true), (700, GameEventKind.Item, true),
            (1200, GameEventKind.Level, true), (1500, GameEventKind.Monster, false), (1600, GameEventKind.Inhibitor, false), (1800, GameEventKind.Level, true),
        }));
        Assert.That(list.Where(e => e.Kind == GameEventKind.Death).Select(e => e.Player), Is.EqualTo(new[] { 7, -1 }), "killed by their mid, then a tower");
        Assert.That(list.Single(e => e.T == 500).You, Is.True, "your assist on the dragon");
        Assert.That(list.Where(e => e.Kind == GameEventKind.Level).Select(e => e.Level), Is.EqualTo(new[] { 6, 11, 16 }));
        Assert.That(GameEvents.For(Game(), Timeline(null, events), 2, null).Any(e => e.Kind == GameEventKind.Item), Is.False, "no game data: no items");
    }

    [Test]
    public void Breakdowns_split_damage_defence_and_cs_and_leave_out_empty_ones()
    {
        var me = Game().Players[2] with { Stats = new RiotPlayerStats(Physical: 100, Magic: 300, Mitigated: 500, LaneCs: 150, JungleCs: 10) };
        var one = Breakdowns.Of([me]);
        Assert.That(one.Select(b => b.Kind), Is.EqualTo(new[] { BreakdownKind.Damage, BreakdownKind.Defence, BreakdownKind.Cs }), "no healing or shields");
        Assert.That(one[0].Parts, Is.EqualTo(new long[] { 100, 300, 0 }));
        Assert.That(one[1].Parts, Is.EqualTo(new long[] { 15000, 500 }), "taken, then mitigated");
        Assert.That(Breakdowns.Of([me, me, Game().Players[2]])[2].Parts, Is.EqualTo(new long[] { 300, 20 }), "summed; a game without the stats left out");
        var onlyLane = me with { Stats = me.Stats! with { JungleCs = 0 } };
        Assert.That(Breakdowns.Of([onlyLane]).Select(b => b.Kind), Does.Not.Contain(BreakdownKind.Cs), "all lane CS: no split to show");
    }

    [Test]
    public void Key_moments_find_the_biggest_gold_swings_and_say_nothing_for_aram()
    {
        // Blue's lead: even to 10, then +3,000 by 12 (a swing), flat, then −4,000 by 22.
        int Gold(int m) => 5 * (500 + m * 400) + (m <= 10 ? 0 : m <= 12 ? (m - 10) * 1_500 : m <= 20 ? 3_000 : m <= 22 ? 3_000 - (m - 20) * 3_500 : -4_000);
        var moments = KeyMoments.For(Game(), Timeline(Gold), 2);
        var swings = moments.Where(m => m.Kind == MomentKind.GoldSwing).OrderBy(m => m.T).ToList();
        Assert.That(swings, Has.Count.EqualTo(2));
        Assert.That((swings[0].Ours, swings[0].Gold), Is.EqualTo((true, 3_000)));
        Assert.That((swings[1].Ours, swings[1].Gold, swings[1].T, swings[1].Until), Is.EqualTo((false, -7_000, 1200, 1320)));

        var aram = Game() with { Map = 12, Queue = RiotQueues.Aram };
        Assert.That(KeyMoments.For(aram, Timeline(Gold), 2), Is.Empty);
    }

    [Test]
    public void Objectives_count_each_team_the_first_and_where_you_were()
    {
        var match = Game(blue: Objectives(("dragon", true, 3), ("horde", false, 2), ("baron", false, 0)),
            red: Objectives(("dragon", false, 1), ("horde", true, 4), ("baron", true, 1)));
        var timeline = Timeline(null,
            new RiotTimelineEvent(400, "monster", P: 6, Team: 200, Monster: "HORDE", X: 4900, Y: 10300),
            new RiotTimelineEvent(600, "monster", P: 1, Team: 100, Monster: "DRAGON", Assists: [2], X: 7000, Y: 7000),
            new RiotTimelineEvent(1000, "monster", P: 1, Team: 100, Monster: "DRAGON", X: 7000, Y: 7000),     // near (everyone's at 7000, 7000)
            new RiotTimelineEvent(1300, "monster", P: 1, Team: 100, Monster: "DRAGON", X: 12000, Y: 2000));  // away
        var lines = Core.Rules.Objectives.ForGame(match, 2, JungleReport.EpicTakes(match, timeline, 2));

        Assert.That(lines.Select(l => l.Kind.Team), Is.EqualTo(new[] { "dragon", "horde", "baron" }));
        var dragon = lines[0];
        Assert.That((dragon.Ours, dragon.Theirs, dragon.FirstOurs, dragon.FirstT, dragon.YouIn, dragon.YouNear), Is.EqualTo((3, 1, (bool?)true, (int?)600, 1, 1)));
        Assert.That(lines[1].FirstOurs, Is.False);
        Assert.That((lines[2].Ours, lines[2].Theirs, lines[2].HasTimeline), Is.EqualTo((0, 1, true)));

        // Over games: the share, the first, and the win rate either way.
        var won = Game("NA1_2", win: true, blue: Objectives(("dragon", true, 3)), red: Objectives(("dragon", false, 1)));
        var lost = Game("NA1_3", win: false, blue: Objectives(("dragon", false, 1)), red: Objectives(("dragon", true, 3)));
        var trends = Core.Rules.Objectives.Trends([(match, 2, null), (won, 2, null), (lost, 2, null)]);
        var dragons = trends.Single(t => t.Kind.Team == "dragon");
        Assert.That((dragons.Ours, dragons.Theirs, dragons.FirstGames, dragons.FirstWins, dragons.TheirFirstGames, dragons.TheirFirstWins),
            Is.EqualTo((7, 5, 2, 2, 1, 0)));
        Assert.That(dragons.There, Is.NaN, "no timelines, no idea where you were");
    }

    [Test]
    public void The_weekly_review_sums_a_week_and_compares_its_stats()
    {
        var zone = TimeZoneInfo.Utc;
        var monday = new DateOnly(2026, 12, 7);
        long At(DateOnly day, int hour) => new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero).ToUnixTimeMilliseconds();
        var games = new List<RiotMatch>
        {
            // The week: four Rift games (Ahri 2–0, Zed 0–2) and an ARAM, more CS and more deaths than before.
            Game("W1", At(monday, 18), true, champion: 103, cs: 240, deaths: 6),
            Game("W2", At(monday.AddDays(2), 20), true, champion: 103, cs: 240, deaths: 6),
            Game("W3", At(monday.AddDays(6), 23), false, champion: 238, cs: 240, deaths: 6),
            Game("W4", At(monday.AddDays(3), 21), false, champion: 238, cs: 240, deaths: 6),
            Game("W5", At(monday.AddDays(4), 21), true, queue: RiotQueues.Aram, champion: 1),
            // The next Monday: not this week.
            Game("N1", At(monday.AddDays(7), 1), true),
        };
        // Before: six games with 150 CS and 2 deaths.
        for (var i = 0; i < 6; i++) games.Add(Game($"B{i}", At(monday.AddDays(-3 - i), 20), i % 2 == 0, cs: 150, deaths: 2));
        var history = new RiotHistory(new RiotAccount("na1", "me", "Me", "NA1"), games.OrderByDescending(g => g.Start).ToList(), [], [], null, 0, null);
        var lp = new Dictionary<string, GameLp>
        {
            ["W1"] = new("W1", 22, false, true, DateTimeOffset.UnixEpoch), ["W2"] = new("W2", 20, true, true, DateTimeOffset.UnixEpoch),
            ["W3"] = new("W3", -18, false, false, DateTimeOffset.UnixEpoch), ["W4"] = new("W4", -19, false, false, DateTimeOffset.UnixEpoch),
        };

        var review = WeeklyReview.For(history, "me", monday, lp, zone)!;
        Assert.That((review.Games, review.Wins, review.RiftGames, review.AramGames), Is.EqualTo((5, 3, 4, 1)));
        Assert.That((review.LpQueue, review.Lp, review.LpEstimated), Is.EqualTo(("RANKED_SOLO_5x5", (int?)5, true)));
        Assert.That(review.Best!.Champion, Is.EqualTo(103));
        Assert.That(review.Worst!.Champion, Is.EqualTo(238));
        Assert.That(review.Better!.Stat, Is.EqualTo(WeekStat.CsPerMinute));
        Assert.That(review.WorkOn!.Stat, Is.EqualTo(WeekStat.Deaths));
        Assert.That(review.Better.BeforeGames, Is.EqualTo(6));
        // Each day's games, Monday to Sunday: seven days, adding up to the week.
        Assert.That(review.ByDay, Has.Count.EqualTo(7));
        Assert.That(review.ByDay.Sum(d => d.Count), Is.EqualTo(5));
        Assert.That(review.ByDay.Sum(d => d.Count(w => w)), Is.EqualTo(3));

        Assert.That(WeeklyReview.Weeks(history, "me", zone).First(), Is.EqualTo(monday.AddDays(7)));
        Assert.That(WeeklyReview.For(history, "me", monday.AddDays(-14 * 7), lp, zone), Is.Null);

        // Due: the week before, once.
        var tuesday = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
        Assert.That(WeeklyReview.Due(tuesday, null, zone), Is.EqualTo(new DateOnly(2026, 12, 7)));
        Assert.That(WeeklyReview.Due(tuesday, new DateOnly(2026, 12, 7), zone), Is.Null);
        Assert.That(WeeklyReview.Due(tuesday, new DateOnly(2026, 11, 30), zone), Is.EqualTo(new DateOnly(2026, 12, 7)));
    }

    [Test]
    public void Lead_curves_average_wins_apart_from_losses_once_enough_games_get_there()
    {
        // Three wins ahead by 100 a minute, three losses behind by 50 a minute; one more loss that ended at 10 minutes.
        IReadOnlyList<(int T, int Lead)> Lead(int perMinute, int minutes) => Enumerable.Range(0, minutes + 1).Select(m => (m * 60 + 2, m * perMinute)).ToList();
        var games = Enumerable.Range(0, 3).Select(_ => (true, Lead(100, 20)))
            .Concat(Enumerable.Range(0, 3).Select(_ => (false, Lead(-50, 15))))
            .Append((false, Lead(-200, 10))).ToList();
        var curves = LeadCurves.Average(games);
        Assert.That(curves.Select(m => m.Minute), Is.EqualTo(Enumerable.Range(0, 21)), "while either side has three games");
        var ten = curves.Single(m => m.Minute == 10);
        Assert.That((ten.Wins, ten.WinGames, ten.Losses, ten.LossGames), Is.EqualTo((1000.0, 3, (-1500.0 - 2000) / 4, 4)));
        var eighteen = curves.Single(m => m.Minute == 18);
        Assert.That((eighteen.Wins, double.IsNaN(eighteen.Losses), eighteen.LossGames), Is.EqualTo((1800.0, true, 0)), "the losses had ended");
        Assert.That(LeadCurves.Average(games.Take(2)), Is.Empty, "two games aren't enough");
    }
}
