using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>The home-screen widgets' numbers: today's games and LP, and the snapshot the native widgets read.</summary>
public class HomeWidgetTests
{
    private const string Me = "me";
    private static readonly DateOnly Today = new(2026, 12, 5);
    private static readonly DateTimeOffset Midnight = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly RiotRank Solo = new("RANKED_SOLO_5x5", "GOLD", "II", 80, 20, 18);
    private static readonly RiotRank Flex = new("RANKED_FLEX_SR", "SILVER", "I", 12, 5, 5);

    private static RiotMatch Game(int n, bool win, DateTimeOffset at, int queue = RiotQueues.RankedSolo, bool remake = false, string puuid = Me) => new(
        RiotMatch.Format, $"NA1_{n}", "na1", queue, 11, "CLASSIC", "16.23.1", "16.23", at.ToUnixTimeMilliseconds(), 1800, remake,
        [new RiotTeam(100, win, []), new RiotTeam(200, !win, [])],
        [new RiotPlayer(puuid, "Me", "NA1", 100, "MIDDLE", 103, win, 5, 2, 7, 15, 180, 12000, 20000, 15000, 30, [], [], null)]);

    private static RiotHistory History(IReadOnlyList<RiotRank> ranks, params RiotMatch[] games) =>
        new(new RiotAccount("na1", Me, "Me", "NA1"), games, ranks, [], null, 0, null);

    private static RankSnapshot Snap(string queue, int lp, DateTimeOffset at) => new(Me, queue, "GOLD", "II", lp, 0, 0, at);

    [Test]
    public void Today_counts_every_queue_but_remakes_and_LP_in_the_main_ranked_queue()
    {
        var history = History([Solo, Flex],
            Game(1, true, Midnight.AddHours(1)),
            Game(2, false, Midnight.AddHours(3), queue: RiotQueues.NormalDraft),
            Game(3, true, Midnight.AddHours(4), remake: true),
            Game(4, true, Midnight.AddHours(-2)),                       // yesterday
            Game(5, true, Midnight.AddHours(5), puuid: "someone else")); // not the player's
        var snapshots = new[] { Snap("RANKED_SOLO_5x5", 60, Midnight.AddHours(-1)), Snap("RANKED_SOLO_5x5", 80, Midnight.AddHours(2)) };

        var day = HomeWidgetDay.For(history, snapshots, Me, Today, TimeZoneInfo.Utc);
        Assert.That((day.Wins, day.Losses, day.Games), Is.EqualTo((1, 1, 2)));
        Assert.That(day.Lp, Is.EqualTo(20));
        Assert.That(day.LpSpansEarlier, Is.False, "the check before it came after yesterday's game");
        Assert.That(day.Rank, Is.EqualTo(Solo));
    }

    [Test]
    public void Today_says_when_its_LP_covers_games_from_before_midnight()
    {
        // Last check yesterday morning; a game last night and one this morning; then the rank: +40 over both.
        var history = History([Solo], Game(1, true, Midnight.AddHours(-4)), Game(2, true, Midnight.AddHours(1)));
        var snapshots = new[] { Snap("RANKED_SOLO_5x5", 40, Midnight.AddHours(-14)), Snap("RANKED_SOLO_5x5", 80, Midnight.AddHours(2)) };
        var day = HomeWidgetDay.For(history, snapshots, Me, Today, TimeZoneInfo.Utc);
        Assert.That((day.Lp, day.LpSpansEarlier), Is.EqualTo(((int?)40, true)));
        Assert.That((day.Wins, day.Losses), Is.EqualTo((1, 0)), "last night's game isn't today's");
    }

    [Test]
    public void Without_a_Solo_rank_the_widget_follows_Flex_and_without_checks_there_is_no_LP()
    {
        var history = History([Flex], Game(1, true, Midnight.AddHours(1), queue: RiotQueues.RankedFlex));
        Assert.That(HomeWidgetDay.RankQueue(history), Is.EqualTo("RANKED_FLEX_SR"));
        var day = HomeWidgetDay.For(history, [], Me, Today, TimeZoneInfo.Utc);
        Assert.That(day.Rank, Is.EqualTo(Flex));
        Assert.That(day.Lp, Is.Null, "no LP history yet");

        var seen = HomeWidgetDay.For(history, [Snap("RANKED_FLEX_SR", 12, Midnight.AddHours(2))], Me, Today, TimeZoneInfo.Utc);
        Assert.That(seen.Lp, Is.EqualTo(0), "the first check today: no change seen yet");
        Assert.That(HomeWidgetDay.RankQueue(History([])), Is.EqualTo("RANKED_SOLO_5x5"), "unranked: Solo/Duo");
    }

    [Test]
    public void The_snapshot_reads_back_and_ignores_what_it_doesnt_know()
    {
        var snapshot = new HomeWidgetSnapshot
        {
            UpdatedAt = new DateTimeOffset(2026, 12, 5, 15, 42, 10, 123, TimeSpan.FromHours(-5)),
            Day = "2026-12-05",
            Connected = true,
            Account = "Me#NA1",
            Today = new HomeWidgetToday(3, 1, "3W 1L", "+38 LP", 1, null, "Gold II, 80 LP", "GOLD", "Solo/Duo", "4 games today"),
            Goals = [new HomeWidgetGoal("g1", "At most 3 games a day", "Kept today (2 games)", 1, true, "Habit", "Kept today (0 games)", 1, true)],
            Texts = new HomeWidgetTexts(Today: "Today", Goals: "Goals"),
        };
        var json = snapshot.ToJson();
        Assert.That(json, Does.Contain("\"version\":1").And.Contain("\"lpSign\":1").And.Contain("\"newDayProgress\":\"Kept today (0 games)\""));
        Assert.That(json, Does.Not.Contain("lpNote"), "nothing to explain: left out");
        var back = HomeWidgetSnapshot.FromJson(json.Replace("{\"version\":1", "{\"version\":1,\"somethingNew\":true"))!;
        Assert.That(back.Today, Is.EqualTo(snapshot.Today));
        Assert.That(back.Goals, Is.EqualTo(snapshot.Goals));
        Assert.That(back.UpdatedAt, Is.EqualTo(snapshot.UpdatedAt));
        Assert.That(HomeWidgetSnapshot.FromJson("not json"), Is.Null);
    }
}
