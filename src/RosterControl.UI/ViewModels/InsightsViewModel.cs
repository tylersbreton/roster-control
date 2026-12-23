using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Insights' pages (each its own entry in MY HISTORY): the overview (the week, form, stats over time, champions, when
/// you play, goals); Roles (one role at a time, or ARAM: early game, objectives, the death map, the role's own card,
/// lead curves, its champions, its matchups and a stat over time, and every role side by side); Matchups (lane
/// opponents, opponents you beat or lose to, players you play with).
/// </summary>
public enum InsightsPage
{
    Overview,
    Roles,
    Matchups,
}

/// <summary>Which games Insights reads.</summary>
public enum InsightsQueue
{
    Rift,
    RankedSolo,
    RankedFlex,
    NormalDraft,
    Aram,
}

/// <summary>
/// Insights (My history): patterns in the player's own games, each a chart with a one-line takeaway: form over time and
/// games a week, champions (record, KDA, CS a minute), when they play (weekday, time of day, game of a sitting), roles and
/// lane opponents, the early game from the games' timelines, and the goals they set. A bucket with fewer than <see cref="Few"/> games is drawn faded and never
/// quoted in a takeaway. Works over however many games are stored.
/// </summary>
public partial class InsightsViewModel : ObservableObject, IPage, IPlayerStatsPage
{
    /// <summary>Fewer games than this in a bucket and it says nothing.</summary>
    internal const int Few = 3;

    /// <summary>The Roles page's ARAM chip (beside the five roles).</summary>
    internal const string AramChoice = "ARAM";

    private readonly IShell _shell;
    /// <summary>The Roles page: the Summoner's Rift queue to go back to from ARAM.</summary>
    private InsightsQueue _riftQueue = InsightsQueue.Rift;

    public InsightsViewModel(IShell shell, InsightsPage page = InsightsPage.Overview)
    {
        _shell = shell;
        Page = page;
        // The Roles page has ARAM as a role, not a queue.
        QueueOptions =
        [
            new InsightsQueueChoice(InsightsQueue.Rift, L.T("Summoner's Rift")), new InsightsQueueChoice(InsightsQueue.RankedSolo, L.T("Ranked Solo/Duo")),
            new InsightsQueueChoice(InsightsQueue.RankedFlex, L.T("Ranked Flex")), new InsightsQueueChoice(InsightsQueue.NormalDraft, L.T("Normal draft")),
            .. page == InsightsPage.Roles ? Array.Empty<InsightsQueueChoice>() : [new InsightsQueueChoice(InsightsQueue.Aram, L.T("ARAM"))],
        ];
        QueueOptions[0].IsSelected = true;
        RoleOptions = page == InsightsPage.Roles
            ? new ObservableCollection<FilterOption>(PositionInfo.All.Select(p => new FilterOption(p.DisplayName(), p, AssetUrls.PositionIcon(p)))
                .Append(new FilterOption("ARAM", AramChoice)))
            : new ObservableCollection<FilterOption>(
                new[] { new FilterOption(L.T("All roles"), null, iconKind: "layout-grid") }
                    .Concat(PositionInfo.All.Select(p => new FilterOption(p.DisplayName(), p, AssetUrls.PositionIcon(p)))));
        if (page == InsightsPage.Roles) _role = Position.Middle;
        SyncRoleChips();
        Trend = new StatTrendViewModel(shell, page == InsightsPage.Roles ? "insights.roles.trend.stat" : "insights.trend.stat",
            [TrendStat.CsPerMinute, TrendStat.Kda, TrendStat.VisionPerMinute, TrendStat.DamageShare, TrendStat.KillParticipation, TrendStat.GoldPerMinute]);
        Trend.ChampionChanged += UpdateTrend;
    }

    public InsightsPage Page { get; }
    public bool IsOverview => Page == InsightsPage.Overview;
    public bool IsRolesPage => Page == InsightsPage.Roles;
    public bool IsMatchupsPage => Page == InsightsPage.Matchups;

    /// <summary>The Roles page with ARAM picked.</summary>
    public bool IsAramPicked => IsRolesPage && Queue == InsightsQueue.Aram;

    /// <summary>The queue chips: not for ARAM on the Roles page (ARAM is one queue).</summary>
    public bool ShowQueueChips => !IsAramPicked;

