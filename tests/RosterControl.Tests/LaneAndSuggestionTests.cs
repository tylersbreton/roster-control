using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

public class LaneAndSuggestionTests
{
    private static readonly string[] Roles = ["TOP", "JUNGLE", "MIDDLE", "BOTTOM", "UTILITY"];
    private static readonly Dictionary<int, string> Champions = new() { [103] = "Ahri", [238] = "Zed", [157] = "Yasuo", [86] = "Garen", [64] = "LeeSin", [222] = "Jinx", [412] = "Thresh" };
    private static string? ById(int key) => Champions.GetValueOrDefault(key);

    /// <summary>
    /// Ten players, blue (0-4) then red (5-9), in role order with the player (2, on <paramref name="mine"/>) and their lane
    /// opponent (7, on <paramref name="theirs"/>) in <paramref name="myRole"/>; mid, the enemy jungler (6) is on Lee Sin.
    /// </summary>
    private static RiotMatch Game(long number, int mine, int theirs, bool win, string myRole = "MIDDLE", int duration = 1800, long start = 0, int enemyBottom = 0, int partner = 0)
    {
        var players = new List<RiotPlayer>();
        var swap = Array.IndexOf(Roles, myRole);
        for (var i = 0; i < 10; i++)
        {
            var team = i < 5 ? 100 : 200;
            // The player (2) and their opponent (7) take myRole; whoever had it plays mid.
            var role = i % 5 == 2 ? myRole : i % 5 == swap ? "MIDDLE" : Roles[i % 5];
            var champion = i == 2 ? mine : i == 7 ? theirs : i == 6 ? 64 : i == 8 && enemyBottom > 0 ? enemyBottom : i == 3 && partner > 0 ? partner : 1000 + i;
            players.Add(new RiotPlayer(i == 2 ? "me" : $"p{i}", $"P{i}", "NA1", team, role, champion, team == 100 ? win : !win,
                1, 1, 1, 12, 150, 9000, 15000, 15000, 20, [], [], null));
        }
        return new RiotMatch(RiotMatch.Format, $"NA1_{number}", "na1", RiotQueues.RankedSolo, 11, "CLASSIC", "16.23.1", "16.23",
            start == 0 ? 1_796_000_000_000 + number * 3_600_000 : start, duration, false,
            [new RiotTeam(100, win, []), new RiotTeam(200, !win, [])], players);
    }

    /// <summary>A frame a minute: everyone even, except the player (2) and their opponent (7) by the leads given.</summary>
    private static RiotTimelineFrame Frame(int minute, int cs2, int gold2, int xp2, int level2, int cs7, int gold7, int xp7, int level7) =>
        new(minute * 60, Enumerable.Range(0, 10).Select(i => (IReadOnlyList<int>)(i switch
        {
            2 => [gold2, cs2, xp2, level2],
            7 => [gold7, cs7, xp7, level7],
            _ => [500 + minute * 300, minute * 7, minute * 400, Math.Min(18, 1 + minute / 2)],
        })).ToList());

    private static RiotTimeline Timeline(params RiotTimelineEvent[] events)
    {
        var frames = new List<RiotTimelineFrame>();
        for (var m = 0; m <= 16; m++)
            frames.Add(Frame(m, cs2: m * 8, gold2: 500 + m * 350, xp2: m * 420, level2: m >= 7 ? 6 : 1 + m * 5 / 7,
                cs7: m * 7, gold7: 500 + m * 320, xp7: m * 400, level7: m >= 8 ? 6 : 1 + m * 5 / 8));
        return new RiotTimeline(1, "NA1_1", frames, events);
    }

