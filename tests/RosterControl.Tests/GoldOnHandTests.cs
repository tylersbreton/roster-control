using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>Gold on hand through a game: the line between Riot's minute figures, what each purchase cost, trips and deaths flagged.</summary>
public class GoldOnHandTests
{
    private static ItemInfo Item(int id, string name, int gold, ItemTier tier, params int[] from) =>
        new(id.ToString(), name, "", "", gold, [], from.Select(f => f.ToString()).ToList(), [], $"{id}.png", true, true, tier);

    private static readonly Dictionary<int, ItemInfo> Items = new[]
    {
        Item(1036, "Long Sword", 350, ItemTier.Basic),
        Item(2003, "Health Potion", 50, ItemTier.Consumable),
        Item(3067, "Kindlegem", 800, ItemTier.Basic),
        Item(3133, "Caulfield's Warhammer", 1100, ItemTier.Epic, 1036, 1036),
        Item(3071, "Black Cleaver", 3000, ItemTier.Legendary, 3133, 3067),
    }.ToDictionary(i => int.Parse(i.Id));

    private static ItemInfo? Find(int id) => Items.GetValueOrDefault(id);

    /// <summary>Frames for player 0 (total gold, gold on hand) a minute apart; everyone else has nothing.</summary>
    private static RiotTimeline Timeline(int v, (int Total, int OnHand)[] frames, params RiotTimelineEvent[] events) =>
        new(v, "NA1_1", frames.Select((f, m) => new RiotTimelineFrame(m * 60, Enumerable.Range(0, 10).Select(i => i == 0
            ? (IReadOnlyList<int>)[f.Total, 0, 0, 1, 0, 0, 0, f.OnHand]
            : [0, 0, 0, 1, 0, 0, 0, 0]).ToList())).ToList(), events);

    [Test]
    public void The_line_meets_each_minute_and_a_finished_part_costs_less_with_the_parts_held()
    {
        var timeline = Timeline(5, [(500, 500), (600, 200), (1200, 800), (1500, 350), (1800, 650)],
            new RiotTimelineEvent(10, "buy", P: 0, Item: 1036),
            new RiotTimelineEvent(10, "buy", P: 0, Item: 2003),
            new RiotTimelineEvent(150, "kill", P: 5, Victim: 0, Assists: []),
            new RiotTimelineEvent(170, "buy", P: 0, Item: 3133));
        var purse = GoldOnHand.For(timeline, 0, Find)!;

        Assert.That(purse.Points.Where(p => p.Measured).Select(p => (p.T, p.Gold)), Is.EqualTo(new[] { (0, 500), (60, 200), (120, 800), (180, 350), (240, 650) }));
        // 2:00 had 800 and earned 300 that minute: half of it by 2:30.
        Assert.That(purse.At(150), Is.EqualTo(950));
        Assert.That(purse.At(10), Is.EqualTo(117), "after the starting items (a sixth of the minute's 100 earned by then)");

        Assert.That(purse.Stops, Has.Count.EqualTo(2));
        var (start, trip) = (purse.Stops[0], purse.Stops[1]);
        Assert.That((start.IsStart, start.Items, start.Spent, start.Before, start.After), Is.EqualTo((true, new[] { 1036, 2003 }, 400, 517, 117)));
        // The Long Sword held: Caulfield's costs 1,100 less 350.
        Assert.That((trip.IsStart, trip.Spent, trip.Before, trip.After), Is.EqualTo((false, 750, 1050, 300)));
        Assert.That(start.LeftGold, Is.False, "the start never counts");

        var death = purse.Deaths.Single();
        Assert.That((death.T, death.Gold, death.NextItem, death.NextCost, death.Holding), Is.EqualTo((150, 950, (int?)3133, (int?)750, true)));
    }

    [Test]
    public void An_undo_takes_the_buy_back_with_its_gold_and_parts()
    {
        var timeline = Timeline(5, [(500, 500), (1500, 1150), (1600, 1000)],
            new RiotTimelineEvent(10, "buy", P: 0, Item: 1036),
            new RiotTimelineEvent(100, "buy", P: 0, Item: 3133),
            new RiotTimelineEvent(101, "undo", P: 0, Item: 3133),
            new RiotTimelineEvent(102, "buy", P: 0, Item: 1036));
        var purse = GoldOnHand.For(timeline, 0, Find)!;

        var trip = purse.Stops.Single(s => !s.IsStart);
        Assert.That((trip.Items, trip.Spent), Is.EqualTo((new[] { 1036 }, 350)), "the undone Caulfield's isn't counted");
        Assert.That(purse.Points.Last().Gold, Is.EqualTo(1000));
        Assert.That(purse.Points.All(p => p.Gold >= 0));
    }

    [Test]
    public void A_trip_leaving_enough_for_the_next_item_is_flagged()
    {
        // 3:20: only a potion, with about 1,430 on hand; 6:40 the Kindlegem (800).
        var timeline = Timeline(5, [(500, 500), (900, 900), (1300, 1300), (1700, 1650), (2100, 2050), (2500, 2450), (2900, 2850), (3300, 2450)],
            new RiotTimelineEvent(200, "buy", P: 0, Item: 2003),
            new RiotTimelineEvent(400, "buy", P: 0, Item: 3067));
        var purse = GoldOnHand.For(timeline, 0, Find)!;

        var potion = purse.Stops[0];
        Assert.That((potion.NextItem, potion.NextCost, potion.LeftGold), Is.EqualTo(((int?)3067, (int?)800, true)));
        Assert.That(purse.Stops[1].LeftGold, Is.False, "nothing bought after it");

        var trends = new PurseTrends([purse]);
        Assert.That((trends.Trips, trends.TripsLeavingGold, trends.Deaths), Is.EqualTo((2, 1, 0)));
        Assert.That(trends.HoldingShare, Is.NaN);
    }

    [Test]
    public void Older_timelines_have_no_gold_on_hand()
    {
        var timeline = Timeline(4, [(500, 500), (900, 900)]);
        Assert.That(GoldOnHand.For(timeline, 0, Find), Is.Null);
        Assert.That(GoldOnHand.For(Timeline(5, [(500, 500)]), -1, Find), Is.Null);
    }
}