    private void SyncRoleChips()
    {
        foreach (var o in RoleOptions)
            o.IsSelected = o.Value is string ? IsAramPicked : !IsAramPicked && Equals(o.Value as Position?, Role);
        OnPropertyChanged(nameof(FilterSummary));
    }

    /// <summary>Phones: the queue and role picked, on the button that opens them in a sheet.</summary>
    public string FilterSummary
    {
        get
        {
            var queue = QueueOptions.FirstOrDefault(q => q.Queue == Queue)?.Label ?? L.T("ARAM");
            if (IsAramPicked || !ShowRoleFilter) return queue;
            var role = RoleOptions.FirstOrDefault(o => o.IsSelected)?.Label ?? L.T("All roles");
            return queue + " · " + role;
        }
    }

    [ObservableProperty]
    private bool _filtersOpen;

    [RelayCommand]
    private void OpenFilters() => FiltersOpen = true;

    /// <summary>Any stat over time: CS a minute, KDA, vision, damage share, kill participation or gold, for one champion or all.</summary>
    public StatTrendViewModel Trend { get; }

    private IReadOnlyList<(RiotMatch Match, RiotPlayer Me)> _games = [];
    private Dictionary<int, ChampionInfo> _byKey = [];

    private void UpdateTrend()
    {
        var champion = Trend.Champion?.Value;
        var games = champion is { } key ? _games.Where(g => g.Me.Champion == key).ToList() : _games;
        Trend.Update(games, _games, k => _byKey.GetValueOrDefault(k)?.Name ?? "?", champion is { } c ? _byKey.GetValueOrDefault(c)?.Name : null);
    }

    /// <summary>Summoner's Rift roles to narrow the page to (not for ARAM).</summary>
    public ObservableCollection<FilterOption> RoleOptions { get; }

    [ObservableProperty]
    private Position? _role;

    /// <summary>The role chips: roles don't apply to ARAM (the Roles page always has its own, ARAM among them).</summary>
    public bool ShowRoleFilter => IsRolesPage || Queue != InsightsQueue.Aram;

    partial void OnRoleChanged(Position? value)
    {
        SyncRoleChips();
        if (IsRolesPage && value is { } role) Trend.Stat = RoleStat(role);
        Refresh();
    }

    [RelayCommand]
    private void SetRole(FilterOption option)
    {
        if (option.Value is string)
        {
            if (IsAramPicked) return;
            _riftQueue = Queue;
            Queue = InsightsQueue.Aram;
            return;
        }
        if (IsAramPicked)
        {
            // Back to the Rift: the queue first, without a refresh of its own; the role's refresh follows.
            BackToRift();
            if (Equals(Role, option.Value as Position?)) { SyncRoleChips(); Refresh(); return; }
        }
        Role = option.Value as Position?;
    }

    /// <summary>The Roles page from ARAM back to the Summoner's Rift queue it was on, without a refresh (the caller's follows).</summary>
    private void BackToRift()
    {
#pragma warning disable MVVMTK0034 // Set without OnQueueChanged's refresh.
        _queue = _riftQueue;
#pragma warning restore MVVMTK0034
        foreach (var q in QueueOptions) q.IsSelected = q.Queue == Queue;
        OnPropertyChanged(nameof(Queue));
        OnPropertyChanged(nameof(IsAramPicked));
        OnPropertyChanged(nameof(ShowQueueChips));
    }

    /// <summary>The stat a role's trend opens on: what the role is judged by.</summary>
    internal static TrendStat RoleStat(Position role) => role switch
    {
        Position.Support => TrendStat.VisionPerMinute,
        Position.Jungle => TrendStat.KillParticipation,
        Position.Bottom => TrendStat.DamageShare,
        _ => TrendStat.CsPerMinute,
    };

    public string Title => Page switch
    {
        InsightsPage.Roles => L.T("Roles"),
        InsightsPage.Matchups => L.T("Matchups"),
        _ => L.T("Insights"),
    };
    public MainWindowViewModel? Main => _shell as MainWindowViewModel;
    public IReadOnlyList<InsightsQueueChoice> QueueOptions { get; }

    [ObservableProperty]
    private InsightsQueue _queue;

    [ObservableProperty]
    private bool _hasAccount;