    [Test]
    public void A_games_lane_report_reads_leads_the_level_6_race_early_deaths_and_firsts()
    {
        var match = Game(1, 103, 238, win: true);
        var timeline = Timeline(
            new RiotTimelineEvent(200, "kill", P: 7, Victim: 2),                          // first blood: Zed solo kills me
            new RiotTimelineEvent(390, "skill", P: 2, Slot: 4),                           // my ultimate's first point (no level events: version 1)
            new RiotTimelineEvent(470, "skill", P: 7, Slot: 4),
            new RiotTimelineEvent(500, "kill", P: 6, Victim: 2, Assists: [7]),            // ganked by Lee Sin
            new RiotTimelineEvent(560, "kill", P: 2, Victim: 7, Assists: [1]),            // my kill
            new RiotTimelineEvent(600, "kill", P: 1, Victim: 6, Assists: [2]),            // my assist
            new RiotTimelineEvent(640, "kill", P: -1, Victim: 2),                         // the tower got me
            new RiotTimelineEvent(700, "kill", P: 5, Victim: 2, Assists: [8]),            // their top and ADC came
            new RiotTimelineEvent(900, "kill", P: 7, Victim: 2),                          // after 14: not early
            new RiotTimelineEvent(420, "monster", P: 1, Team: 100, Monster: "DRAGON", Sub: "FIRE_DRAGON"),
            new RiotTimelineEvent(480, "monster", P: 6, Team: 200, Monster: "HORDE"),
            new RiotTimelineEvent(780, "building", Team: 200, Building: "TOWER_BUILDING", Lane: "MID_LANE"));

        Assert.That(LaneReport.OpponentOf(match, 2), Is.EqualTo(7));
        var report = new LaneReport(match, timeline, 2, 7);

        var at10 = report.At(10)!;
        Assert.That((at10.CsLead, at10.GoldLead, at10.XpLead), Is.EqualTo((10, 300, 200)));
        Assert.That(report.At(15)!.GoldLead, Is.EqualTo(450));
        Assert.That(report.CsLead[10], Is.EqualTo((600, 10)));
        Assert.That((report.MyLevel6, report.OpponentLevel6, report.Level6Lead), Is.EqualTo(((int?)390, (int?)470, (int?)80)), "the ultimate's first point, in the minute 6 was reached");

        Assert.That(report.EarlyDeaths.Select(d => d.Cause), Is.EqualTo(new[] { EarlyDeathCause.Lane, EarlyDeathCause.Jungler, EarlyDeathCause.Tower, EarlyDeathCause.Roam }));
        Assert.That(report.EarlyDeaths[1].By, Is.EquivalentTo(new[] { 6, 7 }));
        Assert.That((report.EarlyKills, report.EarlyAssists), Is.EqualTo((1, 1)));

        Assert.That(report.First(FirstKind.Blood), Is.EqualTo(new GameFirst(FirstKind.Blood, 200, Ours: false, Involved: true)));
        Assert.That(report.First(FirstKind.Dragon)!.Ours, Is.True);
        Assert.That(report.First(FirstKind.Grubs)!.Ours, Is.False);
        Assert.That(report.First(FirstKind.Herald), Is.Null);
        Assert.That(report.First(FirstKind.Tower), Is.EqualTo(new GameFirst(FirstKind.Tower, 780, Ours: true, Involved: false)), "red lost it: ours");
    }

    [Test]
    public void Version_2_level_events_give_the_exact_level_6_time_and_a_short_game_has_no_15()
    {
        var match = Game(1, 103, 238, win: true, duration: 13 * 60);
        var timeline = Timeline(
            new RiotTimelineEvent(371, "level", P: 2, Level: 6),
            new RiotTimelineEvent(390, "skill", P: 2, Slot: 4),
            new RiotTimelineEvent(455, "level", P: 7, Level: 6));
        var report = new LaneReport(match, timeline, 2, 7);
        Assert.That((report.MyLevel6, report.Level6Lead), Is.EqualTo(((int?)371, (int?)84)));
        Assert.That(report.Snapshots.Select(s => s.Minute), Is.EqualTo(new[] { 10 }), "the game ended before 15");
    }

    [Test]
    public void Bot_lane_deaths_to_both_enemies_in_lane_are_lane_deaths_and_a_junglers_are_never_ganks()
    {
        var bot = Game(1, 222, 222, win: false, myRole: "BOTTOM");
        // Bottom: red's bottom (7) and support (9) are both in the player's lane.
        Assert.That(LaneReport.OpponentOf(bot, 2), Is.EqualTo(7));
        var report = new LaneReport(bot, Timeline(new RiotTimelineEvent(300, "kill", P: 9, Victim: 2, Assists: [7])), 2, 7);
        Assert.That(report.EarlyDeaths.Single().Cause, Is.EqualTo(EarlyDeathCause.Lane));

        var jungle = Game(2, 64, 64, win: false, myRole: "JUNGLE");
        Assert.That(LaneReport.OpponentOf(jungle, 2), Is.EqualTo(7));
        var asJungler = new LaneReport(jungle, Timeline(new RiotTimelineEvent(300, "kill", P: 7, Victim: 2, Assists: [8])), 2, 7);
        Assert.That(asJungler.EarlyDeaths.Single().Cause, Is.EqualTo(EarlyDeathCause.Roam), "their jungler isn't a gank on a jungler");
    }

