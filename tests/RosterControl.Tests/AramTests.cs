using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

public class AramTests
{
    // Champion keys: 1 Tank, 2 Fighter, 3 Mage, 4 Marksman, 5 Support (enchanter), 6 Assassin.
    private static readonly Dictionary<int, string[]> Tags = new()
    {
        [1] = ["Tank", "Fighter"], [2] = ["Fighter", "Tank"], [3] = ["Mage"], [4] = ["Marksman"], [5] = ["Support", "Mage"], [6] = ["Assassin"],
    };
    private static IReadOnlyList<string> TagsOf(int key) => Tags.GetValueOrDefault(key) ?? [];
    private const int Legendary1 = 3001, Legendary2 = 3002, Boots = 1001;
    private static bool IsLegendary(int item) => item is Legendary1 or Legendary2;

    /// <summary>
    /// Ten players, blue (0-4) then red (5-9); the player is 2 (a mage, the team's most damage), blue is a tank, a fighter,
    /// the mage, a marksman and an enchanter (5 healing 6,000); red is all mages and assassins, no frontline.
    /// </summary>
    private static RiotMatch Game(long number = 1, bool win = true, int champion = 3, int v = 4, int duration = 1200, int deaths = 5, int[]? blueChampions = null)
    {
        int[] blue = blueChampions ?? [1, 2, champion, 4, 5];
        int[] red = [3, 3, 6, 6, 3];
        var players = new List<RiotPlayer>();
        for (var i = 0; i < 10; i++)
        {
            var team = i < 5 ? 100 : 200;
            var key = i < 5 ? blue[i] : red[i - 5];
            var damage = i == 2 ? 40_000 : 15_000;
            var taken = i == 0 ? 50_000 : 20_000;
            var stats = new RiotPlayerStats(TimeDead: i == 2 ? 240 : 100, Cc: i == 0 ? 60 : 10, HealOnTeammates: i == 4 ? 5_000 : 0, Shield: i == 4 ? 1_000 : 0,
                Physical: i < 5 && i != 2 ? 10_000 : 2_000, Magic: i == 2 ? 38_000 : 5_000, Snowballs: i == 2 ? 9 : 2, Poros: i == 2 ? 1 : 0);
            players.Add(new RiotPlayer(i == 2 ? "me" : $"p{i}", $"P{i}", "NA1", team, null, key, team == 100 ? win : !win,
                3, i == 2 ? deaths : 4, 10, 18, 50, 12_000, damage, taken, 0, [], [], null, Stats: stats));
        }
        return new RiotMatch(v, $"NA1_{number}", "na1", RiotQueues.Aram, 12, "ARAM", "16.23.1", "16.23",
            1_796_000_000_000 + number * 3_600_000, duration, false, [new RiotTeam(100, win, []), new RiotTeam(200, !win, [])], players);
    }

    private static RiotTimelineEvent Kill(int t, int killer, int victim, params int[] assists) => new(t, "kill", P: killer, Victim: victim, Assists: assists);

    private static RiotTimeline Timeline(params RiotTimelineEvent[] events) =>
        new(3, "NA1_1", Enumerable.Range(0, 21).Select(m => new RiotTimelineFrame(m * 60, Enumerable.Range(0, 10).Select(_ => (IReadOnlyList<int>)[m * 1000, 0, 0, 1]).ToList())).ToList(), events);

    [Test]
    public void Shares_rank_among_all_ten_and_name_the_jobs()
    {
        var report = new AramReport(Game(), 2, TagsOf, IsLegendary);
        Assert.That(report.Damage.Share, Is.EqualTo(40_000.0 / 100_000).Within(0.001));
        Assert.That(report.Damage.Rank, Is.EqualTo(1));
        Assert.That(report.Taken.Share, Is.EqualTo(20_000.0 / 130_000).Within(0.001));
        Assert.That(report.Taken.Rank, Is.EqualTo(2)); // ties with seven others behind the tank, who took the most
        Assert.That(report.Jobs, Is.EqualTo(new[] { AramJob.Carry }));

        var tank = new AramReport(Game(), 0, TagsOf, IsLegendary);
        Assert.That(tank.Jobs, Is.EqualTo(new[] { AramJob.Frontline, AramJob.Playmaker }));
        var enchanter = new AramReport(Game(), 4, TagsOf, IsLegendary);
        Assert.That(enchanter.Jobs, Is.EqualTo(new[] { AramJob.Enchanter }));
        Assert.That(enchanter.HealShield, Is.EqualTo(6_000));
        Assert.That(enchanter.Healing.Share, Is.EqualTo(1).Within(0.001));
    }

