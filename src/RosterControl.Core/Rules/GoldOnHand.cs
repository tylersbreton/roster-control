using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>A point on the gold on hand line: Riot's own figure (<see cref="Measured"/>, once a minute) or an estimate between them.</summary>
public sealed record PursePoint(int T, int Gold, bool Measured);

/// <summary>
/// A trip to the shop: the items bought within <see cref="GoldOnHand.TripGap"/> of each other, the gold on hand before
/// and after, and what they cost (a finished item costs less when its parts were already held). <see cref="NextItem"/>
/// and <see cref="NextCost"/>: the next item bought on a later trip (not a potion, ward or trinket) and what it cost then.
/// </summary>
public sealed record PurseStop(int T, int End, int Before, int After, IReadOnlyList<int> Items, int Spent, int? NextItem, int? NextCost)
{
    /// <summary>The starting items: bought before <see cref="GoldOnHand.StartSeconds"/>.</summary>
    public bool IsStart => T < GoldOnHand.StartSeconds;

    /// <summary>Left the shop with enough on hand for the next item bought (it could have been bought then).</summary>
    public bool LeftGold => !IsStart && NextCost is { } cost && cost > 0 && After >= cost;
}

/// <summary>A death: when, the gold on hand then, and the next item bought afterwards with what it cost.</summary>
public sealed record PurseDeath(int T, int Gold, int? NextItem, int? NextCost)
{
    /// <summary>Died holding enough for the next item bought.</summary>
    public bool Holding => NextCost is { } cost && cost > 0 && Gold >= cost;
}

/// <summary>
/// A player's gold on hand through a game (timeline version 5): Riot's figure each minute, and between them the gold
/// earned that minute spread evenly, less each purchase when it was made. A purchase costs the item's price less the parts
/// already held (followed from the buys, sales and undos); the gold that doesn't add up (a sale, a bounty, rounding) is
/// put in so the line meets Riot's next figure. Also the trips to the shop and the deaths, each with the next item bought,
/// so a death or a trip holding enough for it can be flagged.
/// </summary>
public sealed class GoldOnHand
{
    /// <summary>Buys this close (seconds) to the last one are the same trip.</summary>
    public const int TripGap = 60;

    /// <summary>Buys before this (seconds) are the starting items.</summary>
    public const int StartSeconds = 90;

    private GoldOnHand(IReadOnlyList<PursePoint> points, IReadOnlyList<PurseStop> stops, IReadOnlyList<PurseDeath> deaths)
    {
        Points = points;
        Stops = stops;
        Deaths = deaths;
    }

    /// <summary>The line, in time order; two points at the same time for a purchase (before and after).</summary>
    public IReadOnlyList<PursePoint> Points { get; }

    public IReadOnlyList<PurseStop> Stops { get; }
    public IReadOnlyList<PurseDeath> Deaths { get; }

    /// <summary>The gold on hand at a time, read off the line (the later value where it drops at a purchase).</summary>
    public int At(int t)
    {
        var points = Points;
        if (points.Count == 0) return 0;
        if (t <= points[0].T) return points[0].Gold;
        for (var i = points.Count - 1; i >= 0; i--)
        {
            if (points[i].T > t) continue;
            if (i + 1 >= points.Count || points[i + 1].T == points[i].T) return points[i].Gold;
            var (a, b) = (points[i], points[i + 1]);
            return (int)Math.Round(a.Gold + (b.Gold - a.Gold) * (double)(t - a.T) / (b.T - a.T));
        }
        return points[^1].Gold;
    }