    [Test]
    public void Trends_average_the_leads_and_count_causes_and_champions_with_enough_games()
    {
        var reports = new List<LaneReport>();
        for (var i = 1; i <= 4; i++)
            reports.Add(new LaneReport(Game(i, 103, 238, win: true), Timeline(new RiotTimelineEvent(200, "kill", P: 2, Victim: 7)), 2, 7));
        reports.Add(new LaneReport(Game(5, 157, 238, win: false), Timeline(new RiotTimelineEvent(200, "kill", P: 6, Victim: 2)), 2, 7));

        var trends = new LaneTrends(reports);
        Assert.That((trends.Games, trends.LaneGames, trends.GamesAt15), Is.EqualTo((5, 5, 5)));
        Assert.That((trends.CsLeadAt10, trends.GoldLeadAt15, trends.AheadAt15), Is.EqualTo((10.0, 450.0, 1.0)));
        Assert.That(trends.Level6First, Is.EqualTo(1.0));
        Assert.That(trends.DeathsPerGame, Is.EqualTo(0.2));
        Assert.That(trends.DeathCauses[EarlyDeathCause.Jungler], Is.EqualTo(1));
        Assert.That((trends.FirstBloodOurs, trends.FirstBloodInvolved), Is.EqualTo((0.8, 1.0)));
        Assert.That(trends.Champions.Select(c => (c.Champion, c.Games)), Is.EqualTo(new[] { (103, 4) }), "Yasuo has one game: too few");
        Assert.That(trends.GoldLeadsAt15().Count, Is.EqualTo(5));
        Assert.That(double.IsNaN(new LaneTrends([]).GoldLeadAt15), Is.True);
    }

    // ── Roster suggestions ──────────────────────────────────────────────────────────────────────────

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(1_796_000_000_000) + TimeSpan.FromDays(3);

    private static IEnumerable<(RiotMatch, RiotPlayer)> Mine(IEnumerable<RiotMatch> games) => games.Select(g => (g, g.Players[2]));

    private static List<RosterGroup> Roster(params (string Champion, ChampionPriority Priority)[] mids) =>
    [
        new RosterGroup { Id = 1, Name = "Mid", Role = Position.Middle, Entries = mids.Select((m, i) => new RosterEntry { Id = 10 + i, GroupId = 1, ChampionId = m.Champion, Priority = m.Priority }).ToList() },
        new RosterGroup { Id = 2, Name = "Top", Role = Position.Top },
    ];

    [Test]
    public void A_champion_winning_goes_up_a_step_and_one_losing_down_from_their_last_games_in_the_role()
    {
        var games = new List<RiotMatch>();
        var n = 0;
        // Ahri: 9 of the last 12 won. Yasuo: 3 of 11. Zed: only 6 games.
        for (var i = 0; i < 12; i++) games.Add(Game(++n, 103, 238, win: i < 9));
        for (var i = 0; i < 11; i++) games.Add(Game(++n, 157, 238, win: i < 3));
        for (var i = 0; i < 6; i++) games.Add(Game(++n, 238, 157, win: false));

        var suggestions = RosterSuggestions.For(Mine(games), ById, Roster(("Ahri", ChampionPriority.Secondary), ("Yasuo", ChampionPriority.Main), ("Zed", ChampionPriority.Main)),
            [], new HashSet<string>(), Now).Where(s => s.Kind is SuggestionKind.Promote or SuggestionKind.Demote).ToList();
        Assert.That(suggestions.Select(s => (s.Kind, s.Champion, s.From, s.To, s.Games, s.Wins)), Is.EqualTo(new[]
        {
            (SuggestionKind.Promote, "Ahri", (ChampionPriority?)ChampionPriority.Secondary, (ChampionPriority?)ChampionPriority.Main, 12, 9),
            (SuggestionKind.Demote, "Yasuo", (ChampionPriority?)ChampionPriority.Main, (ChampionPriority?)ChampionPriority.Secondary, 11, 3),
        }));
        Assert.That(suggestions[0].EntryId, Is.EqualTo(10));

        // Already suggested (or dismissed): not again. Main can't go up; Pocket doesn't go down.
        var seen = suggestions.Select(s => s.Key).ToHashSet();
        Assert.That(RosterSuggestions.For(Mine(games), ById, Roster(("Ahri", ChampionPriority.Secondary), ("Yasuo", ChampionPriority.Main)), [], seen, Now)
            .Where(s => s.Kind is SuggestionKind.Promote or SuggestionKind.Demote), Is.Empty);
        Assert.That(RosterSuggestions.For(Mine(games), ById, Roster(("Ahri", ChampionPriority.Main), ("Yasuo", ChampionPriority.Pocket)), [], new HashSet<string>(), Now)
            .Where(s => s.Kind is SuggestionKind.Promote or SuggestionKind.Demote), Is.Empty);
        Assert.That((RosterSuggestions.Up(ChampionPriority.Learning), RosterSuggestions.Down(ChampionPriority.Learning)), Is.EqualTo(((ChampionPriority?)ChampionPriority.Pocket, (ChampionPriority?)null)));
    }

