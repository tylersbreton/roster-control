using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>Top, mid and ADC: the lane duel and plates, mid's roams and help for the jungler, the ADC's items, trips and late deaths.</summary>
public class RoleReportTests
{
    private static readonly string[] Roles = ["TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY"];

    /// <summary>
    /// Ten players, blue (0-4) then red (5-9) in role order, with the player (2) and their lane opponent (7) swapped into
    /// <paramref name="myRole"/> (whoever had it plays mid). The junglers are 1 and 6.
    /// </summary>
    private static RiotMatch Game(string myRole = "MIDDLE", RiotPlayerStats? mine = null, RiotPlayerStats? theirs = null)
    {
        var swap = Array.IndexOf(Roles, myRole);
        var players = Enumerable.Range(0, 10).Select(i =>
        {
            var role = i % 5 == 2 ? myRole : i % 5 == swap ? "MIDDLE" : Roles[i % 5];
            return new RiotPlayer(i == 2 ? "me" : $"p{i}", $"P{i}", "NA1", i < 5 ? 100 : 200, role, 1000 + i, i < 5,
                1, 1, 1, 12, 150, i == 2 ? 10_000 : 9_000, i == 2 ? 20_000 : 10_000, 15000, 20, [], [], null,
                Stats: i == 2 ? mine : i == 7 ? theirs : null);
        }).ToList();
        return new RiotMatch(RiotMatch.Format, "NA1_1", "na1", RiotQueues.RankedSolo, 11, "CLASSIC", "16.23.1", "16.23",
            1_796_000_000_000, 1800, false, [new RiotTeam(100, true, []), new RiotTeam(200, false, [])], players);
    }

    /// <summary>
    /// A frame a minute to 30 (version 5: [gold, CS, XP, level, x, y, jungle CS, gold on hand]): everyone in mid at
    /// (7000, 7000) unless <paramref name="place"/> says otherwise; the player (2) has 100 gold on hand per minute and
    /// earns 400 a minute, their opponent (7) 7 CS a minute to the player's 8.
    /// </summary>
    private static RiotTimeline Timeline(int v, Func<int, int, (int X, int Y)?>? place = null, params RiotTimelineEvent[] events)
    {
        var frames = Enumerable.Range(0, 31).Select(m => new RiotTimelineFrame(m * 60, Enumerable.Range(0, 10).Select(i =>
        {
            var (x, y) = place?.Invoke(m, i) ?? (7000, 7000);
            return (IReadOnlyList<int>)[500 + m * 400, i == 7 ? m * 7 : m * 8, m * 400, 1 + m / 2, x, y, 0, i == 2 ? m * 100 : 0];
        }).ToList())).ToList();
        return new RiotTimeline(v, "NA1_1", frames, events);
    }

