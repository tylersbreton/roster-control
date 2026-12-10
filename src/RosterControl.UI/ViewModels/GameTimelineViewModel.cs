using System.Globalization;
using Avalonia.Media;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// What a game's timeline adds to its scoreboard: your lane against your opponent at
/// 10 and 15 minutes (CS, gold, XP) and the race to level 6, your gold and CS leads minute by minute (your team's gold
/// in ARAM), on Summoner's Rift your deaths before 14 minutes and who was in on them, your early kills and the game's
/// firsts, your skill order and what you bought when. As a support, the CS figures give way to the support quest race,
/// the bottom lane pair's gold against theirs, vision, roams, deaths caught out and the wards placed before objectives.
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

        // Lane at 10 and 15 minutes (only if the game got there), and the race to 6.
        var report = new LaneReport(match, timeline, me, opponent);
        Report = report;
        var support = me >= 0 && match.Players[me].Role == Position.Support ? report.Support : null;
        IsSupport = support is not null;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        string? NameOf(int player) => player >= 0 && player < match.Players.Count ? byKey.GetValueOrDefault(match.Players[player].Champion)?.Name : null;
        var stats = new List<TimelineStatViewModel>();
        foreach (var at in report.Snapshots)
        {
            if (support?.PairAt(at.Minute) is { } pair)
                stats.Add(Stat(L.F("Bottom lane gold at {0}", at.Minute), pair.Gold, pair.TheirGold, gold: true));
            else if (support is null)
            {
                stats.Add(Stat(L.F("CS at {0}", at.Minute), at.Cs, at.OpponentCs, gold: false));
                stats.Add(Stat(L.F("Gold at {0}", at.Minute), at.Gold, at.OpponentGold, gold: true));
            }
            stats.Add(Stat(L.F("XP at {0}", at.Minute), at.Xp, at.OpponentXp, gold: true));
        }
        if (report.MyLevel6 is { } six)
        {
            if (report.Level6Lead is { } lead)
                stats.Add(new TimelineStatViewModel(L.T("Level 6"), L.F("{0} vs {1}", Clock(six), Clock(report.OpponentLevel6!.Value)),
                    lead == 0 ? L.T("together") : lead > 0 ? L.F("{0} sooner", Clock(lead)) : L.F("{0} later", Clock(-lead)),
                    Palette.Hex(lead > 0 ? Palette.Good : lead < 0 ? Palette.Bad : Palette.Muted)));
            else stats.Add(new TimelineStatViewModel(L.T("Level 6"), Clock(six), "", Palette.Hex(Palette.Muted)));
        }
        if (support is not null)
        {
            if (support.MyQuest.Done is { } done)
            {
                if (support.QuestLead is { } lead)
                    stats.Add(new TimelineStatViewModel(L.T("Support quest"), L.F("{0} vs {1}", Clock(done), Clock(support.OpponentQuest!.Done!.Value)),
                        lead == 0 ? L.T("together") : lead > 0 ? L.F("{0} sooner", Clock(lead)) : L.F("{0} later", Clock(-lead)),
                        Palette.Hex(lead > 0 ? Palette.Good : lead < 0 ? Palette.Bad : Palette.Muted)));
                else stats.Add(new TimelineStatViewModel(L.T("Support quest"), Clock(done), "", Palette.Hex(Palette.Muted)));
            }
            stats.Add(Stat(L.T("Vision score"), support.Vision, support.OpponentVision, gold: false));
            if (support.HasWards) stats.Add(Stat(L.T("Wards placed"), support.WardsPlaced, support.Opponent >= 0 ? support.OpponentWardsPlaced : null, gold: false));
            stats.Add(new TimelineStatViewModel(L.T("Control wards"), support.ControlWards.ToString(L.Culture), "", Palette.Hex(Palette.Muted)));
            if (support.HasWards) stats.Add(new TimelineStatViewModel(L.T("Wards destroyed"), support.WardsCleared.ToString(L.Culture), "", Palette.Hex(Palette.Muted)));
            if (support.HealShield > 0)
                stats.Add(new TimelineStatViewModel(L.T("Healing and shielding on allies"), support.HealShield.ToString("N0", L.Culture), "", Palette.Hex(Palette.Muted)));
            if (support.Saves > 0)
                stats.Add(new TimelineStatViewModel(L.T("Allies saved"), support.Saves.ToString(L.Culture), "", Palette.Hex(Palette.Good)));
        }
        Stats = stats;

        // CS lead minute by minute, beside the gold lead (a support's: wards placed against the enemy support).
        CsMinSpan = 20;
        if (support is { WardLead.Count: > 1 } && opponentName is not null)
        {
            CsChartTitle = L.F("Wards placed: lead over {0}", opponentName);
            CsMinSpan = 6;
            CsPoints = support.WardLead.Select(p =>
            {
                var minute = p.T / 60.0;
                return new TrendPoint(minute, p.Lead, L.F("{0} min: {1}", Math.Round(minute).ToString(L.Culture), Signed(p.Lead)));
            }).ToList();
        }
        else if (support is null && lane && opponentName is not null)
        {
            CsChartTitle = L.F("CS lead over {0}", opponentName);
            CsPoints = report.CsLead.Select(p =>
            {
                var minute = p.T / 60.0;
                return new TrendPoint(minute, p.Lead, L.F("{0} min: {1}", Math.Round(minute).ToString(L.Culture), Signed(p.Lead)));
            }).ToList();
        }
        else
        {
            CsChartTitle = "";
            CsPoints = [];
        }
        CsFormat = Signed;

        // Summoner's Rift: the early game (before 14 minutes).
        ShowEarly = match.Map == 11 && me >= 0;
        GameIconViewModel Icon(int player) =>
            byKey.GetValueOrDefault(match.Players[player].Champion) is { } c
                ? new GameIconViewModel(AssetUrls.ChampionSquare(game.Version, c.ImageFile), c.Name)
                : new GameIconViewModel(null, "");
        EarlyDeaths = report.EarlyDeaths.Select(d => new TimelineDeathViewModel(Clock(d.T), CauseText(d.Cause), d.By.Select(Icon).ToList())).ToList();
        var deaths = report.EarlyDeaths.Count;
        EarlySummary = L.F("Before 14:00: {0} · {1} · {2}",
            L.P("{0} kill", "{0} kills", report.EarlyKills), L.P("{0} assist", "{0} assists", report.EarlyAssists), L.P("{0} death", "{0} deaths", deaths));
        Firsts = report.Firsts.Select(f => new TimelineFirstViewModel(FirstText(f.Kind), Clock(f.T),
            f.Ours ? L.T("Your team") : L.T("Their team"), f.Involved, Palette.Hex(f.Ours ? Palette.Good : Palette.Bad))).ToList();

        // A support's roams, deaths caught out, and wards before objectives (timeline version 3).
        HasSupportPlaces = support is { HasWards: true };
        Roams = support?.Roams.Select(r =>
        {
            var parts = new List<string>();
            if (r.Takedowns > 0) parts.Add(L.P("{0} takedown", "{0} takedowns", r.Takedowns));
            if (r.Objectives > 0) parts.Add(L.P("{0} objective", "{0} objectives", r.Objectives));
            if (r.Deaths > 0) parts.Add(L.T("you died"));
            if (r.PartnerDeaths > 0) parts.Add(L.P("your ADC died", "your ADC died {0} times", r.PartnerDeaths));
            if (r.PartnerCsSwing is { } swing && swing != 0) parts.Add(L.F("ADC CS {0}", Signed(swing)));
            if (parts.Count == 0) parts.Add(L.T("nothing came of it"));
            var bad = !r.Paid && (r.Deaths > 0 || r.PartnerDeaths > 0);
            return new TimelineRoamViewModel(L.F("{0}–{1}", Clock(r.From), Clock(r.To)), string.Join(" · ", parts),
                Palette.Hex(r.Paid ? Palette.Good : bad ? Palette.Bad : Palette.Muted));
        }).ToList() ?? [];
        RoamSummary = support is null ? ""
            : Roams.Count == 0 ? L.T("No roams before 14:00: you stayed on the bottom side.")
            : L.F("{0} before 14:00, {1} with a takedown or an objective.", L.P("{0} roam", "{0} roams", Roams.Count), support.Roams.Count(r => r.Paid));
        CaughtOut = support?.CaughtOut.Select(c => new TimelineDeathViewModel(Clock(c.T),
            c.River ? L.T("Caught out in the river") : L.T("Caught out in their jungle"), c.By.Select(Icon).ToList())).ToList() ?? [];
        Setups = support?.Setups.Select(s => new TimelineSetupViewModel(MonsterText(s.Monster), Clock(s.T), s.Ours ? L.T("Your team") : L.T("Their team"),
            Palette.Hex(s.Ours ? Palette.Good : Palette.Bad), L.F("Your wards: {0} · team {1} · theirs {2}", s.YourWards, s.TeamWards, s.EnemyWards))).ToList() ?? [];

        // A support's bottom lane pair, as one, against theirs.
        var pairChart = support is { Partner: >= 0, EnemyBottom: >= 0 } && lane && NameOf(support.Partner) is { } partnerName && NameOf(support.EnemyBottom) is { } enemyBottom;
        ChartTitle = pairChart ? L.F("Bottom lane gold lead over {0} and {1}", NameOf(support!.EnemyBottom)!, opponentName ?? "")
            : lane && opponentName is not null ? L.F("Gold lead over {0}", opponentName) : L.T("Your team's gold lead");
        GoldPoints = timeline.Frames.Select(f =>
        {
            var lead = pairChart ? f.Gold(me) + f.Gold(support!.Partner) - f.Gold(support.EnemyBottom) - f.Gold(opponent) : Gold(f);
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

    public LaneReport Report { get; }
    /// <summary>You played support: the CS figures give way to the support's.</summary>
    public bool IsSupport { get; }
    /// <summary>A support game whose timeline has positions and wards (version 3).</summary>
    public bool HasSupportPlaces { get; }
    public string RoamSummary { get; }
    public IReadOnlyList<TimelineRoamViewModel> Roams { get; }
    public IReadOnlyList<TimelineDeathViewModel> CaughtOut { get; }
    public bool HasCaughtOut => CaughtOut.Count > 0;
    public IReadOnlyList<TimelineSetupViewModel> Setups { get; }
    public bool HasSetups => Setups.Count > 0;
    public double CsMinSpan { get; }
    public IReadOnlyList<TimelineStatViewModel> Stats { get; }
    public bool HasStats => Stats.Count > 0;
    public string CsChartTitle { get; }
    public IReadOnlyList<TrendPoint> CsPoints { get; }
    public bool HasCsChart => CsPoints.Count > 1;
    public Func<double, string> CsFormat { get; }
    public bool ShowEarly { get; }
    public string EarlySummary { get; }
    public IReadOnlyList<TimelineDeathViewModel> EarlyDeaths { get; }
    public bool HasEarlyDeaths => EarlyDeaths.Count > 0;
    public IReadOnlyList<TimelineFirstViewModel> Firsts { get; }
    public bool HasFirsts => Firsts.Count > 0;
    public string ChartTitle { get; }
    public IReadOnlyList<TrendPoint> GoldPoints { get; }
    public Func<double, string> MinuteFormat { get; }
    public Func<double, string> GoldFormat { get; }
    public IReadOnlyList<TimelineSkillViewModel> Skills { get; }
    public bool HasSkills => Skills.Count > 0;
    public IReadOnlyList<TimelineTripViewModel> Trips { get; }
    public bool HasTrips => Trips.Count > 0;

    /// <summary>"6:30".</summary>
    internal static string Clock(int seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);

    internal static string CauseText(EarlyDeathCause cause) => cause switch
    {
        EarlyDeathCause.Lane => L.T("In lane"),
        EarlyDeathCause.Jungler => L.T("Jungle gank"),
        EarlyDeathCause.Roam => L.T("Roam or skirmish"),
        _ => L.T("Tower or minions"),
    };

    internal static string MonsterText(string monster) => monster switch
    {
        "DRAGON" => L.T("Dragon"),
        "RIFTHERALD" => L.T("Rift Herald"),
        "HORDE" => L.T("Void Grubs"),
        "BARON_NASHOR" => L.T("Baron Nashor"),
        "ATAKHAN" => L.T("Atakhan"),
        _ => monster,
    };

    internal static string FirstText(FirstKind kind) => kind switch
    {
        FirstKind.Blood => L.T("First blood"),
        FirstKind.Dragon => L.T("First dragon"),
        FirstKind.Herald => L.T("First Rift Herald"),
        FirstKind.Grubs => L.T("First Void Grubs"),
        _ => L.T("First tower"),
    };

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

/// <summary>A death before 14 minutes: when, why ("Jungle gank"), and the enemies in on it.</summary>
public sealed record TimelineDeathViewModel(string TimeText, string CauseText, IReadOnlyList<GameIconViewModel> By);

/// <summary>"First dragon · 7:00 · Your team", and whether you were in on it.</summary>
public sealed record TimelineFirstViewModel(string Label, string TimeText, string TeamText, bool Involved, IBrush TeamBrush);

/// <summary>A roam: "6:00–8:00", what came of it, and a colour for how it went.</summary>
public sealed record TimelineRoamViewModel(string TimeText, string Text, IBrush Brush);

/// <summary>An epic monster: "Dragon · 6:12 · Your team", and the wards placed in the 90 s before.</summary>
public sealed record TimelineSetupViewModel(string Label, string TimeText, string TeamText, IBrush TeamBrush, string WardsText);

/// <summary>One level of the skill order.</summary>
public sealed record TimelineSkillViewModel(int Level, string Letter, bool IsUltimate);

/// <summary>A shopping trip: when, and the items bought.</summary>
public sealed record TimelineTripViewModel(string TimeText, IReadOnlyList<GameIconViewModel> Items);
