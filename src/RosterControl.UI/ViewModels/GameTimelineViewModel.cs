using System.Globalization;
using Avalonia.Media;
using RosterControl.Core.GameData;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// What a game's timeline (fetched when the game is opened) adds to its scoreboard: your lane against your opponent at
/// 10 and 15 minutes, your gold lead minute by minute (your team's in ARAM), your skill order and what you bought when.
/// </summary>
public sealed class GameTimelineViewModel
{
    private static readonly string[] SkillLetters = ["", "Q", "W", "E", "R"];

    public GameTimelineViewModel(GameDataSnapshot game, RiotMatch match, RiotTimeline timeline, int me, int opponent, string? opponentName)
    {
        var meTeam = me >= 0 && me < match.Players.Count ? match.Players[me].Team : 100;
        var lane = opponent >= 0;
        int Gold(RiotTimelineFrame f) => lane
            ? f.Gold(me) - f.Gold(opponent)
            : Enumerable.Range(0, match.Players.Count).Sum(i => match.Players[i].Team == meTeam ? f.Gold(i) : -f.Gold(i));

        // Lane at 10 and 15 minutes (only if the game got there).
        var stats = new List<TimelineStatViewModel>();
        foreach (var minute in new[] { 10, 15 })
        {
            if (match.Duration < minute * 60 || timeline.Frames.FirstOrDefault(f => Math.Abs(f.T - minute * 60) <= 30) is not { } frame) continue;
            stats.Add(Stat(L.F("CS at {0}", minute), frame.Cs(me), lane ? frame.Cs(opponent) : null, gold: false));
            stats.Add(Stat(L.F("Gold at {0}", minute), frame.Gold(me), lane ? frame.Gold(opponent) : null, gold: true));
        }
        Stats = stats;

        ChartTitle = lane && opponentName is not null ? L.F("Gold lead over {0}", opponentName) : L.T("Your team's gold lead");
        GoldPoints = timeline.Frames.Select(f =>
        {
            var lead = Gold(f);
            var minute = f.T / 60.0;
            return new TrendPoint(minute, lead, L.F("{0} min: {1}", Math.Round(minute).ToString(L.Culture), Signed(lead)));
        }).ToList();
        MinuteFormat = m => L.F("{0}m", Math.Round(m).ToString(L.Culture));
        GoldFormat = Signed;

        // Skill order: Q W E R in the order they were levelled.
        Skills = timeline.Events.Where(e => e.K == "skill" && e.P == me && e.Slot is >= 1 and <= 4)
            .OrderBy(e => e.T).Take(18)
            .Select((e, i) => new TimelineSkillViewModel(i + 1, SkillLetters[e.Slot], e.Slot == 4))
            .ToList();

        // Purchases, an undo taking back the buy it undid; shopping trips (buys within a minute of each other) together.
        // Potions, wards and trinkets are left out: they're not the build.
        var bought = new List<RiotTimelineEvent>();
        foreach (var e in timeline.Events.Where(e => e.P == me).OrderBy(e => e.T))
        {
            if (e.K == "buy") bought.Add(e);
            else if (e.K == "undo" && bought.FindLastIndex(b => b.Item == e.Item) is var i and >= 0) bought.RemoveAt(i);
        }
        var trips = new List<TimelineTripViewModel>();
        List<GameIconViewModel>? current = null;
        var last = int.MinValue;
        foreach (var b in bought)
        {
            if (game.Item(b.Item.ToString(CultureInfo.InvariantCulture)) is not { } item || item.Tier is ItemTier.Consumable or ItemTier.Trinket) continue;
            if (current is null || b.T - last > 60)
            {
                current = [];
                trips.Add(new TimelineTripViewModel(TimeSpan.FromSeconds(b.T).ToString(@"m\:ss", CultureInfo.InvariantCulture), current));
            }
            current.Add(new GameIconViewModel(AssetUrls.Item(game.Version, item.Id), item.Name));
            last = b.T;
        }
        Trips = trips;
    }

    public IReadOnlyList<TimelineStatViewModel> Stats { get; }
    public bool HasStats => Stats.Count > 0;
    public string ChartTitle { get; }
    public IReadOnlyList<TrendPoint> GoldPoints { get; }
    public Func<double, string> MinuteFormat { get; }
    public Func<double, string> GoldFormat { get; }
    public IReadOnlyList<TimelineSkillViewModel> Skills { get; }
    public bool HasSkills => Skills.Count > 0;
    public IReadOnlyList<TimelineTripViewModel> Trips { get; }
    public bool HasTrips => Trips.Count > 0;

    private static string Signed(double value) =>
        (value > 0 ? "+" : value < 0 ? "−" : "") + Math.Abs(Math.Round(value)).ToString("N0", L.Culture);

    private static TimelineStatViewModel Stat(string label, int you, int? them, bool gold)
    {
        string Number(int v) => v.ToString(gold ? "N0" : "0", L.Culture);
        if (them is not { } t) return new TimelineStatViewModel(label, Number(you), "", Palette.Hex(Palette.Muted));
        var diff = you - t;
        return new TimelineStatViewModel(label, L.F("{0} vs {1}", Number(you), Number(t)), Signed(diff),
            Palette.Hex(diff > 0 ? Palette.Good : diff < 0 ? Palette.Bad : Palette.Muted));
    }
}

/// <summary>"CS at 10: 82 vs 71 (+11)".</summary>
public sealed record TimelineStatViewModel(string Label, string Value, string Difference, IBrush DifferenceBrush)
{
    public bool HasDifference => Difference.Length > 0;
}

/// <summary>One level of the skill order.</summary>
public sealed record TimelineSkillViewModel(int Level, string Letter, bool IsUltimate);

/// <summary>A shopping trip: when, and the items bought.</summary>
public sealed record TimelineTripViewModel(string TimeText, IReadOnlyList<GameIconViewModel> Items);