    [Test]
    public void Comps_count_classes_frontline_and_damage_by_kind()
    {
        var report = new AramReport(Game(), 2, TagsOf, IsLegendary);
        Assert.That(report.MyComp.Frontline, Is.EqualTo(2));
        Assert.That(report.MyComp.Classes["Tank"], Is.EqualTo(1));
        Assert.That(report.MyComp.Classes["Mage"], Is.EqualTo(1));
        Assert.That(report.MyComp.Classes["Support"], Is.EqualTo(1));
        // Blue: 4 × 10,000 + 2,000 physical, 38,000 + 4 × 5,000 magic.
        Assert.That(report.MyComp.Physical, Is.EqualTo(42_000.0 / 100_000).Within(0.001));
        Assert.That(report.MyComp.Mix, Is.EqualTo(AramMix.Mixed));
        Assert.That(report.TheirComp.Frontline, Is.EqualTo(0));
        Assert.That(report.TheirComp.Classes["Mage"], Is.EqualTo(3));
        Assert.That(report.TheirComp.Mix, Is.EqualTo(AramMix.Magic));
    }

    [Test]
    public void Moments_come_from_the_stats_and_need_format_4()
    {
        var report = new AramReport(Game(), 2, TagsOf, IsLegendary);
        Assert.That((report.TimeDead, report.TimeDeadShare), Is.EqualTo((240, 0.2)));
        Assert.That(report.HasAramStats, Is.True);
        Assert.That((report.Snowballs, report.Poros), Is.EqualTo((9, 1)));
        Assert.That(new AramReport(Game(v: 3), 2, TagsOf, IsLegendary).HasAramStats, Is.False);
        Assert.That(report.HasTimeline, Is.False);
        Assert.That(report.Fights, Is.Empty);
    }

    [Test]
    public void Kills_close_together_make_a_fight_and_say_who_won_and_your_part()
    {
        var timeline = Timeline(
            // A fight at 3:00: blue takes three (the player kills one, assists one), red takes one.
            Kill(180, 2, 5), Kill(190, 0, 6, 2), Kill(195, 7, 3), Kill(210, 1, 7),
            // A lone pick at 5:00: not a fight.
            Kill(300, 8, 0),
            // A fight at 8:00 red wins, the player dies in it.
            Kill(480, 5, 2), Kill(495, 6, 1, 5), Kill(500, 0, 9));
        var report = new AramReport(Game(), 2, TagsOf, IsLegendary, timeline);
        Assert.That(report.Fights.Count, Is.EqualTo(2));
        var first = report.Fights[0];
        Assert.That((first.From, first.To, first.OurKills, first.TheirKills, first.MyKills, first.MyAssists, first.Died), Is.EqualTo((180, 210, 3, 1, 1, 1, false)));
        Assert.That(first.Won, Is.True);
        var second = report.Fights[1];
        Assert.That((second.OurKills, second.TheirKills, second.Died), Is.EqualTo((1, 2, true)));
        Assert.That(second.Lost, Is.True);
        Assert.That((report.FightsWon, report.FightsLost, report.FightsIn), Is.EqualTo((1, 1, 2)));
    }