    [ObservableProperty]
    private bool _hasGames;

    [ObservableProperty]
    private string _emptyText = "";

    [ObservableProperty]
    private string _summaryText = "";

    // Form
    [ObservableProperty] private IReadOnlyList<TrendPoint> _formPoints = [];
    [ObservableProperty] private string _formText = "";
    [ObservableProperty] private IReadOnlyList<BarItem> _weekBars = [];
    [ObservableProperty] private string _weeksText = "";

    // Champions
    public ObservableCollection<InsightChampionViewModel> Champions { get; } = [];
    [ObservableProperty] private string _championsText = "";

    // When you play
    [ObservableProperty] private IReadOnlyList<BarItem> _weekdayBars = [];
    [ObservableProperty] private string _weekdayText = "";
    [ObservableProperty] private IReadOnlyList<BarItem> _timeBars = [];
    [ObservableProperty] private string _timeText = "";
    [ObservableProperty] private IReadOnlyList<BarItem> _sessionBars = [];
    [ObservableProperty] private string _sessionText = "";

    // Lane opponents
    [ObservableProperty] private bool _showRoles;
    public ObservableCollection<InsightOpponentViewModel> Beats { get; } = [];
    public ObservableCollection<InsightOpponentViewModel> Struggles { get; } = [];
    [ObservableProperty] private string _opponentsText = "";

    // Played with
    public ObservableCollection<InsightTeammateViewModel> Teammates { get; } = [];
    [ObservableProperty] private string _teammatesText = "";
    public bool HasTeammates => Teammates.Count > 0;

    // Goals
    public ObservableCollection<GoalViewModel> Goals { get; } = [];
    public bool HasGoals => Goals.Count > 0;

    public Func<double, string> PercentFormat { get; } = v => (v * 100).ToString("0", L.Culture) + "%";
    public Func<double, string> DateFormat { get; } = v => L.MonthDay(DateTimeOffset.FromUnixTimeSeconds((long)v).ToLocalTime().DateTime);