    [Test]
    public void Champions_played_and_winning_in_a_role_are_suggested_for_that_roles_group_and_lopsided_lanes_for_matchups()
    {
        var games = new List<RiotMatch>();
        var n = 0;
        // Garen in mid: 5 games, 3 won, recent. Ahri (in the roster) against Zed: 4 of 4; against Yasuo: 0 of 4.
        for (var i = 0; i < 5; i++) games.Add(Game(++n, 86, 103, win: i < 3));
        for (var i = 0; i < 4; i++) games.Add(Game(++n, 103, 238, win: true));
        for (var i = 0; i < 4; i++) games.Add(Game(++n, 103, 157, win: false));
        // Long ago: Jinx in mid, 6 games, all won: too old to suggest.
        for (var i = 0; i < 6; i++) games.Add(Game(++n, 222, 238, win: true, start: 1_700_000_000_000 + i));

        var suggestions = RosterSuggestions.For(Mine(games), ById, Roster(("Ahri", ChampionPriority.Main)), [], new HashSet<string>(), Now);
        var add = suggestions.Single(s => s.Kind == SuggestionKind.Add);
        Assert.That((add.Champion, add.Role, add.GroupId, add.Games, add.Wins, add.To), Is.EqualTo(("Garen", (Position?)Position.Middle, (int?)1, 5, 3, (ChampionPriority?)ChampionPriority.Pocket)));
        var matchups = suggestions.Where(s => s.Kind == SuggestionKind.Matchup).OrderBy(s => s.Opponent).ToList();
        Assert.That(matchups.Select(m => (m.Champion, m.Opponent, m.Matchup, m.Games, m.Wins)), Is.EqualTo(new[]
        {
            ("Ahri", "Yasuo", (MatchupKind?)MatchupKind.WeakAgainst, 4, 0),
            ("Ahri", "Zed", (MatchupKind?)MatchupKind.GoodAgainst, 4, 4),
        }));

        // A note for the pair already (any role, either kind): no suggestion. A champion already in the role: none either.
        var noted = new List<Matchup> { new() { ChampionId = "Ahri", OpponentId = "Zed", Kind = MatchupKind.WeakAgainst } };
        var again = RosterSuggestions.For(Mine(games), ById, Roster(("Ahri", ChampionPriority.Main), ("Garen", ChampionPriority.Pocket)), noted, new HashSet<string>(), Now);
        Assert.That(again.Select(s => (s.Kind, s.Opponent)), Is.EqualTo(new[] { (SuggestionKind.Matchup, (string?)"Yasuo") }));

        // No group for the role: nothing to add to.
        var topOnly = new List<RosterGroup> { new() { Id = 2, Name = "Top", Role = Position.Top } };
        Assert.That(RosterSuggestions.For(Mine(games), ById, topOnly, [], new HashSet<string>(), Now), Is.Empty);
    }

    /// <summary>
    /// A support's timeline (version 3) for <see cref="Game"/> with myRole UTILITY: the player (2) and their partner (3)
    /// against the enemy ADC (8) and support (7), everyone in the bottom lane except the player at mid at 6 and 7 minutes.
    /// </summary>
    private static RiotTimeline SupportTimeline(params RiotTimelineEvent[] events)
    {
        var frames = new List<RiotTimelineFrame>();
        for (var m = 0; m <= 16; m++)
        {
            var minute = m;
            frames.Add(new RiotTimelineFrame(m * 60, Enumerable.Range(0, 10).Select(i =>
            {
                var gold = 500 + minute * (i switch { 2 => 300, 3 => 400, 7 => 290, 8 => 380, _ => 300 });
                var cs = minute * (i switch { 3 => 8, 8 => 7, 2 or 7 => 1, _ => 6 });
                var (x, y) = i == 2 && minute is 6 or 7 ? (7_400, 7_400) : (12_400, 2_200);
                return (IReadOnlyList<int>)[gold, cs, minute * 400, Math.Min(18, 1 + minute / 2), x, y];
            }).ToList()));
        }
        return new RiotTimeline(3, "NA1_1", frames, events);
    }

