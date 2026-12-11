using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Insights → ARAM (with the ARAM filter): your share of your team's damage and damage taken, deaths and time dead, the
/// jobs you ended up with, snowball hits and poros; from the timelines on the device, the teamfights and your first item
/// against everyone else's; your damage share and deaths over time; the win rate by your team's frontline and damage
/// mix; and the champions you win most and least on. Says how many games it's from.
/// </summary>
public sealed partial class InsightsViewModel
{
    [ObservableProperty] private bool _showAram;
    [ObservableProperty] private bool _hasAram;
    [ObservableProperty] private string _aramText = "";
    [ObservableProperty] private string _aramCoverageText = "";
    [ObservableProperty] private string _aramJobsText = "";
    [ObservableProperty] private string _aramCompText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _aramTiles = [];
    [ObservableProperty] private IReadOnlyList<TrendPoint> _aramDamagePoints = [];
    [ObservableProperty] private IReadOnlyList<TrendPoint> _aramDeathPoints = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _aramFrontlineBars = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _aramMixBars = [];
    public ObservableCollection<InsightLaneChampionViewModel> AramChampions { get; } = [];
    public bool HasAramChampions => AramChampions.Count > 0;
    public Func<double, string> DeathsFormat { get; } = v => v.ToString("0.0", L.Culture);