    partial void OnQueueChanged(InsightsQueue value)
    {
        foreach (var q in QueueOptions) q.IsSelected = q.Queue == value;
        OnPropertyChanged(nameof(ShowRoleFilter));
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(IsAramPicked));
        OnPropertyChanged(nameof(ShowQueueChips));
        // ARAM has no roles: a picked role goes (and refreshes the page), else refresh here. The Roles page keeps its
        // role for when it goes back to the Rift.
        if (value == InsightsQueue.Aram && Role is not null && !IsRolesPage) Role = null;
        else
        {
            SyncRoleChips();
            Refresh();
        }
    }

    [RelayCommand]
    private void SetQueue(InsightsQueueChoice choice) => Queue = choice.Queue;

    [RelayCommand]
    private Task OpenSettings() => Main?.NavigateAsync(Section.Settings) ?? Task.CompletedTask;

    [RelayCommand]
    private Task OpenGoals() => Main?.NavigateAsync(Section.Rank) ?? Task.CompletedTask;

    [RelayCommand]
    private Task OpenRoles() => Main?.NavigateAsync(Section.RoleInsights) ?? Task.CompletedTask;

    [RelayCommand]
    private Task OpenMatchups() => Main?.NavigateAsync(Section.MatchupInsights) ?? Task.CompletedTask;

    public Task OnNavigatedToAsync()
    {
        if (IsRolesPage && MostPlayed() is { } most)
        {
            // Opens on the role played most, every time (ARAM when there are no Summoner's Rift games).
            if (most is Position role)
            {
                if (IsAramPicked) BackToRift();
                if (Role != role) { Role = role; return Task.CompletedTask; }
                SyncRoleChips();
            }
            else if (!IsAramPicked)
            {
                _riftQueue = Queue;
                Queue = InsightsQueue.Aram;
                return Task.CompletedTask;
            }
        }
        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>The Roles page: the role played most in the picked Summoner's Rift queue, else ARAM if any; null without games.</summary>
    private object? MostPlayed()
    {
        if (_shell.PlayerStats?.History is not { Account: { } account } history) return null;
        var queue = IsAramPicked ? _riftQueue : Queue;
        var roles = history.Matches.Where(m => !m.Remake && InQueue(queue, m)).Select(m => m.Player(account.Puuid)?.Role).OfType<Position>()
            .GroupBy(r => r).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => (Position?)g.Key).FirstOrDefault();
        if (roles is { } role) return role;
        return history.Matches.Any(m => !m.Remake && m.Queue == RiotQueues.Aram && m.Player(account.Puuid) is not null) ? AramChoice : null;
    }

    public void OnPlayerStatsChanged() => Refresh();

    internal static bool InQueue(InsightsQueue queue, RiotMatch m) => queue switch
    {
        InsightsQueue.RankedSolo => m.Queue == RiotQueues.RankedSolo,
        InsightsQueue.RankedFlex => m.Queue == RiotQueues.RankedFlex,
        InsightsQueue.NormalDraft => m.Queue == RiotQueues.NormalDraft,
        InsightsQueue.Aram => m.Queue == RiotQueues.Aram,
        _ => RiotQueues.ModeOf(m.Queue) == RiotGameMode.Rift,
    };

    private static string Hex(double rate) => double.IsNaN(rate) ? Palette.Muted : rate >= 0.55 ? Palette.Good : rate <= 0.45 ? Palette.Bad : Palette.Gold;
    private static string Pct(double rate) => PlayerStatsFormat.Percent(rate);

    private static BarItem Bar<T>(Bucket<T> b, string label) =>
        new(label, b.Games == 0 ? 0 : b.WinRate, b.Games == 0 ? "" : Pct(b.WinRate),
            label + " · " + (b.Games == 0 ? L.T("No games") : L.P("{0} game", "{0} games", b.Games) + " · " + PlayerStatsFormat.Record(b.Wins, b.Losses)),
            Hex(b.WinRate), b.Games < Few);

    /// <summary>"You win 61% on Saturdays and 42% on Mondays": the best and worst buckets with enough games.</summary>
    private static string BestWorst<T>(IReadOnlyList<Bucket<T>> buckets, Func<T, string> name, string format)
    {
        var solid = buckets.Where(b => b.Games >= Few).ToList();
        if (solid.Count < 2) return L.T("Play a few more games for this to say something.");
        var best = solid.MaxBy(b => b.WinRate)!;
        var worst = solid.MinBy(b => b.WinRate)!;
        if (best.WinRate - worst.WinRate < 0.05) return L.T("About the same throughout.");
        return string.Format(L.Culture, format, Pct(best.WinRate), name(best.Key), Pct(worst.WinRate), name(worst.Key));
    }

    /// <summary>How many of the latest games the breakdowns set beside all of them.</summary>
    public const int RecentGames = 10;

    /// <summary>Your damage, damage taken, CS and healing over these games, split into parts.</summary>
    [ObservableProperty] private IReadOnlyList<BreakdownViewModel> _gameBreakdowns = [];

    public bool HasGameBreakdowns => GameBreakdowns.Count > 0;

    internal void Refresh()
    {
        var main = Main;
        var stats = _shell.PlayerStats;
        HasAccount = stats?.History.Account is not null;
        if (IsOverview) RefreshWeek();
        Champions.Clear();
        Beats.Clear();
        Struggles.Clear();
        Teammates.Clear();
        ClearPeople();
        Goals.Clear();
        if (main is null || stats?.History.Account is not { } account)
        {
            HasGames = false;
            EmptyText = L.T("Connect your Riot account in Settings to see insights from your games.");
            OnPropertyChanged(nameof(HasGoals));
            RefreshEarly();
            return;
        }
        var game = _shell.Game;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        var role = Queue == InsightsQueue.Aram ? null : Role;
        var insights = new PlayerInsights(stats.History, m => InQueue(Queue, m) && (role is null || m.Player(account.Puuid)?.Role == role));
        var games = insights.Games;
        HasGames = games.Count > 0;
        _games = games;
        _byKey = byKey;
        var picked = Trend.Champion?.Value;
        Trend.ChampionChoices = [new Choice<int?>(null, L.T("All champions")), .. games.GroupBy(g => g.Me.Champion).OrderByDescending(g => g.Count())
            .Where(g => byKey.ContainsKey(g.Key)).Select(g => new Choice<int?>(g.Key, byKey[g.Key].Name))];
        Trend.Champion = Trend.ChampionChoices.FirstOrDefault(c => c.Value == picked) ?? Trend.ChampionChoices[0];
        UpdateTrend();
        EmptyText = role is null ? L.T("No games in this queue yet.") : L.T("No games in this queue and role yet.");
        foreach (var goal in main.GoalViewModels()) Goals.Add(goal);
        OnPropertyChanged(nameof(HasGoals));
        if (!HasGames)
        {
            RefreshEarly();
            return;
        }
        GameBreakdowns = BreakdownViewModel.Over(games.Select(g => g.Me).ToList());
        OnPropertyChanged(nameof(HasGameBreakdowns));
        SummaryText = L.F("{0} · {1} · since {2}", L.P("{0} game", "{0} games", games.Count),
            PlayerStatsFormat.Record(insights.Wins, games.Count - insights.Wins), L.MonthDay(games[0].Match.StartedAt.ToLocalTime().DateTime));

        // Form: the last 20 games' win rate at each game, and games a week.
        var form = insights.Form();
        FormPoints = form.Select(p => new TrendPoint(p.At.ToUnixTimeSeconds(), p.WinRate,
            L.F("{0} · {1} over the last {2} games", L.MonthDay(p.At.ToLocalTime().DateTime), Pct(p.WinRate), p.Window))).ToList();
        if (games.Count >= 40)
        {
            double Rate(int skip) => games.SkipLast(skip).TakeLast(20).Count(g => g.Me.Win) / 20.0;
            var now = Rate(0);
            var before = Rate(20);
            FormText = Math.Abs(now - before) < 0.05 ? L.F("Last 20 games: {0}, about the same as the 20 before.", Pct(now))
                : now > before ? L.F("Last 20 games: {0}, up from {1} the 20 before.", Pct(now), Pct(before))
                : L.F("Last 20 games: {0}, down from {1} the 20 before.", Pct(now), Pct(before));
        }
        else
        {
            var last = games.TakeLast(20).ToList();
            FormText = L.F("Last {0} games: {1}.", last.Count, Pct((double)last.Count(g => g.Me.Win) / last.Count));
        }
        var weeks = insights.Weeks();
        var shownWeeks = weeks.TakeLast(16).ToList();
        WeekBars = shownWeeks.Select(w => new BarItem(L.MonthDay(w.Key.ToDateTime(TimeOnly.MinValue)), w.Games, w.Games.ToString(L.Culture),
            L.F("Week of {0} · {1}", L.MonthDay(w.Key.ToDateTime(TimeOnly.MinValue)), w.Games == 0 ? L.T("No games")
                : L.P("{0} game", "{0} games", w.Games) + " · " + PlayerStatsFormat.Record(w.Wins, w.Losses)), Palette.Gold, w.Games < Few)).ToList();
        var played = weeks.Where(w => w.Games > 0).ToList();
        WeeksText = played.Count == 0 ? "" : L.F("About {0} games a week; your busiest week had {1}.",
            Math.Round(played.Average(w => w.Games)).ToString(L.Culture), played.Max(w => w.Games));

        // Champions.
        var champions = insights.Champions();
        var mostGames = Math.Max(1, champions.Select(c => c.Games).DefaultIfEmpty(1).Max());
        foreach (var c in champions.Take(12))
            if (byKey.GetValueOrDefault(c.Champion) is { } info)
                Champions.Add(new InsightChampionViewModel(_shell, info, AssetUrls.ChampionSquare(game.Version, info.ImageFile), c, (double)c.Games / mostGames, Hex(c.WinRate)));
        var solid = champions.Where(c => c.Games >= Few).ToList();
        string Name(int key) => byKey.GetValueOrDefault(key)?.Name ?? "?";
        if (solid.Count == 0) ChampionsText = L.T("Play a few more games for this to say something.");
        else
        {
            var best = solid.MaxBy(c => c.WinRate)!;
            var worst = solid.Where(c => c.WinRate < 0.5).MinBy(c => c.WinRate);
            ChampionsText = worst is not null && worst.Champion != best.Champion
                ? L.F("Best: {0}, {1} in {2} games. Holding you back: {3}, {4} in {5}.", Name(best.Champion), Pct(best.WinRate), best.Games, Name(worst.Champion), Pct(worst.WinRate), worst.Games)
                : L.F("Best: {0}, {1} in {2} games.", Name(best.Champion), Pct(best.WinRate), best.Games);
        }

        // When you play.
        var weekdays = insights.Weekdays();
        WeekdayBars = weekdays.Select(b => Bar(b, L.Culture.DateTimeFormat.GetAbbreviatedDayName(b.Key))).ToList();
        WeekdayText = BestWorst(weekdays, d => L.Culture.DateTimeFormat.GetDayName(d), L.T("You win {0} on {1} and {2} on {3}."));
        var times = insights.TimesOfDay();
        static string Hours(int block) => $"{block * 4}–{block * 4 + 4}";
        static string Clock(int block) => $"{block * 4:00}:00–{(block * 4 + 4) % 24:00}:00";
        TimeBars = times.Select(b => Bar(b, Hours(b.Key))).ToList();
        TimeText = BestWorst(times, Clock, L.T("You win {0} from {1} and {2} from {3}."));
        var sessions = insights.SessionGames();
        string Nth(int n) => n == 5 ? L.T("5th+") : L.Ordinal(n);
        SessionBars = sessions.Select(b => Bar(b, Nth(b.Key))).ToList();
        var early = sessions.Where(b => b.Key <= 2).Aggregate((Games: 0, Wins: 0), (a, b) => (a.Games + b.Games, a.Wins + b.Wins));
        var late = sessions.Where(b => b.Key >= 4).Aggregate((Games: 0, Wins: 0), (a, b) => (a.Games + b.Games, a.Wins + b.Wins));
        SessionText = early.Games >= Few && late.Games >= Few
            ? L.F("Your first two games of a sitting: {0}. From the fourth on: {1}.", Pct((double)early.Wins / early.Games), Pct((double)late.Wins / late.Games))
            : L.T("Play a few more games for this to say something.");

        // Lane opponents (Summoner's Rift).
        ShowRoles = Queue != InsightsQueue.Aram;
        var opponents = insights.Opponents().Where(o => o.Games >= 2).ToList();
        foreach (var o in opponents.Where(o => o.WinRate > 0.5).OrderByDescending(o => o.WinRate).ThenByDescending(o => o.Games).Take(5))
            if (byKey.GetValueOrDefault(o.Key) is { } info) Beats.Add(new InsightOpponentViewModel(_shell, info, AssetUrls.ChampionSquare(game.Version, info.ImageFile), o, MostPlayedAgainst(o.Key)));
        foreach (var o in opponents.Where(o => o.WinRate < 0.5).OrderBy(o => o.WinRate).ThenByDescending(o => o.Games).Take(5))
            if (byKey.GetValueOrDefault(o.Key) is { } info) Struggles.Add(new InsightOpponentViewModel(_shell, info, AssetUrls.ChampionSquare(game.Version, info.ImageFile), o, MostPlayedAgainst(o.Key)));
        OpponentsText = Struggles.Count > 0 ? L.F("Hardest lane for you: {0} ({1}).", Struggles[0].Name, Struggles[0].RecordText)
            : Beats.Count > 0 ? L.F("You beat {0} most ({1}).", Beats[0].Name, Beats[0].RecordText) : L.T("Play a few more games for this to say something.");

        // Played with: players on your team in two or more of these games.
        foreach (var t in insights.Teammates().Take(10))
            Teammates.Add(new InsightTeammateViewModel(main, t,
                t.Champions.Select(k => byKey.GetValueOrDefault(k)).OfType<ChampionInfo>().Select(c => new GameIconViewModel(AssetUrls.ChampionSquare(game.Version, c.ImageFile), c.Name)).ToList()));
        OnPropertyChanged(nameof(HasTeammates));
        TeammatesText = Teammates.Count == 0 ? L.T("Nobody was on your team in two or more of these games.")
            : L.F("You've played most with {0}: {1} together.", Teammates[0].RiotId, Teammates[0].RecordText);
        RefreshPeople(main, insights, byKey, game);

        RefreshEarly();

        // Your champion most played into an opponent: clicking the opponent opens that champion's matchups.
        string? MostPlayedAgainst(int opponent) => games
            .Where(g => GameRecaps.Opponent(g.Match, g.Me)?.Champion == opponent)
            .GroupBy(g => g.Me.Champion).OrderByDescending(g => g.Count()).Select(g => byKey.GetValueOrDefault(g.Key)?.Id).FirstOrDefault();
    }
}

