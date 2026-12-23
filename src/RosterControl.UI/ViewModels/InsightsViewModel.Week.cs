using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Insights → Week in review, at the top of the page: one week (Monday to Sunday) of all your games whatever the queue
/// and role filters say: record, LP, best and worst champion, and on the Rift the stat that got better and the one to
/// work on against your games before in the same roles. Opens on the last full week; the arrows step through the
/// others with games, and to this week so far.
/// </summary>
public partial class InsightsViewModel
{
    private IReadOnlyList<DateOnly> _weeks = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOlderWeek), nameof(CanNewerWeek))]
    private int _weekIndex = -1;

    [ObservableProperty] private bool _hasWeek;
    [ObservableProperty] private string _weekLabel = "";
    [ObservableProperty] private string _weekText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _weekTiles = [];
    [ObservableProperty] private IReadOnlyList<WeekChampionViewModel> _weekChampions = [];
    [ObservableProperty] private IReadOnlyList<WeekStatViewModel> _weekStats = [];
    [ObservableProperty] private IReadOnlyList<WeekDayViewModel> _weekDays = [];
    [ObservableProperty] private string _weekNote = "";

    public bool CanOlderWeek => WeekIndex >= 0 && WeekIndex < _weeks.Count - 1;
    public bool CanNewerWeek => WeekIndex > 0;
    public bool HasWeekChampions => WeekChampions.Count > 0;
    public bool HasWeekStats => WeekStats.Count > 0;

    [RelayCommand]
    private void OlderWeek()
    {
        if (CanOlderWeek) WeekIndex++;
    }

    [RelayCommand]
    private void NewerWeek()
    {
        if (CanNewerWeek) WeekIndex--;
    }

    partial void OnWeekIndexChanged(int value) => ShowWeek();

    /// <summary>Opens a week (the notification's), if it has games.</summary>
    public void ShowWeekOf(DateOnly monday)
    {
        var i = _weeks.ToList().IndexOf(monday);
        if (i >= 0) WeekIndex = i;
    }

    internal void RefreshWeek()
    {
        var history = _shell.PlayerStats?.History;
        var picked = WeekIndex >= 0 && WeekIndex < _weeks.Count ? _weeks[WeekIndex] : (DateOnly?)null;
        _weeks = history?.Account is { } account ? WeeklyReview.Weeks(history, account.Puuid) : [];
        HasWeek = _weeks.Count > 0;
        if (!HasWeek)
        {
#pragma warning disable MVVMTK0034 // Set without OnWeekIndexChanged.
            _weekIndex = -1;
#pragma warning restore MVVMTK0034
            OnPropertyChanged(nameof(WeekIndex));
            OnPropertyChanged(nameof(CanOlderWeek));
            OnPropertyChanged(nameof(CanNewerWeek));
            return;
        }
        // The week shown before, else the last full one (this week only when it's the only one).
        var thisWeek = WeeklyReview.Monday(DateTime.Now);
        var index = picked is { } p && _weeks.Contains(p) ? _weeks.ToList().IndexOf(p)
            : _weeks.ToList().FindIndex(w => w < thisWeek) is var full and >= 0 ? full : 0;
        if (index == WeekIndex) ShowWeek();
        else WeekIndex = index;
        OnPropertyChanged(nameof(CanOlderWeek));
        OnPropertyChanged(nameof(CanNewerWeek));
    }

    private void ShowWeek()
    {
        var main = Main;
        if (WeekIndex < 0 || WeekIndex >= _weeks.Count || main?.RiotHistory is not { Account: { } account } history) return;
        var monday = _weeks[WeekIndex];
        var review = WeeklyReview.For(history, account.Puuid, monday, main.LpByMatch());
        if (review is null) return;
        var game = _shell.Game;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        WeekLabel = WeekName(monday);
        WeekText = Summary(review, k => byKey.GetValueOrDefault(k)?.Name);

        var tiles = new List<InsightTileViewModel>
        {
            new(L.T("Games"), review.Games.ToString(L.Culture),
                PlayerStatsFormat.Record(review.Wins, review.Losses) + " · " + Pct(review.WinRate)
                    + (review.AramGames > 0 && review.RiftGames > 0 ? " · " + L.F("{0} on the Rift, {1} ARAM", review.RiftGames, review.AramGames) : ""),
                Palette.Hex(Hex(review.WinRate))),
        };
        if (review.Lp is { } lp && review.LpQueue is { } queue)
            tiles.Add(new(L.T("LP"), L.F("{0} LP", GameTimelineViewModel.Signed(lp)),
                MainWindowViewModel.QueueName(queue) + (review.LpEstimated ? " · " + L.T("about: some changes span several games") : ""),
                Palette.Hex(lp > 0 ? Palette.Good : lp < 0 ? Palette.Bad : Palette.Muted)));
        WeekTiles = tiles;
        WeekDays = review.ByDay.Select((results, d) => new WeekDayViewModel(monday.AddDays(d).ToString("ddd", L.Culture),
            results.Select(w => new Controls.Pip(w, w ? L.T("Victory") : L.T("Defeat"))).ToList(),
            results.Count == 0 ? "" : PlayerStatsFormat.Record(results.Count(w => w), results.Count(w => !w)))).ToList();

        var champions = new List<WeekChampionViewModel>();
        void Add(string label, ChampionWeek? c)
        {
            if (c is null || byKey.GetValueOrDefault(c.Champion) is not { } info) return;
            champions.Add(new WeekChampionViewModel(_shell, label, info, AssetUrls.ChampionSquare(game.Version, info.ImageFile),
                PlayerStatsFormat.Record(c.Wins, c.Games - c.Wins) + " · " + Pct(c.WinRate), Palette.Hex(Hex(c.WinRate)), c.WinRate, c.Games));
        }
        Add(L.T("Best champion"), review.Best);
        Add(L.T("Hardest champion"), review.Worst);
        WeekChampions = champions;
        OnPropertyChanged(nameof(HasWeekChampions));

        var stats = new List<WeekStatViewModel>();
        if (review.Better is { } better) stats.Add(new WeekStatViewModel(L.T("Better"), StatLine(better), Palette.Hex(Palette.Good), "trending-up"));
        if (review.WorkOn is { } workOn) stats.Add(new WeekStatViewModel(L.T("To work on"), StatLine(workOn), Palette.Hex(Palette.Bad), "trending-down"));
        WeekStats = stats;
        OnPropertyChanged(nameof(HasWeekStats));
        var before = review.Stats.FirstOrDefault()?.BeforeGames ?? 0;
        WeekNote = review.RiftGames < WeeklyReview.MinWeekGames
            ? L.F("“Better” and “To work on” show once you've played {0} or more Summoner's Rift games in the week.", WeeklyReview.MinWeekGames)
            : before == 0 ? L.F("“Better” and “To work on” show once you have {0} or more earlier games in the same roles to compare with.", WeeklyReview.MinBeforeGames)
            : stats.Count == 0 ? L.F("Summoner's Rift: your stats were close to your last {0} games in the same roles.", before)
            : L.F("Summoner's Rift, against your last {0} games in the same roles. All queues count for games, LP and champions.", before);
    }

    /// <summary>"Dec 8 – 14", or "This week so far".</summary>
    internal static string WeekName(DateOnly monday) =>
        monday == WeeklyReview.Monday(DateTime.Now) ? L.T("This week so far")
            : L.F("{0} – {1}", L.MonthDay(monday.ToDateTime(TimeOnly.MinValue)), L.MonthDay(monday.AddDays(6).ToDateTime(TimeOnly.MinValue)));

    /// <summary>"7–5 in 12 games · +45 LP · best: Ahri (4–1)": the card's takeaway and the notification's text.</summary>
    internal static string Summary(WeekReview review, Func<int, string?> name)
    {
        var parts = new List<string> { L.F("{0} in {1}", PlayerStatsFormat.Record(review.Wins, review.Losses), L.P("{0} game", "{0} games", review.Games)) };
        if (review.Lp is { } lp) parts.Add((review.LpEstimated ? "~" : "") + L.F("{0} LP", GameTimelineViewModel.Signed(lp)));
        if (review.Best is { } best && name(best.Champion) is { } bestName)
            parts.Add(L.F("best: {0} ({1})", bestName, PlayerStatsFormat.Record(best.Wins, best.Games - best.Wins)));
        if (review.WorkOn is { } workOn) parts.Add(L.F("to work on: {0}", StatName(workOn.Stat)));
        return string.Join(" · ", parts);
    }

    internal static string StatName(WeekStat stat) => stat switch
    {
        WeekStat.CsPerMinute => L.T("CS a minute"),
        WeekStat.Kda => L.T("KDA"),
        WeekStat.Deaths => L.T("deaths a game"),
        WeekStat.VisionPerMinute => L.T("vision a minute"),
        WeekStat.KillParticipation => L.T("kill participation"),
        WeekStat.DamageShare => L.T("damage share"),
        _ => L.T("gold a minute"),
    };

    private static string StatValue(WeekStat stat, double v) => stat switch
    {
        WeekStat.KillParticipation or WeekStat.DamageShare => v.ToString("P0", L.Culture),
        WeekStat.GoldPerMinute => v.ToString("N0", L.Culture),
        WeekStat.VisionPerMinute => v.ToString("0.00", L.Culture),
        _ => v.ToString("0.0", L.Culture),
    };

    /// <summary>"CS a minute: 6.8, from 6.1 before".</summary>
    private static string StatLine(WeekStatChange s) =>
        L.F("{0}: {1}, from {2} before", StatName(s.Stat), StatValue(s.Stat, s.Week), StatValue(s.Stat, s.Before));
}

/// <summary>The week's best or hardest champion; click opens it.</summary>
public sealed partial class WeekChampionViewModel(IShell shell, string label, ChampionInfo champion, string iconUrl, string recordText, IBrush brush,
    double winRate = double.NaN, int games = int.MaxValue)
{
    public double WinRate { get; } = winRate;
    public int Games { get; } = games;
    public string Label { get; } = label;
    public string Name => champion.Name;
    public string IconUrl { get; } = iconUrl;
    public string RecordText { get; } = recordText;
    public IBrush RecordBrush { get; } = brush;

    [RelayCommand]
    private void Open() => shell.OpenChampion(champion.Id, ChampionTab.Builds);
}

/// <summary>"Better · CS a minute: 6.8, from 6.1 before".</summary>
public sealed record WeekStatViewModel(string Label, string Text, IBrush Brush, string Icon);

/// <summary>A day of the week in review: its short name, a square per game (oldest at the bottom) and its record.</summary>
public sealed record WeekDayViewModel(string DayText, IReadOnlyList<Controls.Pip> Pips, string RecordText);