    [Test]
    public void A_supports_report_reads_the_quest_race_the_pair_wards_objective_setup_roams_and_deaths_caught_out()
    {
        var match = Game(1, 412, 157, win: true, myRole: "UTILITY", enemyBottom: 222);
        match = match with { Players = match.Players.Select((p, i) => i == 2 ? p with { Vision = 61, Stats = new RiotPlayerStats(ControlWards: 6, Shield: 4000, HealOnTeammates: 1500, Saves: 2) } : i == 7 ? p with { Vision = 40 } : p).ToList() };
        var timeline = SupportTimeline(
            new RiotTimelineEvent(400, "gone", P: 2, Item: 3865), new RiotTimelineEvent(430, "gone", P: 7, Item: 3865),
            new RiotTimelineEvent(700, "gone", P: 2, Item: 3866), new RiotTimelineEvent(705, "gone", P: 2, Item: 3867),
            new RiotTimelineEvent(820, "buy", P: 7, Item: 3876),                                       // their quest: only the finished item recorded
            new RiotTimelineEvent(100, "ward", P: 2, Ward: "trinket"), new RiotTimelineEvent(200, "ward", P: 2, Ward: "sight"),
            new RiotTimelineEvent(560, "ward", P: 2, Ward: "control"), new RiotTimelineEvent(590, "ward", P: 4, Ward: "trinket"),
            new RiotTimelineEvent(150, "ward", P: 7, Ward: "trinket"), new RiotTimelineEvent(580, "ward", P: 9, Ward: "trinket"),
            new RiotTimelineEvent(300, "unward", P: 2, Ward: "sight"),
            new RiotTimelineEvent(600, "monster", P: 1, Team: 100, Monster: "DRAGON", Sub: "FIRE_DRAGON"),
            new RiotTimelineEvent(480, "monster", P: 6, Team: 200, Monster: "HORDE"), new RiotTimelineEvent(485, "monster", P: 6, Team: 200, Monster: "HORDE"),
            // The roam (5:00 to 8:00): a takedown at mid, and the ADC died meanwhile.
            new RiotTimelineEvent(380, "kill", P: 2, Victim: 9, X: 7_000, Y: 7_600),
            new RiotTimelineEvent(400, "kill", P: 8, Victim: 3, X: 12_500, Y: 2_100),
            // Caught alone in their jungle; killed in a fight (a kill right beside it); killed in a lane.
            new RiotTimelineEvent(1000, "kill", P: 8, Victim: 2, X: 10_500, Y: 7_500),
            new RiotTimelineEvent(1100, "kill", P: 7, Victim: 2, X: 5_000, Y: 9_800), new RiotTimelineEvent(1105, "kill", P: 4, Victim: 7, X: 5_300, Y: 9_700),
            new RiotTimelineEvent(1200, "kill", P: 7, Victim: 2, X: 12_400, Y: 2_400),
            new RiotTimelineEvent(1300, "kill", P: 6, Victim: 2, Assists: [7], X: 5_000, Y: 9_800));

        var report = new LaneReport(match, timeline, 2, LaneReport.OpponentOf(match, 2));
        var support = report.Support!;
        Assert.That((support.Partner, support.EnemyBottom, support.Opponent), Is.EqualTo((3, 8, 7)));
        Assert.That(support.MyQuest, Is.EqualTo(new QuestTimes(400, 700)));
        Assert.That(support.OpponentQuest, Is.EqualTo(new QuestTimes(430, 820)), "the finished item when the steps weren't recorded");
        Assert.That(support.QuestLead, Is.EqualTo(120));
        var at10 = support.PairAt(10)!;
        Assert.That((at10.Gold, at10.TheirGold, at10.GoldLead), Is.EqualTo((8000, 7700, 300)));
        Assert.That((support.WardsPlaced, support.OpponentWardsPlaced, support.WardsCleared), Is.EqualTo((3, 1, 1)));
        Assert.That(support.WardLead[4], Is.EqualTo((240, 1)));
        Assert.That(support.Setups.Select(s => (s.Monster, s.Ours, s.YourWards, s.TeamWards, s.EnemyWards)), Is.EqualTo(new[]
        {
            ("HORDE", false, 0, 0, 0),
            ("DRAGON", true, 1, 2, 1),
        }), "the grubs once; the wards in the 90 s before");
        Assert.That(support.Roams, Is.EqualTo(new[] { new Roam(300, 480, Takedowns: 1, Deaths: 0, Objectives: 0, PartnerDeaths: 1, PartnerCsSwing: 3) }));
        Assert.That(support.Roams[0].Paid, Is.True);
        Assert.That(support.CaughtOut.Select(c => (c.T, c.River, c.By.Count)), Is.EqualTo(new[] { (1000, false, 1), (1300, true, 2) }),
            "not the one in a fight, nor the one in lane");
        Assert.That((support.Vision, support.OpponentVision, support.ControlWards, support.HealShield, support.Saves), Is.EqualTo((61, (int?)40, 6, 5500, 2)));

        // A mid laner has no support report; an older timeline gives the quest but no wards, roams or places.
        Assert.That(new LaneReport(Game(2, 103, 238, win: true), Timeline(), 2, 7).Support, Is.Null);
        var old = new SupportReport(match, timeline with { V = 2, Events = timeline.Events.Where(e => e.K is not ("ward" or "unward")).ToList(),
            Frames = timeline.Frames.Select(f => f with { P = f.P.Select(p => (IReadOnlyList<int>)p.Take(4).ToList()).ToList() }).ToList() }, 2, 7);
        Assert.That((old.HasWards, old.Roams.Count, old.CaughtOut.Count, old.MyQuest.Done), Is.EqualTo((false, 0, 0, (int?)700)));
    }