    /// <summary>The line for a player (0-9), or null before timeline version 5 (no gold on hand) or without frames.</summary>
    /// <param name="item">An item by id, from the game data (its price and parts).</param>
    public static GoldOnHand? For(RiotTimeline timeline, int player, Func<int, ItemInfo?> item)
    {
        var frames = timeline.Frames.OrderBy(f => f.T).ToList();
        if (timeline.V < 5 || frames.Count == 0 || player < 0 || frames.Any(f => f.OnHand(player) is null)) return null;
        var events = timeline.Events.Where(e => e.P == player && e.K is "buy" or "sell" or "undo").OrderBy(e => e.T).ToList();

        // What each event did to the gold, following what was held.
        var held = new List<int>();
        var buys = new List<(int Item, List<int> Used, int Price, RiotTimelineEvent Event)>();
        var deltas = new Dictionary<RiotTimelineEvent, int>(ReferenceEqualityComparer.Instance);
        var sells = new HashSet<RiotTimelineEvent>(ReferenceEqualityComparer.Instance);
        var undone = new HashSet<RiotTimelineEvent>(ReferenceEqualityComparer.Instance);
        foreach (var e in events)
        {
            switch (e.K)
            {
                case "buy":
                {
                    var used = new List<int>();
                    var info = item(e.Item);
                    if (info is not null) Use(info, held, used, item, 0);
                    var price = Math.Max(0, (info?.TotalGold ?? 0) - used.Sum(u => item(u)?.TotalGold ?? 0));
                    held.Add(e.Item);
                    buys.Add((e.Item, used, price, e));
                    deltas[e] = -price;
                    break;
                }
                case "sell":
                    held.Remove(e.Item);
                    sells.Add(e);
                    deltas[e] = 0;
                    break;
                case "undo" when e.Item > 0:
                {
                    // Taking back a buy: the item goes, its parts come back, and so does the gold.
                    var i = buys.FindLastIndex(b => b.Item == e.Item && !undone.Contains(b.Event));
                    if (i < 0) { deltas[e] = 0; break; }
                    var b = buys[i];
                    undone.Add(b.Event);
                    held.Remove(b.Item);
                    held.AddRange(b.Used);
                    deltas[e] = b.Price;
                    break;
                }
                case "undo":
                    // Taking back a sale: the item comes back (the gold it fetched goes in the correction).
                    if (e.After > 0) held.Add(e.After);
                    sells.Add(e);
                    deltas[e] = 0;
                    break;
            }
        }

        // The line, a minute at a time.
        var points = new List<PursePoint>();
        for (var f = 0; f < frames.Count; f++)
        {
            var (start, had) = (frames[f].T, frames[f].OnHand(player)!.Value);
            points.Add(new PursePoint(start, had, true));
            if (f + 1 >= frames.Count) break;
            var (end, next) = (frames[f + 1].T, frames[f + 1].OnHand(player)!.Value);
            var span = Math.Max(1, end - start);
            var last = f + 2 >= frames.Count;
            var inside = events.Where(e => e.T >= start && (e.T < end || (last && e.T <= end))).ToList();
            var earned = frames[f + 1].Gold(player) - frames[f].Gold(player);
            var correction = next - (had + earned + inside.Sum(e => deltas[e]));
            // A sale's gold lands when it was sold; anything else is spread over the minute.
            var atSale = correction > 0 ? inside.FirstOrDefault(sells.Contains) : null;
            var rate = (earned + (atSale is null ? correction : 0)) / (double)span;
            double value = had;
            var at = start;
            foreach (var e in inside)
            {
                value += rate * (e.T - at);
                at = e.T;
                if (ReferenceEquals(e, atSale)) value += correction;
                var delta = deltas[e];
                if (delta == 0 && !ReferenceEquals(e, atSale)) continue;
                // A purchase needs the gold for it: the estimate is lifted to its price if it fell short.
                if (delta < 0 && value < -delta) value = -delta;
                points.Add(new PursePoint(e.T, (int)Math.Round(value), false));
                value = Math.Max(0, value + delta);
                points.Add(new PursePoint(e.T, (int)Math.Round(value), false));
            }
        }
        var line = new GoldOnHand(points, [], []);

        // Trips to the shop and deaths, each with the next item bought on a later trip.
        var kept = buys.Where(b => !undone.Contains(b.Event)).ToList();
        bool Counts(int id) => item(id)?.Tier is not (ItemTier.Consumable or ItemTier.Trinket) && item(id) is not null;
        (int? Item, int? Cost) NextAfter(int t)
        {
            foreach (var b in kept)
                if (b.Event.T > t && Counts(b.Item)) return (b.Item, b.Price);
            return (null, null);
        }
        var stops = new List<PurseStop>();
        var group = new List<(int Item, List<int> Used, int Price, RiotTimelineEvent Event)>();
        void Close()
        {
            if (group.Count == 0) return;
            var (from, to) = (group[0].Event.T, group[^1].Event.T);
            var before = points.FirstOrDefault(p => p.T == from && !p.Measured)?.Gold ?? line.At(from);
            var after = points.LastOrDefault(p => p.T == to && !p.Measured)?.Gold ?? line.At(to);
            var (next, cost) = NextAfter(to + TripGap);
            stops.Add(new PurseStop(from, to, before, after, group.Select(g => g.Item).ToList(), group.Sum(g => g.Price), next, cost));
            group.Clear();
        }
        foreach (var b in kept)
        {
            if (group.Count > 0 && b.Event.T - group[^1].Event.T > TripGap) Close();
            group.Add(b);
        }
        Close();
        var deaths = timeline.Events.Where(e => e.K == "kill" && e.Victim == player).OrderBy(e => e.T)
            .Select(e => { var (next, cost) = NextAfter(e.T); return new PurseDeath(e.T, line.At(e.T), next, cost); }).ToList();
        return new GoldOnHand(points, stops, deaths);
    }

    /// <summary>The parts of an item that were held, taken out (looking into a missing part's own parts).</summary>
    private static void Use(ItemInfo info, List<int> held, List<int> used, Func<int, ItemInfo?> item, int depth)
    {
        if (depth > 4) return;
        foreach (var part in info.From)
        {
            if (!int.TryParse(part, out var id)) continue;
            if (held.Remove(id)) used.Add(id);
            else if (item(id) is { } inner) Use(inner, held, used, item, depth + 1);
        }
    }
}

/// <summary>
/// Gold on hand over several games: deaths holding enough for the next item, trips to the shop leaving enough for it, and
/// the average gold on hand at a death.
/// </summary>
public sealed class PurseTrends
{
    public PurseTrends(IReadOnlyList<GoldOnHand> games)
    {
        Games = games.Count;
        var deaths = games.SelectMany(g => g.Deaths).ToList();
        var trips = games.SelectMany(g => g.Stops).Where(s => !s.IsStart).ToList();
        Deaths = deaths.Count;
        DeathsHolding = deaths.Count(d => d.Holding);
        AtDeath = deaths.Count == 0 ? double.NaN : deaths.Average(d => (double)d.Gold);
        Trips = trips.Count;
        TripsLeavingGold = trips.Count(t => t.LeftGold);
        LeftAfterTrip = trips.Count == 0 ? double.NaN : trips.Average(t => (double)t.After);
    }

    public int Games { get; }
    public int Deaths { get; }
    public int DeathsHolding { get; }
    /// <summary>Average gold on hand at a death; NaN without deaths.</summary>
    public double AtDeath { get; }
    public int Trips { get; }
    public int TripsLeavingGold { get; }
    /// <summary>Average gold left on hand after a trip to the shop; NaN without trips.</summary>
    public double LeftAfterTrip { get; }
    public double HoldingShare => Deaths == 0 ? double.NaN : (double)DeathsHolding / Deaths;
    public double LeavingShare => Trips == 0 ? double.NaN : (double)TripsLeavingGold / Trips;
}
