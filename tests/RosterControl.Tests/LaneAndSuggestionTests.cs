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
    private static RiotMatch Game(long number, int mine, int theirs, bool win, string myRole = "MIDDLE", int duration = 1800, long start = 0)
    {
        var players = new List<RiotPlayer>();
        var swap = Array.IndexOf(Roles, myRole);
        for (var i = 0; i < 10; i++)
        {
            var team = i < 5 ? 100 : 200;
            // The player (2) and their opponent (7) take myRole; whoever had it plays mid.
            var role = i % 5 == 2 ? myRole : i % 5 == swap ? "MIDDLE" : Roles[i % 5];
            var champion = i == 2 ? mine : i == 7 ? theirs : i == 6 ? 64 : 1000 + i;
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
}