    [Test]
    public void Support_trends_average_the_games_figures_and_list_the_adcs_played_with()
    {
        var games = new List<(RiotMatch, int)>();
        var reports = new List<SupportReport>();
        for (var i = 0; i < 4; i++)
        {
            var match = Game(i + 1, 412, 157, win: i != 3, myRole: "UTILITY", enemyBottom: 222, partner: i < 3 ? 222 : 86);
            match = match with { Players = match.Players.Select((p, n) => n == 2 ? p with { Vision = 50 + i, Stats = new RiotPlayerStats(ControlWards: 4, KillParticipation: 0.5, Saves: i % 2, QuestInTime: i < 3, VisionPerMinute: 2) } : p).ToList() };
            games.Add((match, 2));
            if (i < 2) reports.Add(new SupportReport(match, SupportTimeline(new RiotTimelineEvent(700, "gone", P: 2, Item: 3866), new RiotTimelineEvent(760, "gone", P: 7, Item: 3866)), 2, 7));
        }
        var trends = new SupportTrends(games, reports);
        Assert.That((trends.Games, trends.Reports, trends.PlacedGames), Is.EqualTo((4, 2, 2)));
        Assert.That((trends.VisionPerMinute, trends.VisionLead, trends.ControlWards, trends.KillParticipation, trends.Saves, trends.QuestInTime),
            Is.EqualTo((2.0, 31.5, 4.0, 0.5, 0.5, 0.75)));
        Assert.That((trends.QuestDone, trends.QuestFirst, trends.PairGoldAt15, trends.RoamsPerGame), Is.EqualTo((700.0, 1.0, 450.0, 1.0)));
        Assert.That(trends.Partners.Select(p => (p.Champion, p.Games, p.Wins, p.GoldLeadAt15)), Is.EqualTo(new[] { (222, 3, 3, 450.0) }), "Garen: one game only");
    }

    [Test]
    public void In_the_bottom_lane_both_enemies_count_for_matchup_suggestions()
    {
        var games = new List<RiotMatch>();
        for (var i = 0; i < 4; i++) games.Add(Game(i + 1, 412, 157, win: true, myRole: "UTILITY", enemyBottom: 222));
        var roster = new List<RosterGroup>
        {
            new() { Id = 3, Name = "Support", Role = Position.Support, Entries = [new RosterEntry { Id = 30, GroupId = 3, ChampionId = "Thresh", Priority = ChampionPriority.Main }] },
        };
        var matchups = RosterSuggestions.For(Mine(games), ById, roster, [], new HashSet<string>(), Now).Where(s => s.Kind == SuggestionKind.Matchup).OrderBy(s => s.Opponent).ToList();
        Assert.That(matchups.Select(m => (m.Champion, m.Opponent, m.Role, m.Matchup)), Is.EqualTo(new[]
        {
            ("Thresh", "Jinx", (Position?)Position.Support, (MatchupKind?)MatchupKind.GoodAgainst),
            ("Thresh", "Yasuo", (Position?)Position.Support, (MatchupKind?)MatchupKind.GoodAgainst),
        }), "the enemy ADC as well as the enemy support");
    }

    /// <summary>
    /// A jungler's timeline (version 4) for <see cref="Game"/> with myRole JUNGLE: everyone in their lane (top 0 and 5,
    /// mid 1 and 6, bottom 3, 4, 8 and 9) and the junglers (2 and 7) in their jungles, except the player at mid at 7
    /// minutes (next to the enemy mid laner) and by the Rift Herald's pit at 14; jungle CS 5 a minute for the player, 4
    /// for the enemy jungler.
    /// </summary>
    private static RiotTimeline JungleTimeline(params RiotTimelineEvent[] events)
    {
        var frames = new List<RiotTimelineFrame>();
        for (var m = 0; m <= 16; m++)
        {
            var minute = m;
            frames.Add(new RiotTimelineFrame(m * 60, Enumerable.Range(0, 10).Select(i =>
            {
                var (x, y) = (i % 5) switch
                {
                    0 => (1_500, 10_000),
                    1 => (7_400, 7_400),
                    3 or 4 => (12_400, 2_200),
                    _ => i == 7 ? (9_000, 6_000) : minute == 7 ? (7_400, 7_600) : minute == 14 ? (5_000, 9_500) : (5_000, 7_000),
                };
                var jungleCs = i == 2 ? minute * 5 : i == 7 ? minute * 4 : 0;
                return (IReadOnlyList<int>)[500 + minute * 300, minute * 6, minute * 400, Math.Min(18, 1 + minute / 2), x, y, jungleCs];
            }).ToList()));
        }
        return new RiotTimeline(4, "NA1_1", frames, events);
    }

