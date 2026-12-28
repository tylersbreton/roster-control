using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>Where you spend your time, CS efficiency by phase, where your gold comes from, and champions' ranges.</summary>
public class GameStatsTests
{
    private static readonly string[] Roles = ["TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY"];

    /// <summary>Ten players, blue (0-4) then red (5-9) in role order; the player is 2 (mid), their lane opponent 7.</summary>
    private static RiotMatch Game(int duration = 1800, bool win = true) =>
        new(RiotMatch.Format, "NA1_1", "na1", RiotQueues.RankedSolo, 11, "CLASSIC", "16.23.1", "16.23", 1_796_000_000_000, duration, false,
            [new RiotTeam(100, win, []), new RiotTeam(200, !win, [])],
            Enumerable.Range(0, 10).Select(i => new RiotPlayer(i == 2 ? "me" : $"p{i}", $"P{i}", "NA1", i < 5 ? 100 : 200, Roles[i % 5], 1000 + i,
                i < 5 == win, 1, 1, 1, 12, 150, 9_000, 10_000, 15000, 20, [], [], null)).ToList());

    /// <summary>
    /// A frame a minute to <paramref name="minutes"/> ([gold, CS, XP, level, x, y, jungle CS, gold on hand]): everyone
    /// earns 400 gold a minute and takes 8 CS (the junglers 1 and 6 all from camps), at <paramref name="place"/> (mid by default).
    /// </summary>
    private static RiotTimeline Timeline(int v, int minutes = 30, Func<int, int, (int X, int Y)>? place = null, params RiotTimelineEvent[] events) =>
        new(v, "NA1_1", Enumerable.Range(0, minutes + 1).Select(m => new RiotTimelineFrame(m * 60, Enumerable.Range(0, 10).Select(i =>
        {
            var (x, y) = place?.Invoke(m, i) ?? (7400, 7400);
            return (IReadOnlyList<int>)[500 + m * 400, m * 8, m * 400, 1 + m / 2, x, y, i % 5 == 1 ? m * 8 : 0, 0];
        }).ToList())).ToList(), events);

        [TestCase(500, 500, 100, MapZone.Base)]
    [TestCase(14300, 14400, 100, MapZone.EnemyBase)]
    [TestCase(14300, 14400, 200, MapZone.Base)]
    [TestCase(7400, 7400, 100, MapZone.Lane)]
    [TestCase(3800, 7800, 100, MapZone.Jungle)]
    [TestCase(11000, 7000, 100, MapZone.EnemyJungle)]
    [TestCase(11000, 7000, 200, MapZone.Jungle)]
    [TestCase(9866, 4414, 100, MapZone.River)]
    [TestCase(1000, 8000, 100, MapZone.Lane)]
    [TestCase(7000, 14000, 100, MapZone.EnemyLane)]
    public void A_place_is_in_a_zone_seen_from_the_players_side(int x, int y, int team, MapZone zone) =>
        Assert.That(MapTime.Zone(x, y, team), Is.EqualTo(zone));

    [Test]
    public void Time_in_zones_is_counted_by_minute_mark_and_phase_and_the_heat_map_is_turned_to_the_blue_side()
    {
        // The player (blue) is in their jungle for the first 14 minutes and the river after; their opponent (red) in mid on their side.
        var timeline = Timeline(3, 30, (m, i) => i == 2 ? (m < 14 ? (3800, 7800) : (9866, 4414)) : (8500, 8500));
        var match = Game();
        var mine = new MapTime(match, timeline, 2);
        Assert.That(mine.Samples.Count, Is.EqualTo(30));
        Assert.That(mine.Samples.Count(s => s.Zone == MapZone.Jungle), Is.EqualTo(13));
        var theirs = new MapTime(match, timeline, 7);
        var trends = new MapTimeTrends([(mine, theirs, true)]);
        Assert.That(trends.Mine[MapZone.Jungle], Is.EqualTo(13 / 30.0).Within(0.001));
        Assert.That(trends.Theirs[MapZone.Lane], Is.EqualTo(1).Within(0.001));
        Assert.That(trends.Mine.EnemyHalf, Is.EqualTo(0).Within(0.001));
        var early = new MapTimeTrends([(mine, theirs, true)], GamePhase.Early);
        Assert.That(early.Mine[MapZone.Jungle], Is.EqualTo(1).Within(0.001));
        Assert.That(new MapTimeTrends([(mine, theirs, true)], wins: false).Games, Is.EqualTo(0));
        Assert.That(trends.Heat.Sum(c => c.Count), Is.EqualTo(30));

        // A red player in the same place is turned around: the heat map cell is the blue side's mirror.
        var red = new MapTimeTrends([(theirs, null, true)]);
        Assert.That(red.Heat, Has.Count.EqualTo(1));
        var cell = red.Heat[0];
        Assert.That(cell.Count, Is.EqualTo(30));
        Assert.That(new MapTime(match, Timeline(2), 2).Samples, Is.Empty);
    }

