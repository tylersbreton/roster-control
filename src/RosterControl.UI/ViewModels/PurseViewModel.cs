using System.Globalization;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// A game's gold on hand chart (timeline version 5): your line falling at each trip to the shop, your lane opponent's
/// beside it, the shops' items along the top, your kills, assists and deaths on the line, epic monsters and towers along
/// the bottom, and the deaths and trips holding enough for the next item you bought flagged and counted under it.
/// </summary>
public sealed class PurseViewModel
{
    private PurseViewModel(GameDataSnapshot game, RiotMatch match, GoldOnHand mine, GoldOnHand? theirs, string? opponentName,
        IReadOnlyList<GameEvent> events, Func<int, string?> name)
    {
        string Clock(int t) => GameTimelineViewModel.Clock(t);
        string Gold(int g) => g.ToString("N0", L.Culture);
        ItemInfo? Item(int id) => game.Item(id.ToString(CultureInfo.InvariantCulture));
        string ItemName(int? id) => id is { } i && Item(i) is { } info ? info.Name : L.T("Item");

        Points = mine.Points.Select(p => new TrendPoint(p.T, p.Gold,
            p.Measured ? L.F("{0} · {1} gold on hand", Clock(p.T), Gold(p.Gold)) : L.F("{0} · about {1} gold on hand", Clock(p.T), Gold(p.Gold)))).ToList();
        ComparePoints = theirs?.Points.Select(p => new TrendPoint(p.T, p.Gold, "")).ToList() ?? [];

        // Trips to the shop: the best item bought shows its icon.
        static int Rank(ItemInfo? i) => i?.Tier switch { ItemTier.Legendary => 4, ItemTier.Boots => 3, ItemTier.Epic => 2, ItemTier.Starter => 1, _ => 0 };
        Stops = mine.Stops.Select(s =>
        {
            var best = s.Items.Select(Item).Where(i => i is not null && Rank(i) > 0).MaxBy(Rank);
            var names = string.Join(", ", s.Items.Select(i => ItemName(i)));
            var text = s.IsStart
                ? L.F("{0} · Starting items: {1}", Clock(s.T), names)
                : L.F("{0} · Bought {1} · {2} spent · {3} → {4} on hand", Clock(s.T), names, Gold(s.Spent), Gold(s.Before), Gold(s.After));
            if (s.LeftGold) text += " · " + L.F("left with enough for {0} ({1})", ItemName(s.NextItem), Gold(s.NextCost!.Value));
            return new PurseStopMark(s.T, s.Before, best is null ? null : AssetUrls.Item(game.Version, best.Id), text, s.LeftGold);
        }).ToList();

        // Your kills, assists and deaths on the line; objectives along the bottom.
        string Who(int player) => name(player) ?? L.T("a minion or tower");
        string Team(bool ours) => ours ? L.T("your team") : L.T("their team");
        var deaths = mine.Deaths.ToDictionary(d => d.T, d => d);
        var marks = new List<PurseMark>();
        foreach (var e in events)
        {
            var gold = mine.At(e.T);
            switch (e.Kind)
            {
                case GameEventKind.Kill:
                    marks.Add(new PurseMark(e.T, gold, EventShape.Dot, true, L.F("{0} · You killed {1} · {2} on hand", Clock(e.T), Who(e.Player), Gold(gold))));
                    break;
                case GameEventKind.Assist:
                    marks.Add(new PurseMark(e.T, gold, EventShape.Ring, true, L.F("{0} · Assist on {1} · {2} on hand", Clock(e.T), Who(e.Player), Gold(gold))));
                    break;
                case GameEventKind.Death:
                    var holding = deaths.TryGetValue(e.T, out var d) && d.Holding;
                    var text = L.F("{0} · Killed by {1} · {2} on hand", Clock(e.T), Who(e.Player), Gold(gold));
                    if (holding) text += " · " + L.F("enough for {0} ({1})", ItemName(d!.NextItem), Gold(d.NextCost!.Value));
                    marks.Add(new PurseMark(e.T, gold, EventShape.Cross, false, text, holding));
                    break;
                case GameEventKind.Monster:
                    marks.Add(new PurseMark(e.T, 0, EventShape.Diamond, e.Ours, L.F("{0} · {1} · {2}", Clock(e.T), GameTimelineViewModel.MonsterText(e.Monster ?? ""), Team(e.Ours)),
                        OnStrip: true, Big: e.Monster is "BARON_NASHOR" or "ELDER_DRAGON" or "ATAKHAN"));
                    break;
                case GameEventKind.Tower:
                    marks.Add(new PurseMark(e.T, 0, EventShape.Square, e.Ours, L.F("{0} · Tower · {1}", Clock(e.T), Team(e.Ours)), OnStrip: true));
                    break;
                case GameEventKind.Inhibitor:
                    marks.Add(new PurseMark(e.T, 0, EventShape.Square, e.Ours, L.F("{0} · Inhibitor · {1}", Clock(e.T), Team(e.Ours)), OnStrip: true, Big: true));
                    break;
            }
        }
        Marks = marks;
        Duration = Math.Max(60, match.Duration);

        Legend = theirs is not null && opponentName is not null
            ? L.F("Gold line: you; grey line: {0}. Between Riot's once-a-minute figures the line is an estimate.", opponentName)
            : L.T("Between Riot's once-a-minute figures the line is an estimate.");
        var holdingDeaths = mine.Deaths.Count(x => x.Holding);
        var leaving = mine.Stops.Count(s => s.LeftGold);
        var deathText = mine.Deaths.Count == 0 ? L.T("No deaths.")
            : holdingDeaths == 0 ? L.T("You never died holding enough for your next item.")
            : L.P("You died holding enough for your next item {0} time out of {1}.", "You died holding enough for your next item {0} times out of {1}.", holdingDeaths, mine.Deaths.Count);
        var tripText = leaving == 0 ? "" : " " + L.P("You left the shop with enough for your next item {0} time.", "You left the shop with enough for your next item {0} times.", leaving);
        Summary = deathText + tripText;
        HasFlags = holdingDeaths + leaving > 0;
    }

    /// <summary>The chart for a game, or null before timeline version 5 or without the game data.</summary>
    public static PurseViewModel? For(GameDataSnapshot game, RiotMatch match, RiotTimeline timeline, int me, int opponent, string? opponentName,
        IReadOnlyList<GameEvent> events, Func<int, string?> name)
    {
        if (me < 0 || MainWindowViewModel.ItemLookup(game) is not { } items || GoldOnHand.For(timeline, me, items) is not { } mine) return null;
        var theirs = opponent >= 0 ? GoldOnHand.For(timeline, opponent, items) : null;
        return new PurseViewModel(game, match, mine, theirs, opponentName, events, name);
    }

    public IReadOnlyList<TrendPoint> Points { get; }
    public IReadOnlyList<TrendPoint> ComparePoints { get; }
    public IReadOnlyList<PurseStopMark> Stops { get; }
    public IReadOnlyList<PurseMark> Marks { get; }
    public double Duration { get; }
    public string Legend { get; }
    /// <summary>Deaths (and trips) holding enough for the next item, counted.</summary>
    public string Summary { get; }
    public bool HasFlags { get; }
}