    private static readonly RiotTimelineEvent[] JungleEvents =
    [
        new(300, "kill", P: 2, Victim: 5, X: 1_500, Y: 10_000),                     // top: a takedown…
        new(330, "kill", P: 5, Victim: 2, X: 1_600, Y: 10_100),                     // …then died to their top laner: one gank, traded
        new(500, "kill", P: 3, Victim: 8, Assists: [2], X: 12_000, Y: 2_500),       // bottom: an assist, paid
        new(600, "kill", P: 7, Victim: 0, X: 1_500, Y: 10_000),                     // their jungler's gank on top
        new(1_000, "kill", P: 6, Victim: 2, X: 7_000, Y: 7_000),                    // after 14:00: not a gank; mid game
        new(1_600, "kill", P: 2, Victim: 6, X: 9_000, Y: 9_000),                    // late
        new(1_700, "kill", P: 2, Victim: 9),                                        // no place
        new(600, "monster", P: 1, Team: 100, Monster: "DRAGON", Sub: "FIRE_DRAGON", Assists: [2], X: 9_866, Y: 4_414),
        new(480, "monster", P: 7, Team: 200, Monster: "HORDE", X: 4_900, Y: 10_300),
        new(485, "monster", P: 7, Team: 200, Monster: "HORDE", X: 4_900, Y: 10_300),
        new(840, "monster", P: 1, Team: 100, Monster: "RIFTHERALD", X: 4_900, Y: 10_300),
    ];

    private static RiotMatch JungleGame(long number, int v = RiotMatch.Format)
    {
        var match = Game(number, 64, 1002, win: true, myRole: "JUNGLE");
        return match with
        {
            V = v,
            Players = match.Players.Select((p, i) => i switch
            {
                2 => p with { Stats = new RiotPlayerStats(EnemyJungle: 12, Scuttles: 2, BuffsStolen: 1, EpicOnSpawn: 1, EarlyGankKills: 2) },
                7 => p with { Stats = new RiotPlayerStats(EnemyJungle: 4, Scuttles: 1) },
                _ => p,
            }).ToList(),
        };
    }

    [Test]
    public void A_junglers_report_reads_jungle_cs_both_junglers_ganks_the_epic_monsters_and_the_camps()
    {
        var match = JungleGame(1);
        var report = new LaneReport(match, JungleTimeline(JungleEvents), 2, LaneReport.OpponentOf(match, 2));
        var jungle = report.Jungle!;
        Assert.That(jungle.Opponent, Is.EqualTo(7));
        Assert.That(jungle.Snapshots.Select(s => (s.Minute, s.Cs, s.OpponentCs)), Is.EqualTo(new[] { (4, 20, (int?)16), (10, 50, (int?)40), (15, 75, (int?)60) }));
        Assert.That(jungle.MyGanks, Is.EqualTo(new[]
        {
            new Gank(300, RiftLane.Top, 1, true),
            new Gank(420, RiftLane.Mid, 0, false),
            new Gank(500, RiftLane.Bot, 1, false),
        }), "the kill and death on top within 45 s are one gank; seen at mid by their mid laner; the assist on bottom");
        Assert.That(jungle.MyGanks.Select(g => g.Outcome), Is.EqualTo(new[] { GankOutcome.Traded, GankOutcome.Nothing, GankOutcome.Takedown }));
        Assert.That(jungle.TheirGanks, Is.EqualTo(new[] { new Gank(600, RiftLane.Top, 1, false) }));
        Assert.That(jungle.Epics, Is.EqualTo(new[]
        {
            new EpicTake("HORDE", 480, Ours: false, You: false, Near: false, Count: 2),
            new EpicTake("DRAGON", 600, Ours: true, You: true, Near: true),
            new EpicTake("RIFTHERALD", 840, Ours: true, You: false, Near: true),
        }), "the grubs once; you helped with the dragon; by the pit for the Herald");
        Assert.That((jungle.HasStats, jungle.EnemyCamps, jungle.OpponentEnemyCamps, jungle.Scuttles, jungle.BuffsStolen, jungle.EpicOnSpawn),
            Is.EqualTo((true, 12, (int?)4, 2, 1, 1)));

        // A mid laner has no jungle report; an older game has no jungle figures, and a version 2 timeline no places.
        Assert.That(new LaneReport(Game(2, 103, 238, win: true), Timeline(), 2, 7).Jungle, Is.Null);
        Assert.That(new JungleReport(JungleGame(3, v: 4), JungleTimeline(JungleEvents), 2, 7).HasStats, Is.False);
        var unplaced = JungleTimeline(JungleEvents) with { V = 2 };
        Assert.That(new JungleReport(match, unplaced, 2, 7).MyGanks.Any(g => g.Outcome == GankOutcome.Nothing), Is.False);
    }