    [Test]
    public void Minion_waves_and_camps_follow_their_schedule()
    {
        // 18 waves reach a lane in the first ten minutes, a cannon in every third.
        Assert.That(CsEfficiency.MinionsBetween(0, 600), Is.EqualTo(18 * 6 + 6));
        // From 14:00 waves come every 25 seconds, a cannon every second wave (a melee fewer), so six a wave.
        Assert.That(CsEfficiency.Waves(25 * 60).Where(w => w.T >= 14 * 60).Select(w => w.Minions), Is.All.EqualTo(6));
        // Blue and Red twice, Gromp and Krugs four times, Wolves and Raptors five: 22 camps of 4 CS.
        Assert.That(CsEfficiency.CampsBetween(0, 600), Is.EqualTo(88));
    }

    [Test]
    public void Cs_efficiency_is_the_share_of_a_lanes_minions_or_a_sides_camps_by_phase()
    {
        var match = Game();
        var timeline = Timeline(4);
        var mid = CsEfficiency.For(match, timeline, 2)!;
        Assert.That(mid.IsJungle, Is.False);
        Assert.That(mid.Phases.Count, Is.EqualTo(3));
        Assert.That(mid.Phases[0].Cs, Is.EqualTo(80));
        Assert.That(mid.Phases[0].Share, Is.EqualTo(80 / 114.0).Within(0.001));
        Assert.That(mid.Phases[2].To, Is.EqualTo(1800));
        var jungle = CsEfficiency.For(match, timeline, 1)!;
        Assert.That(jungle.IsJungle, Is.True);
        Assert.That(jungle.Phases[0].Share, Is.EqualTo(80 / 88.0).Within(0.001));
        Assert.That(CsEfficiency.For(match, timeline, 4), Is.Null);
        Assert.That(CsEfficiency.For(match, Timeline(3), 2), Is.Null);
        // A game over at 21 minutes has no last phase (under two minutes of it).
        Assert.That(CsEfficiency.For(Game(21 * 60), Timeline(4, 21), 2)!.Phases.Count, Is.EqualTo(2));

        var trends = new CsTrends([(match, mid, CsEfficiency.For(match, timeline, 7))]);
        Assert.That(trends.Mine[0], Is.EqualTo(mid.Phases[0].Share).Within(0.001));
        Assert.That(trends.ByGame, Has.Count.EqualTo(1));
    }