    internal void RefreshAram()
    {
        AramChampions.Clear();
        OnPropertyChanged(nameof(HasAramChampions));
        var main = Main;
        if (Queue != InsightsQueue.Aram || !HasGames || main is null || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            ShowAram = HasAram = false;
            return;
        }
        var game = _shell.Game;
        var reports = new List<AramReport>();
        foreach (var m in history.Matches)
        {
            if (!InQueue(Queue, m) || !AramReport.IsAram(m)) continue;
            if (main.AramReports.TryGetValue(m.Id, out var timed)) reports.Add(timed);
            else if (AramReport.For(game, m, account.Puuid) is { } plain) reports.Add(plain);
        }
        ShowAram = reports.Count > 0;
        if (!ShowAram) return;
        var trends = new AramTrends(reports);
        AramCoverageText = L.F("From {0}, {1} of them with timelines.", L.P("{0} ARAM game", "{0} ARAM games", trends.Games), trends.TimelineGames)
            + (trends.TimelineGames < trends.Games && main.TimelinesPending > 0 ? " " + L.T("The rest are on the way.") : "")
            + (trends.StatGames < trends.Games ? " " + L.T("Snowballs and poros are from the games fetched since they were added.") : "");
        HasAram = trends.Games >= Few;
        if (!HasAram)
        {
            AramText = L.T("Play a few more games for this to say something.");
            AramTiles = [];
            return;
        }

        static IBrush Share(double v) => Palette.Hex(double.IsNaN(v) ? Palette.Muted : v >= 0.55 ? Palette.Good : v <= 0.45 ? Palette.Bad : Palette.Gold);
        static IBrush Plain() => Palette.Hex(Palette.Muted);
        string AGame(double v, string format = "0.0") => double.IsNaN(v) ? "–" : L.F("{0} a game", v.ToString(format, L.Culture));
        var tiles = new List<InsightTileViewModel>
        {
            new(L.T("Share of team damage"), Pct(trends.DamageShare), L.T("on average (a fifth is an even share)"),
                Palette.Hex(trends.DamageShare >= 0.24 ? Palette.Good : trends.DamageShare <= 0.16 ? Palette.Bad : Palette.Muted)),
            new(L.T("Share of damage taken"), Pct(trends.TakenShare), L.T("on average"), Plain()),
            new(L.T("Deaths"), AGame(trends.DeathsPerGame), L.F("dead {0} of the game", Pct(trends.TimeDeadShare)), Plain()),
        };
        if (trends.Fights > 0)
        {
            tiles.Add(new(L.T("Teamfights won"), Pct(trends.FightsWon), L.F("of {0}", L.P("{0} fight", "{0} fights", trends.Fights)), Share(trends.FightsWon)));
            tiles.Add(new(L.T("In on fights"), Pct(trends.FightsIn), L.T("a kill, an assist or a death in it"), Share(trends.FightsIn)));
        }
        if (!double.IsNaN(trends.FirstItemLead))
        {
            var lead = (int)Math.Round(trends.FirstItemLead);
            tiles.Add(new(L.T("First legendary item"), lead == 0 ? L.T("together") : lead > 0 ? L.F("{0} sooner", GameTimelineViewModel.Clock(lead))
                : L.F("{0} later", GameTimelineViewModel.Clock(-lead)), L.T("than everyone else's average"),
                Palette.Hex(lead > 0 ? Palette.Good : lead < 0 ? Palette.Bad : Palette.Muted)));
        }
        if (trends.StatGames > 0)
        {
            tiles.Add(new(L.T("Snowball hits"), AGame(trends.SnowballsPerGame), L.P("in {0} game", "in {0} games", trends.StatGames), Plain()));
            if (trends.PorosPerGame > 0) tiles.Add(new(L.T("Poro explosions"), AGame(trends.PorosPerGame, "0.00"), L.T("fed poros popping"), Plain()));
        }
        AramTiles = tiles;
        AramText = L.F("You do {0} of your team's damage and take {1} of what it takes, on average.", Pct(trends.DamageShare), Pct(trends.TakenShare));
        var jobs = trends.JobCounts.Where(j => j.Value > 0).OrderByDescending(j => j.Value)
            .Select(j => L.F("{0} in {1}", GameTimelineViewModel.JobText(j.Key), L.P("{0} game", "{0} games", j.Value))).ToList();
        AramJobsText = jobs.Count == 0 ? "" : L.F("Your jobs: {0}.", string.Join(" · ", jobs));

        // Damage share and deaths, the average over the last 10 games at each game.
        var ordered = reports.OrderBy(r => r.Match.Start).ToList();
        List<TrendPoint> Rolling(Func<AramReport, double> value, Func<double, int, string> tip)
        {
            var points = new List<TrendPoint>();
            for (var i = 2; i < ordered.Count; i++)
            {
                var window = ordered.Skip(Math.Max(0, i - 9)).Take(Math.Min(10, i + 1)).ToList();
                var average = window.Average(value);
                points.Add(new TrendPoint(ordered[i].Match.StartedAt.ToUnixTimeSeconds(), average,
                    L.MonthDay(ordered[i].Match.StartedAt.ToLocalTime().DateTime) + " · " + tip(average, window.Count)));
            }
            return points;
        }
        AramDamagePoints = Rolling(r => r.Damage.Share, (v, n) => L.F("{0} of your team's damage over the last {1} games", Pct(v), n));
        AramDeathPoints = Rolling(r => r.Match.Players[r.Me].Deaths, (v, n) => L.F("{0} deaths a game over the last {1} games", v.ToString("0.0", L.Culture), n));

        // Win rate by your team's frontline and damage mix.
        BarItem Bucket(AramBucket b, string label) => new(label, b.Games == 0 ? 0 : b.WinRate, b.Games == 0 ? "" : Pct(b.WinRate),
            label + " · " + (b.Games == 0 ? L.T("No games") : L.P("{0} game", "{0} games", b.Games) + " · " + PlayerStatsFormat.Record(b.Wins, b.Games - b.Wins)),
            Hex(b.WinRate), b.Games < Few);
        AramFrontlineBars = trends.ByFrontline.Select(b => Bucket(b, b.Key == "0" ? L.T("None") : b.Key)).ToList();
        AramMixBars = trends.ByMix.Select(b => Bucket(b, b.Key switch
        {
            nameof(AramMix.Physical) => L.T("Physical"),
            nameof(AramMix.Magic) => L.T("Magic"),
            _ => L.T("Mixed"),
        })).ToList();
        var solid = trends.ByFrontline.Where(b => b.Games >= Few).ToList();
        AramCompText = solid.Count < 2 ? L.T("Frontline: tanks and fighters. Physical or magic: 65% or more of your team's damage of that kind.")
            : L.F("You win {0} with {1} and {2} with {3}.", Pct(solid.MaxBy(b => b.WinRate)!.WinRate), FrontlineText(solid.MaxBy(b => b.WinRate)!.Key),
                Pct(solid.MinBy(b => b.WinRate)!.WinRate), FrontlineText(solid.MinBy(b => b.WinRate)!.Key));

        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var (c, best) in trends.Best.Select(c => (c, true)).Concat(trends.Worst.Select(c => (c, false))))
            if (byKey.GetValueOrDefault(c.Champion) is { } info)
                AramChampions.Add(new InsightLaneChampionViewModel(info.Name, AssetUrls.ChampionSquare(game.Version, info.ImageFile),
                    L.P("{0} game", "{0} games", c.Games), best ? L.T("Best") : L.T("Worst"), PlayerStatsFormat.Record(c.Wins, c.Games - c.Wins),
                    L.T("Win rate"), Pct(c.WinRate), Palette.Hex(Hex(c.WinRate))));
        OnPropertyChanged(nameof(HasAramChampions));
    }

    private static string FrontlineText(string key) => key switch
    {
        "0" => L.T("no frontline"),
        "3+" => L.T("3 or more frontline"),
        _ => L.P("{0} frontline", "{0} frontline", int.Parse(key, System.Globalization.CultureInfo.InvariantCulture)),
    };
}