    [Test]
    public void The_lane_duel_counts_kills_between_you_and_your_opponent_and_who_helped()
    {
        var events = new[]
        {
            new RiotTimelineEvent(200, "kill", P: 2, Victim: 7, Assists: []),         // you, alone
            new RiotTimelineEvent(400, "kill", P: 7, Victim: 2, Assists: [6]),        // them, with their jungler
            new RiotTimelineEvent(500, "kill", P: 1, Victim: 7, Assists: [2]),        // you (assist), with your jungler
            new RiotTimelineEvent(550, "kill", P: 8, Victim: 2, Assists: [7]),        // them (assist), with another laner
            new RiotTimelineEvent(600, "kill", P: 3, Victim: 8, Assists: []),         // not the duel
            new RiotTimelineEvent(900, "kill", P: 2, Victim: 7, Assists: []),         // after 14:00: not the lane
            new RiotTimelineEvent(300, "plate", P: 2, Team: 200, Lane: "MID_LANE"),   // yours, by you
            new RiotTimelineEvent(320, "plate", P: -1, Team: 200, Lane: "MID_LANE"),  // yours, minions
            new RiotTimelineEvent(450, "plate", P: 7, Team: 100, Lane: "MID_LANE"),   // lost, to your opponent
            new RiotTimelineEvent(460, "plate", P: 0, Team: 200, Lane: "TOP_LANE"),   // another lane
            new RiotTimelineEvent(700, "building", Team: 100, Building: "TOWER_BUILDING", Lane: "TOP_LANE"),
            new RiotTimelineEvent(780, "building", Team: 200, Building: "TOWER_BUILDING", Lane: "MID_LANE"),
        };
        var match = Game(mine: new RiotPlayerStats(SoloKills: 3), theirs: new RiotPlayerStats(SoloKills: 1));
        var report = new LaneReport(match, Timeline(5, null, events), 2, 7);

        var duel = report.Duel!;
        Assert.That(report.Mid, Is.Not.Null);
        Assert.That(report.Adc, Is.Null);
        Assert.That(duel.Kills, Is.EqualTo(new[]
        {
            new DuelKill(200, true, DuelHelp.Alone), new DuelKill(400, false, DuelHelp.Jungler),
            new DuelKill(500, true, DuelHelp.Jungler), new DuelKill(550, false, DuelHelp.Others),
        }));
        Assert.That((duel.Won, duel.Lost), Is.EqualTo((2, 2)));
        Assert.That((duel.SoloKills, duel.OpponentSoloKills), Is.EqualTo((3, (int?)1)));
        Assert.That(duel.HasPlates);
        Assert.That((duel.PlatesTaken, duel.PlatesLost, duel.PlatesByYou), Is.EqualTo((2, 1, 1)));
        Assert.That(duel.Plates[2], Is.EqualTo(new PlateFall(450, false, true)), "lost to your lane opponent");
        Assert.That(duel.Tower, Is.EqualTo(new LaneTower(780, true)), "the first tower in your lane, not the game's");

        var old = new LaneReport(match, Timeline(4, null, events.Where(e => e.K != "plate").ToArray()), 2, 7).Duel!;
        Assert.That(old.HasPlates, Is.False);
        Assert.That(old.Kills, Has.Count.EqualTo(4), "the duel needs no plates");

        var top = new LaneReport(Game("TOP"), Timeline(5, null, events), 2, 7);
        Assert.That(top.Duel!.PlatesTaken, Is.EqualTo(1), "top counts the top lane's plates");
        Assert.That(top.Duel.Tower, Is.EqualTo(new LaneTower(700, false)));
        Assert.That(top.Mid, Is.Null);
    }

    [Test]
    public void Mid_roams_and_help_for_the_jungler_read_places_and_objectives()
    {
        // Away from mid at 5:00 and 6:00 (at the dragon), else in mid.
        (int, int)? Place(int minute, int player) => player == 2 && minute is 5 or 6 ? (9866, 4414) : null;
        var timeline = Timeline(5, Place,
            new RiotTimelineEvent(200, "kill", P: 1, Victim: 6, Assists: [], X: 4000, Y: 9000),                  // jungler's fight, you away
            new RiotTimelineEvent(330, "kill", P: 2, Victim: 8, Assists: [1], X: 9500, Y: 4000),                 // your roam's takedown
            new RiotTimelineEvent(340, "monster", P: 1, Team: 100, Monster: "DRAGON", Assists: [2], X: 9866, Y: 4414),
            new RiotTimelineEvent(350, "plate", P: 7, Team: 100, Lane: "MID_LANE"),                              // lost while away
            new RiotTimelineEvent(600, "monster", P: 1, Team: 100, Monster: "HORDE", Assists: [], X: 5007, Y: 10471),
            new RiotTimelineEvent(620, "monster", P: 1, Team: 100, Monster: "HORDE", Assists: [], X: 5007, Y: 10471),
            new RiotTimelineEvent(1300, "monster", P: 6, Team: 200, Monster: "DRAGON", Assists: [], X: 9866, Y: 4414)); // after 20:00
        var mid = new LaneReport(Game(), timeline, 2, 7).Mid!;

        Assert.That(mid.Jungler, Is.EqualTo(1));
        Assert.That(mid.Roams, Has.Count.EqualTo(1));
        var roam = mid.Roams[0];
        Assert.That((roam.From, roam.To), Is.EqualTo((240, 420)));
        Assert.That((roam.Takedowns, roam.Deaths, roam.Objectives, roam.PlatesLost), Is.EqualTo((1, 0, 1, 1)));
        Assert.That(roam.CsSwing, Is.EqualTo(3), "CS against the enemy mid over the three minutes");
        Assert.That(roam.Paid);

        Assert.That(mid.Help, Is.EqualTo(new[]
        {
            new JungleHelp(200, null, true, Presence.Away, 1),
            new JungleHelp(330, null, true, Presence.In, 1),
            new JungleHelp(340, "DRAGON", true, Presence.In),
            new JungleHelp(600, "HORDE", true, Presence.Away, 2),
        }), "your roam's kill in their jungle was a fight with your jungler too; grubs together are one; monsters after 20:00 don't count");

        var trends = new MidTrends([mid]);
        Assert.That((trends.RoamsPerGame, trends.RoamsPaid, trends.CsPerRoam), Is.EqualTo((1.0, 1.0, 3.0)));
        Assert.That((trends.Monsters, trends.MonstersThere), Is.EqualTo((2, 0.5)));
        Assert.That((trends.Fights, trends.FightsThere), Is.EqualTo((2, 0.5)));
    }