public sealed partial class InsightsQueueChoice(InsightsQueue queue, string label) : ObservableObject
{
    public InsightsQueue Queue { get; } = queue;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A champion's line: record, KDA, CS a minute, a bar for games played; click opens the champion.</summary>
public sealed partial class InsightChampionViewModel(IShell shell, ChampionInfo champion, string iconUrl, ChampionPerformance stats, double share, string hex) : ObservableObject
{
    /// <summary>The Roles page: the gold lead at 15 in the role ("+320 gold at 15"); else empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLead))]
    private string _leadText = "";

    [ObservableProperty]
    private IBrush _leadBrush = Palette.Hex(Palette.Muted);

    public bool HasLead => LeadText.Length > 0;

    public ChampionInfo Champion { get; } = champion;
    public string Name => Champion.Name;
    public string IconUrl { get; } = iconUrl;
    public string RecordText { get; } = PlayerStatsFormat.Record(stats.Wins, stats.Games - stats.Wins);
    public string WinRateText { get; } = PlayerStatsFormat.Percent(stats.WinRate);
    public double WinRate { get; } = stats.WinRate;
    public int Games { get; } = stats.Games;
    public IBrush WinRateBrush { get; } = Palette.Hex(hex);
    public string DetailText { get; } = L.F("{0} KDA · {1} CS/min", stats.Kda.ToString("0.0", L.Culture), stats.CsPerMinute.ToString("0.0", L.Culture));
    /// <summary>Games played as a share of the most-played champion's, for the bar (0–100).</summary>
    public double Share { get; } = share * 100;
    public bool Weak { get; } = stats.Games < InsightsViewModel.Few;
    public double RowOpacity => Weak ? 0.6 : 1;