    [Test]
    public void Gold_comes_from_riots_bounties_from_version_6_and_the_rest_adds_up_to_what_was_earned()
    {
        var match = Game();
        var kill = new RiotTimelineEvent(300, "kill", P: 2, Victim: 7, Assists: [], Bounty: 400, Shutdown: 150);
        var tower = new RiotTimelineEvent(900, "building", P: 2, Team: 200, Building: "TOWER_BUILDING", Bounty: 250);
        var gold = GoldSources.For(match, Timeline(6, 30, null, kill, tower), 2)!;
        Assert.That(gold.FromRiot, Is.True);
        Assert.That(gold.Earned, Is.EqualTo(30 * 400));
        Assert.That(gold[GoldSource.Kills], Is.EqualTo(400));
        Assert.That(gold[GoldSource.Shutdowns], Is.EqualTo(150));
        Assert.That(gold[GoldSource.Objectives], Is.EqualTo(250));
        Assert.That(gold[GoldSource.Passive], Is.EqualTo((int)Math.Round((1800 - 65) * 2.04)));
        Assert.That(gold.Parts.Values.Sum(), Is.EqualTo(gold.Earned));
        Assert.That(gold[GoldSource.Minions] > 0, Is.True);
        Assert.That(gold.IsEstimated(GoldSource.Kills), Is.False);

        // Before version 6: the kill from the victim's level (and first blood), no shutdowns or objectives.
        var older = GoldSources.For(match, Timeline(5, 30, null, kill, tower), 2)!;
        Assert.That(older.FromRiot, Is.False);
        Assert.That(older[GoldSource.Kills], Is.EqualTo(300 + 100));
        Assert.That(older[GoldSource.Objectives], Is.EqualTo(0));
        Assert.That(older.IsEstimated(GoldSource.Kills), Is.True);

        // A jungler's CS is camps.
        Assert.That(GoldSources.For(match, Timeline(6), 1)![GoldSource.Monsters] > 0, Is.True);
        Assert.That(GoldSources.For(match, Timeline(6), 1)![GoldSource.Minions], Is.EqualTo(0));
    }

    [Test]
    public void Estimates_that_come_to_more_than_was_earned_are_scaled_down()
    {
        // Earning only 100 a minute: the passive gold alone would be more.
        var poor = new RiotTimeline(6, "NA1_1", Enumerable.Range(0, 31).Select(m => new RiotTimelineFrame(m * 60,
            Enumerable.Range(0, 10).Select(_ => (IReadOnlyList<int>)[500 + m * 100, m * 8, 0, 1, 0, 0, 0, 0]).ToList())).ToList(), []);
        var gold = GoldSources.For(Game(), poor, 2)!;
        Assert.That(gold.Earned, Is.EqualTo(3000));
        Assert.That(gold.Parts.Values.Sum(), Is.EqualTo(3000).Within(0.01));
    }

    [Test]
    public void Ranges_are_wide_with_few_games_and_narrow_with_many()
    {
        var (low, high) = ChampionRanges.Wilson(7, 10);
        Assert.That(low, Is.EqualTo(0.442).Within(0.01));
        Assert.That(high, Is.EqualTo(0.873).Within(0.01));
        var (manyLow, manyHigh) = ChampionRanges.Wilson(70, 100);
        Assert.That(manyHigh - manyLow < high - low, Is.True);
        Assert.That(ChampionRanges.Wilson(0, 0), Is.EqualTo((0.0, 1.0)));

        var games = new[] { (5, 1), (2, 3), (10, 0), (4, 2), (6, 4) };
        var kda = ChampionRanges.Kda(games, 1)!.Value;
        Assert.That(kda.Kda, Is.EqualTo(27 / 10.0).Within(0.001));
        Assert.That(kda.Low <= kda.Kda && kda.Kda <= kda.High, Is.True);
        Assert.That(ChampionRanges.Kda(games, 1)!.Value, Is.EqualTo(kda));
        Assert.That(ChampionRanges.Kda([(1, 1)], 1), Is.Null);

        var mean = ChampionRanges.Mean([100, 300, 500])!.Value;
        Assert.That(mean.Mean, Is.EqualTo(300).Within(0.001));
        Assert.That(mean.Low, Is.EqualTo(300 - 1.645 * 200 / Math.Sqrt(3)).Within(0.001));

        var played = Enumerable.Range(0, 6).Select(i => (Game(win: i < 4), Game(win: i < 4).Players[2])).ToList();
        var ranges = ChampionRanges.WinRates(played);
        Assert.That(ranges, Has.Count.EqualTo(1));
        var range = ranges[0];
        Assert.That(range.Games, Is.EqualTo(6));
        Assert.That(range.Value, Is.EqualTo(4 / 6.0).Within(0.001));
    }
}