    [Test]
    public void Towers_and_inhibitors_score_from_the_team_that_lost_them()
    {
        var timeline = Timeline(
            new RiotTimelineEvent(300, "building", Team: 200, Building: "TOWER_BUILDING"),
            new RiotTimelineEvent(420, "building", Team: 100, Building: "TOWER_BUILDING"),
            new RiotTimelineEvent(600, "building", Team: 200, Building: "TOWER_BUILDING"),
            new RiotTimelineEvent(660, "building", Team: 200, Building: "INHIBITOR_BUILDING"));
        var report = new AramReport(Game(), 2, TagsOf, IsLegendary, timeline);
        Assert.That((report.TowersTaken, report.TowersLost, report.InhibitorsTaken, report.InhibitorsLost), Is.EqualTo((2, 1, 1, 0)));
        Assert.That(report.Buildings.Select(b => b.Ours), Is.EqualTo(new[] { true, false, true, true }));
        Assert.That(report.Buildings[3].Inhibitor, Is.True);
    }

    [Test]
    public void Legendary_items_are_timed_against_everyone_elses_average_and_an_undo_takes_one_back()
    {
        var events = new List<RiotTimelineEvent>
        {
            new(100, "buy", P: 2, Item: Boots),
            new(400, "buy", P: 2, Item: Legendary2),
            new(405, "undo", P: 2, Item: Legendary2),
            new(420, "buy", P: 2, Item: Legendary1),
            new(700, "buy", P: 2, Item: Legendary2),
        };
        // Everyone else finishes their first at 500 and second at 800, but player 9 never gets a second.
        for (var i = 0; i < 10; i++)
        {
            if (i == 2) continue;
            events.Add(new(500, "buy", P: i, Item: Legendary1));
            if (i != 9) events.Add(new(800, "buy", P: i, Item: Legendary2));
        }
        var report = new AramReport(Game(), 2, TagsOf, IsLegendary, Timeline([.. events]));
        Assert.That((report.MyItems.First, report.MyItems.Second), Is.EqualTo((420, 700)));
        Assert.That(report.OthersItems.First, Is.EqualTo(500.0));
        Assert.That(report.OthersItems.Second, Is.EqualTo(800.0));
    }

    [Test]
    public void Trends_sum_up_games_fights_comps_and_champions()
    {
        var fight = Timeline(Kill(180, 2, 5), Kill(190, 0, 6), Kill(195, 7, 3));
        var reports = new List<AramReport>
        {
            new(Game(1, win: true, champion: 3), 2, TagsOf, IsLegendary, fight),
            new(Game(2, win: true, champion: 3), 2, TagsOf, IsLegendary),
            new(Game(3, win: false, champion: 6, v: 3), 2, TagsOf, IsLegendary),
            new(Game(4, win: false, champion: 6), 2, TagsOf, IsLegendary),
            // No frontline at all.
            new(Game(5, win: false, champion: 3, blueChampions: [3, 3, 3, 4, 6]), 2, TagsOf, IsLegendary),
        };
        var trends = new AramTrends(reports);
        Assert.That((trends.Games, trends.Wins), Is.EqualTo((5, 2)));
        Assert.That((trends.TimelineGames, trends.Fights, trends.FightsWon), Is.EqualTo((1, 1, 1.0)));
        Assert.That(trends.StatGames, Is.EqualTo(4));
        Assert.That(trends.SnowballsPerGame, Is.EqualTo(9));
        Assert.That(trends.DeathsPerGame, Is.EqualTo(5));
        var none = trends.ByFrontline.Single(b => b.Key == "0");
        Assert.That((none.Games, none.Wins), Is.EqualTo((1, 0)));
        Assert.That((trends.ByFrontline.Single(b => b.Key == "2").Games, trends.ByFrontline.Single(b => b.Key == "2").Wins), Is.EqualTo((4, 2)));
        Assert.That(trends.Best.Single().Champion, Is.EqualTo(3));
        Assert.That(trends.Worst.Single().Champion, Is.EqualTo(6));
        Assert.That(trends.DamageShares.Count, Is.EqualTo(5));
        Assert.That(trends.JobCounts[AramJob.Carry], Is.EqualTo(5));
    }
}