    [Test]
    public void The_adc_report_reads_item_timings_gold_on_hand_and_late_deaths()
    {
        static bool Legendary(int id) => id is 3031 or 3094;
        var timeline = Timeline(5, null,
            new RiotTimelineEvent(10, "buy", P: 2, Item: 1055),       // starting items: not a trip
            new RiotTimelineEvent(630, "buy", P: 2, Item: 3031),
            new RiotTimelineEvent(640, "buy", P: 2, Item: 2003),      // same trip
            new RiotTimelineEvent(900, "buy", P: 2, Item: 3046),
            new RiotTimelineEvent(905, "undo", P: 2, Item: 3046),
            new RiotTimelineEvent(910, "buy", P: 2, Item: 3094),
            new RiotTimelineEvent(690, "buy", P: 7, Item: 3031),
            new RiotTimelineEvent(850, "buy", P: 7, Item: 3094),
            // After 14:00: caught alone; later in a fight (a teammate died first); first in a fight.
            new RiotTimelineEvent(1000, "kill", P: 7, Victim: 2, Assists: [8], X: 8000, Y: 8000),
            new RiotTimelineEvent(1200, "kill", P: 7, Victim: 3, Assists: [], X: 8000, Y: 8000),
            new RiotTimelineEvent(1205, "kill", P: 8, Victim: 2, Assists: [7, 9], X: 8100, Y: 8000),
            new RiotTimelineEvent(1500, "kill", P: 6, Victim: 2, Assists: [], X: 5000, Y: 5000),
            new RiotTimelineEvent(1508, "kill", P: 3, Victim: 7, Assists: [], X: 5200, Y: 5000),
            new RiotTimelineEvent(1700, "kill", P: 2, Victim: 7, Assists: [], X: 1000, Y: 1000));
        var report = new LaneReport(Game("BOTTOM"), timeline, 2, 7, Legendary);

        var adc = report.Adc!;
        Assert.That(report.Support, Is.Not.Null, "the bottom lane pair");
        Assert.That(report.Duel, Is.Null);
        Assert.That(adc.MyItems, Is.EqualTo(((int?)630, (int?)910)));
        Assert.That(adc.OpponentItems, Is.EqualTo(((int?)690, (int?)850)));
        Assert.That((adc.FirstItemLead, adc.SecondItemLead), Is.EqualTo(((int?)60, (int?)-60)));
        // 10:00 had 1,000 on hand, then half the minute's 400 earned since; 15:00 had 1,500, then a sixth of it.
        Assert.That(adc.Trips, Is.EqualTo(new[] { new ShoppingTrip(630, 1200), new ShoppingTrip(910, 1567) }), "the undone buy doesn't start the trip");
        Assert.That(adc.LateDeaths.Select(d => (d.T, d.Kind)), Is.EqualTo(new[]
        {
            (1000, LateDeathKind.CaughtAlone), (1205, LateDeathKind.LaterInFight), (1500, LateDeathKind.FirstInFight),
        }));
        Assert.That(adc.LateDeaths[1].By, Is.EquivalentTo(new[] { 7, 8, 9 }));

        var noGold = new LaneReport(Game("BOTTOM"), Timeline(4, null, timeline.Events.ToArray()), 2, 7).Adc!;
        Assert.That(noGold.HasItems, Is.False, "no game data, no item tiers");
        Assert.That(noGold.MyItems, Is.EqualTo(((int?)null, (int?)null)));
        Assert.That(noGold.HasGold, Is.False);
        Assert.That(noGold.Trips.All(t => t.OnHand is null));

        var trends = new AdcTrends([adc], [report.Support!]);
        Assert.That((trends.FirstItem, trends.FirstItemLead), Is.EqualTo((630.0, 60.0)));
        Assert.That((trends.Trips, trends.OnHand, trends.SatOnGold), Is.EqualTo((2, 1383.5, 0.5)));
        Assert.That(trends.DeathKinds.Values, Is.EqualTo(new[] { 1, 1, 1 }));
        Assert.That(trends.LateDeathsPerGame, Is.EqualTo(3.0));
    }