    [Test]
    public void Lanes_are_read_from_places_on_the_rift()
    {
        Assert.That(JungleReport.LaneAt(1_500, 10_000), Is.EqualTo(RiftLane.Top));
        Assert.That(JungleReport.LaneAt(4_000, 13_000), Is.EqualTo(RiftLane.Top));
        Assert.That(JungleReport.LaneAt(7_400, 7_400), Is.EqualTo(RiftLane.Mid));
        Assert.That(JungleReport.LaneAt(12_400, 2_200), Is.EqualTo(RiftLane.Bot));
        Assert.That(JungleReport.LaneAt(13_000, 5_000), Is.EqualTo(RiftLane.Bot));
        Assert.That(JungleReport.LaneAt(5_000, 7_000), Is.Null, "the jungle");
        Assert.That(JungleReport.LaneAt(1_000, 1_000), Is.Null, "the blue base");
        Assert.That(JungleReport.LaneAt(13_800, 13_800), Is.Null, "the red base");
        Assert.That(JungleReport.LaneAt(0, 0), Is.Null, "no place");
    }

    [Test]
    public void Jungle_trends_average_the_reports_and_the_games_figures()
    {
        var games = new List<(RiotMatch, int)> { (JungleGame(1), 2), (JungleGame(2), 2), (JungleGame(3, v: 4), 2) };
        var reports = games.Take(2).Select(g => new JungleReport(g.Item1, JungleTimeline(JungleEvents), 2, 7)).ToList();
        var trends = new JungleTrends(games, reports);
        Assert.That((trends.Games, trends.Reports, trends.StatGames), Is.EqualTo((3, 2, 2)));
        Assert.That((trends.ClearLead, trends.CsLeadAt10, trends.GanksPerGame, trends.TheirGanksPerGame), Is.EqualTo((4.0, 10.0, 3.0, 1.0)));
        Assert.That(trends.GanksPaid, Is.EqualTo(1.0 / 3).Within(0.001));
        Assert.That(trends.ByLane, Is.EqualTo(new[] { new LaneGanks(RiftLane.Top, 2, 0), new LaneGanks(RiftLane.Mid, 2, 0), new LaneGanks(RiftLane.Bot, 2, 2) }));
        Assert.That(trends.Outcomes[GankOutcome.Traded], Is.EqualTo(2));
        Assert.That(trends.Dragons, Is.EqualTo((1.0, 1.0, 2)));
        Assert.That(trends.Grubs, Is.EqualTo((0.0, 0.0, 2)), "two takes of two grubs each, both theirs");
        Assert.That((trends.EnemyCamps, trends.CampsLost, trends.Scuttles, trends.BuffsStolen, trends.EpicOnSpawn, trends.EarlyGankKills),
            Is.EqualTo((12.0, 4.0, 2.0, 1.0, 1.0, 2.0)));
    }

    [Test]
    public void Map_marks_place_deaths_and_takedowns_by_phase()
    {
        var match = JungleGame(1);
        var marks = new MapMarks(match, JungleTimeline(JungleEvents), 2);
        Assert.That(marks.HasPlaces, Is.True);
        Assert.That(marks.Deaths.Select(m => (m.T, m.X, m.Y, m.Phase)), Is.EqualTo(new[] { (330, 1_600, 10_100, GamePhase.Early), (1_000, 7_000, 7_000, GamePhase.Mid) }));
        Assert.That(marks.Takedowns.Select(m => (m.T, m.Phase)), Is.EqualTo(new[] { (300, GamePhase.Early), (500, GamePhase.Early), (1_600, GamePhase.Late) }),
            "the kill with no place left out");
        Assert.That(marks.Deaths.All(m => m.MatchId == match.Id));

        Assert.That(new[] { MapMarks.Phase(12, 400), MapMarks.Phase(12, 420), MapMarks.Phase(12, 900) }, Is.EqualTo(new[] { GamePhase.Early, GamePhase.Mid, GamePhase.Late }));
        Assert.That(new[] { MapMarks.Phase(11, 839), MapMarks.Phase(11, 840), MapMarks.Phase(11, 1_500) }, Is.EqualTo(new[] { GamePhase.Early, GamePhase.Mid, GamePhase.Late }));
        Assert.That(MapMarks.Bounds(11), Is.EqualTo((-120, -120, 14_870, 14_980)));
        Assert.That(MapMarks.Bounds(12), Is.EqualTo((-28, -19, 12_849, 12_858)));
        Assert.That(new MapMarks(match, JungleTimeline(JungleEvents) with { V = 2 }, 2).HasPlaces, Is.False);
    }
}