    [RelayCommand]
    private void Open() => shell.OpenChampion(Champion.Id, ChampionTab.Builds);
}

/// <summary>A lane opponent you beat or lose to; click opens your champion's matchups against them.</summary>
public sealed partial class InsightOpponentViewModel(IShell shell, ChampionInfo opponent, string iconUrl, Bucket<int> record, string? yourChampion)
{
    public string Name => opponent.Name;
    public string IconUrl { get; } = iconUrl;
    public string RecordText { get; } = PlayerStatsFormat.Record(record.Wins, record.Losses);
    public string WinRateText { get; } = PlayerStatsFormat.Percent(record.WinRate);
    public double WinRate { get; } = record.WinRate;
    public int Games { get; } = record.Games;
    public IBrush WinRateBrush { get; } = PlayerStatsFormat.Brush(record.WinRate);

    [RelayCommand]
    private void Open() => shell.OpenChampion(yourChampion ?? opponent.Id, ChampionTab.Matchups);
}

/// <summary>A player who was on your team in several games; click lists those games in Match history.</summary>
public sealed partial class InsightTeammateViewModel(MainWindowViewModel main, Teammate teammate, IReadOnlyList<GameIconViewModel> champions, bool against = false)
{
    /// <summary>Their own numbers in your games: role, KDA, share of their team's damage.</summary>
    public string StatsText { get; } = InsightsViewModel.PersonStats(teammate.Role, teammate.Kda, teammate.DamageShare);
    public bool HasStats => StatsText.Length > 0;

    public string RiotId => teammate.RiotId;
    public string RecordText { get; } = PlayerStatsFormat.Record(teammate.Wins, teammate.Games - teammate.Wins) + " · " + PlayerStatsFormat.Percent(teammate.WinRate);
    public IBrush WinRateBrush { get; } = PlayerStatsFormat.Brush(teammate.WinRate);
    public double WinRate { get; } = teammate.WinRate;
    public int Games { get; } = teammate.Games;
    public string LastText { get; } = L.F("Last {0}", L.MonthDay(teammate.LastPlayed.ToLocalTime().DateTime));
    public IReadOnlyList<GameIconViewModel> Champions { get; } = champions;

    [RelayCommand]
    private async Task Open()
    {
        await main.NavigateAsync(Section.Games);
        main.Games?.ShowWith(teammate.Puuid, teammate.RiotId, against);
    }
}
