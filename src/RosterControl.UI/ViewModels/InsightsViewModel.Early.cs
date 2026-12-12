using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Insights → Early game (Summoner's Rift): the lane report over the games whose timelines are on the device (fetched in
/// the background): average leads at 10 and 15, how often ahead at 15, the race to 6, early deaths by cause, first blood,
/// the gold lead at 15 over time, and each champion's lane. Says how many games it's from, and how many are on the way.
/// </summary>
public sealed partial class InsightsViewModel
{
    private bool _watchingLanes;

    [ObservableProperty] private bool _showEarly;
    [ObservableProperty] private bool _hasEarly;
    [ObservableProperty] private string _earlyText = "";
    [ObservableProperty] private string _earlyCoverageText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _earlyTiles = [];
    [ObservableProperty] private IReadOnlyList<TrendPoint> _earlyPoints = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _deathBars = [];
    [ObservableProperty] private string _deathText = "";
    public ObservableCollection<InsightLaneChampionViewModel> LaneChampions { get; } = [];
    public bool HasLaneChampions => LaneChampions.Count > 0;
    public Func<double, string> GoldFormat { get; } = v => Signed(v, "N0");

    private static string Signed(double value, string format) =>
        double.IsNaN(value) ? "–" : (value > 0.05 ? "+" : value < -0.05 ? "−" : "") + Math.Abs(value).ToString(format, L.Culture);

    /// <summary>Redraws Early game as timelines arrive in the background (the rest of the page stays as it is).</summary>
    private void WatchLanes(MainWindowViewModel main)
    {
        if (_watchingLanes) return;
        _watchingLanes = true;
        main.LaneReportsChanged += (_, _) => RefreshEarly();
    }

    internal void RefreshEarly()
    {
        if (Main is { } watched) WatchLanes(watched);
        RefreshSupport();
        RefreshJungle();
        RefreshTop();
        RefreshMid();
        RefreshAdc();
        RefreshAram();
        RefreshDeathMap();
        LaneChampions.Clear();
        OnPropertyChanged(nameof(HasLaneChampions));
        var main = Main;
        ShowEarly = Queue != InsightsQueue.Aram && HasGames;
        if (!ShowEarly || main is null || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            HasEarly = false;
            return;
        }
        WatchLanes(main);
        var role = Role;
        bool Counts(RiotMatch m) => InQueue(Queue, m) && MainWindowViewModel.HasLanes(m) && (role is null || m.Player(account.Puuid)?.Role == role);
        var total = history.Matches.Count(Counts);
        var reports = main.LaneReports.Where(r => Counts(r.Match)).ToList();
        var pending = main.TimelinesPending;
        EarlyCoverageText = L.F("From {0} of {1} games' timelines.", reports.Count, total)
            + (pending > 0 ? " " + L.P("{0} more game is on the way.", "{0} more games are on the way.", pending) : "");
        HasEarly = reports.Count >= Few;
        if (!HasEarly)
        {
            EarlyText = pending > 0 ? L.T("Fetching your games' timelines…") : L.T("Play a few more games for this to say something.");
            EarlyTiles = [];
            EarlyPoints = [];
            DeathBars = [];
            return;
        }
        var trends = new LaneTrends(reports);
        var game = _shell.Game;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());

        static IBrush Lead(double v) => Palette.Hex(double.IsNaN(v) ? Palette.Muted : v > 0 ? Palette.Good : v < 0 ? Palette.Bad : Palette.Muted);
        static IBrush Share(double v) => Palette.Hex(double.IsNaN(v) ? Palette.Muted : v >= 0.55 ? Palette.Good : v <= 0.45 ? Palette.Bad : Palette.Gold);
        string Of(int games) => L.P("in {0} game", "in {0} games", games);
        EarlyTiles =
        [
            // A support's CS says little: the Support card has their figures.
            .. role == Position.Support ? Array.Empty<InsightTileViewModel>()
                : [new(L.F("CS at {0}", 10), Signed(trends.CsLeadAt10, "0.0"), L.T("against your lane opponent, on average"), Lead(trends.CsLeadAt10))],
            new(L.F("XP at {0}", 10), Signed(trends.XpLeadAt10, "N0"), L.T("against your lane opponent, on average"), Lead(trends.XpLeadAt10)),
            new(L.F("Gold at {0}", 15), Signed(trends.GoldLeadAt15, "N0"), L.T("against your lane opponent, on average"), Lead(trends.GoldLeadAt15)),
            new(L.T("Ahead at 15"), Pct(trends.AheadAt15), Of(trends.GamesAt15), Share(trends.AheadAt15)),
            new(L.T("Level 6 first"), Pct(trends.Level6First), Of(trends.Level6Races), Share(trends.Level6First)),
            new(L.T("Early deaths"), double.IsNaN(trends.DeathsPerGame) ? "–" : L.F("{0} a game", trends.DeathsPerGame.ToString("0.0", L.Culture)),
                L.T("before 14:00"), Palette.Hex(trends.DeathsPerGame >= 1 ? Palette.Bad : Palette.Muted)),
            new(L.T("First blood"), Pct(trends.FirstBloodInvolved), L.F("you were in on it · your team got it {0}", Pct(trends.FirstBloodOurs)), Share(trends.FirstBloodInvolved)),
        ];

        // The gold lead at 15, the average over the last 10 games at each game.
        var leads = trends.GoldLeadsAt15();
        var points = new List<TrendPoint>();
        for (var i = 2; i < leads.Count; i++)
        {
            var window = leads.Skip(Math.Max(0, i - 9)).Take(Math.Min(10, i + 1)).ToList();
            var average = window.Average(l => l.Lead);
            points.Add(new TrendPoint(leads[i].At.ToUnixTimeSeconds(), average,
                L.F("{0} · {1} gold at 15 over the last {2} games", L.MonthDay(leads[i].At.ToLocalTime().DateTime), Signed(average, "N0"), window.Count)));
        }
        EarlyPoints = points;

        // Early deaths by cause.
        var deaths = trends.DeathCauses.Values.Sum();
        DeathBars = trends.DeathCauses.Select(c => new BarItem(GameTimelineViewModel.CauseText(c.Key), c.Value, c.Value.ToString(L.Culture),
            GameTimelineViewModel.CauseText(c.Key) + " · " + L.F("{0} of {1} early deaths", c.Value, deaths), Palette.Gold)).ToList();
        var most = trends.DeathCauses.MaxBy(c => c.Value);
        DeathText = deaths == 0 ? L.T("No deaths before 14:00 in these games.")
            : L.F("Most early deaths: {0} ({1} of {2}).", GameTimelineViewModel.CauseText(most.Key).ToLower(L.Culture), most.Value, deaths);

        EarlyText = double.IsNaN(trends.AheadAt15) ? L.T("Play a few more games for this to say something.")
            : L.F("You're ahead at 15 in {0} of games, by {1} gold on average.", Pct(trends.AheadAt15), Signed(trends.GoldLeadAt15, "N0"));

        foreach (var c in trends.Champions.Take(8))
            if (byKey.GetValueOrDefault(c.Champion) is { } info)
                LaneChampions.Add(new InsightLaneChampionViewModel(info.Name, AssetUrls.ChampionSquare(game.Version, info.ImageFile), L.P("{0} game", "{0} games", c.Games),
                    L.F("CS at {0}", 10), Signed(c.CsLeadAt10, "0.0"), L.F("Gold at {0}", 15), Signed(c.GoldLeadAt15, "N0"), Lead(c.GoldLeadAt15)));
        OnPropertyChanged(nameof(HasLaneChampions));
    }
}

/// <summary>A figure in Early game: "Gold at 15 · +310 · against your lane opponent, on average".</summary>
public sealed record InsightTileViewModel(string Label, string Value, string Detail, IBrush ValueBrush);

/// <summary>A champion's lane: games, CS at 10 and gold at 15 against the opponent, on average.</summary>
public sealed record InsightLaneChampionViewModel(string Name, string IconUrl, string GamesText, string CsLabel, string CsText, string GoldLabel, string GoldText, IBrush GoldBrush);