    [Test]
    public void Damage_share_is_riots_when_the_game_has_it_else_worked_out_from_the_team()
    {
        var match = Game(mine: new RiotPlayerStats(DamageShare: 0.31, TimeDead: 90));
        var mine = DamageLine.Of(match, 2)!;
        Assert.That(mine.Share, Is.EqualTo(0.31));
        Assert.That(mine.PerThousandGold, Is.EqualTo(20_000 * 1000.0 / 10_000));
        Assert.That(mine.TimeDead, Is.EqualTo(90));
        // Theirs: no figures, so their 10,000 of their team's 50,000.
        Assert.That(DamageLine.Of(match, 7)!.Share, Is.EqualTo(0.2));
        Assert.That(DamageLine.Of(match, -1), Is.Null);

        var trends = new DamageTrends([(match, 2)]);
        Assert.That((trends.Share, trends.OpponentShare, trends.TimeDeadShare), Is.EqualTo((0.31, 0.2, 90.0 / 1800)));
    }

    [Test]
    public void Duel_trends_average_over_games_with_an_opponent()
    {
        var events = new[]
        {
            new RiotTimelineEvent(200, "kill", P: 2, Victim: 7, Assists: []),
            new RiotTimelineEvent(400, "kill", P: 7, Victim: 2, Assists: [6]),
            new RiotTimelineEvent(300, "plate", P: 2, Team: 200, Lane: "TOP_LANE"),
            new RiotTimelineEvent(700, "building", Team: 200, Building: "TOWER_BUILDING", Lane: "TOP_LANE"),
        };
        var one = new LaneReport(Game("TOP", new RiotPlayerStats(SoloKills: 2), new RiotPlayerStats()), Timeline(5, null, events), 2, 7).Duel!;
        var two = new LaneReport(Game("TOP", new RiotPlayerStats(), new RiotPlayerStats()), Timeline(4, null, events[0]), 2, 7).Duel!;
        var trends = new DuelTrends([one, two]);
        Assert.That(trends.Games, Is.EqualTo(2));
        Assert.That((trends.WonPerGame, trends.LostPerGame), Is.EqualTo((1.0, 0.5)));
        Assert.That((trends.WonAlone, trends.LostToJungler), Is.EqualTo((1.0, 1.0)));
        Assert.That((trends.SoloKills, trends.OpponentSoloKills), Is.EqualTo((1.0, 0.0)));
        Assert.That((trends.PlateGames, trends.PlatesTaken, trends.PlatesByYou), Is.EqualTo((1, 1.0, 1.0)), "plates only from version 5 timelines");
        Assert.That((trends.TowerGames, trends.TowerFirst), Is.EqualTo((1, 1.0)));
        Assert.That(trends.Kills[(true, DuelHelp.Alone)], Is.EqualTo(2));
    }
}
