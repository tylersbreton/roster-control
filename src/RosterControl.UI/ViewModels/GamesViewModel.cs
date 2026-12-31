using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>Which games the Games page lists.</summary>
public enum GamesQueue
{
    All,
    RankedSolo,
    RankedFlex,
    NormalDraft,
    Aram,
}

/// <summary>
/// Games: the player's own games (Settings → Riot account), newest first: a row each (champion, result, KDA, CS, items,
/// runes, spells) that opens the full scoreboard, filtered by queue, champion and role, with a summary of the games shown.
/// Remakes are listed but left out of the summary, as everywhere else.
/// </summary>
public sealed partial class GamesViewModel : ObservableObject, IPage, IPlayerStatsPage
{
    private const int MaxRows = 300;
    private readonly IShell _shell;
    private Dictionary<int, ChampionInfo> _byKey = [];

    public GamesViewModel(IShell shell)
    {
        _shell = shell;
        QueueOptions =
        [
            new GamesQueueChoice(GamesQueue.All, L.T("All")), new GamesQueueChoice(GamesQueue.RankedSolo, L.T("Ranked Solo/Duo")),
            new GamesQueueChoice(GamesQueue.RankedFlex, L.T("Ranked Flex")), new GamesQueueChoice(GamesQueue.NormalDraft, L.T("Normal draft")),
            new GamesQueueChoice(GamesQueue.Aram, L.T("ARAM")),
        ];
        RoleOptions = new ObservableCollection<FilterOption>(
            new[] { new FilterOption(L.T("All roles"), null, iconKind: "layout-grid") }
                .Concat(PositionInfo.All.Select(p => new FilterOption(p.DisplayName(), p, AssetUrls.PositionIcon(p)))));
        RoleOptions[0].IsSelected = true;
        QueueOptions[0].IsSelected = true;
    }

    public string Title => L.T("Match history");
    public IReadOnlyList<GamesQueueChoice> QueueOptions { get; }
    public ObservableCollection<FilterOption> RoleOptions { get; }
    /// <summary>Every game the filters leave (up to <see cref="MaxRows"/>), newest first; <see cref="Games"/> lists them a page at a time.</summary>
    private IReadOnlyList<GameRowViewModel> _rows = [];

    /// <summary>
    /// The games listed, newest first: a page to start with, then a page more each time the list nears its end
    /// (<see cref="ShowMore"/>). A long history stays quick to filter, and games already listed stay put.
    /// </summary>
    public ObservableCollection<GameRowViewModel> Games { get; } = [];

    /// <summary>How many games a page adds.</summary>
    internal int PageSize { get; set; } = 30;

    /// <summary>
    /// Games listed at once when the list is (re)built; the rest of the first page follows right after the next frame.
    /// The page reaches the screen in about half the time, and a screen holds fewer than this anyway.
    /// </summary>
    internal const int FirstBatch = 8;

    public bool HasMore => Games.Count < _rows.Count;

    /// <summary>Lists the next page of games (the view calls this as the list nears its end).</summary>
    public void ShowMore()
    {
        foreach (var row in _rows.Skip(Games.Count).Take(PageSize)) Games.Add(row);
    }

    /// <summary>
    /// The games with the longest champion name, KDA and CS texts. Only the listed games are built, so the view lays
    /// these out unseen to keep line 2's columns as wide as the widest game's as more pages come in.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<GameRowViewModel> _sizerRows = [];
    public ObservableCollection<GamesChampionViewModel> TopChampions { get; } = [];
    public IShell Shell => _shell;

    /// <summary>The app's shell, for Refresh and the last refresh's error (Settings → Riot account).</summary>
    public MainWindowViewModel? Main => _shell as MainWindowViewModel;

    public bool HasAccount => _shell.PlayerStats is not null;

    /// <summary>The player whose name was clicked in an opened game (a card; a bottom sheet on phones).</summary>
    [ObservableProperty]
    private PlayerDetailsViewModel? _playerDetails;

    [ObservableProperty]
    private bool _isPlayerDetailsOpen;

    internal void ShowPlayer(GameRowViewModel row, GamePlayerViewModel player)
    {
        var together = player.IsYou || Main is not { } main ? null
            : PlayerTogether.For(main.RiotHistory.Matches, row.Me.Player.Puuid, player.Player.Puuid);
        PlayerDetails = new PlayerDetailsViewModel(row, player, together, _shell);
        IsPlayerDetailsOpen = true;
        // Ranks not in yet (or they failed): asked for again.
        if (player.Ranks is null && !row.IsRanksLoading) _ = row.LoadRanksAsync();
    }

    [ObservableProperty]
    private GamesQueue _queue;

    [ObservableProperty]
    private Position? _role;

    /// <summary>Champion name to filter by (part of it is enough).</summary>
    [ObservableProperty]
    private string _championQuery = "";

    [ObservableProperty]
    private bool _hasGames;

    [ObservableProperty]
    private string _emptyText = "";

    [ObservableProperty]
    private string _countText = "";

    [ObservableProperty]
    private string _recordText = "";

    /// <summary>How many of the newest games the summary's strip shows.</summary>
    public const int RecentGames = 20;

    [ObservableProperty] private IReadOnlyList<Controls.Pip> _recentPips = [];
    [ObservableProperty] private string _recentText = "";

    /// <summary>LP each of the newest ranked games brought (faded where a change spans several games).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentLp))]
    private IReadOnlyList<Controls.PipBar> _recentLpBars = [];

    /// <summary>Games by queue, when every queue is shown and there's more than one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQueueMix))]
    private IReadOnlyList<Controls.BarSegment> _queueMix = [];

    public bool HasQueueMix => QueueMix.Count > 0;

    public bool HasRecentLp => RecentLpBars.Any(b => double.IsFinite(b.Value));

    [ObservableProperty]
    private IBrush _recordBrush = Palette.Hex(Palette.Muted);

    [ObservableProperty]
    private string _kdaText = "";

    [ObservableProperty]
    private string _csText = "";

    [ObservableProperty]
    private bool _hasSummary;

    /// <summary>The calendar: games and wins a day, for the games the other filters leave.</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<DateOnly, CalendarDay> _calendarDays = new Dictionary<DateOnly, CalendarDay>();

    /// <summary>A day picked on the calendar: the list shows only its games.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDay), nameof(DayText))]
    private DateOnly? _day;

    public bool HasDay => Day is not null;
    public string DayText => Day is { } d ? L.MonthDay(d.ToDateTime(TimeOnly.MinValue)) : "";
    public bool HasCalendar => CalendarDays.Count > 0;

    partial void OnDayChanged(DateOnly? value) => Refresh();

    /// <summary>
    /// A player picked on Insights: a teammate (Played with), only games they were on your team in; or, with Against, an
    /// opponent (Played against), only games they were on the other team in.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWithPlayer), nameof(WithPlayerText))]
    private (string Puuid, string RiotId, bool Against)? _withPlayer;

    public bool HasWithPlayer => WithPlayer is not null;
    public string WithPlayerText => WithPlayer is { } w ? w.Against ? L.F("Against {0}", w.RiotId) : L.F("With {0}", w.RiotId) : "";

    partial void OnWithPlayerChanged((string Puuid, string RiotId, bool Against)? value) => Refresh();

    [RelayCommand]
    private void ClearWithPlayer() => WithPlayer = null;

    /// <summary>
    /// Lists the games played with a teammate (from Insights → Played with), or against an opponent (Played against),
    /// other filters cleared.
    /// </summary>
    public void ShowWith(string puuid, string riotId, bool against = false)
    {
        ChampionQuery = "";
        Role = null;
        Queue = GamesQueue.All;
        Day = null;
        WithPlayer = (puuid, riotId, against);
    }

    partial void OnCalendarDaysChanged(IReadOnlyDictionary<DateOnly, CalendarDay> value) => OnPropertyChanged(nameof(HasCalendar));

    /// <summary>Clicking a day shows its games; clicking it again shows them all.</summary>
    public void PickDay(DateOnly day) => Day = Day == day ? null : day;

    [RelayCommand]
    private void ClearDay() => Day = null;

    /// <summary>Roles don't apply to ARAM, so the role bar hides there.</summary>
    public bool ShowRoles => Queue != GamesQueue.Aram;

    partial void OnQueueChanged(GamesQueue value)
    {
        foreach (var q in QueueOptions) q.IsSelected = q.Queue == value;
        OnPropertyChanged(nameof(ShowRoles));
        OnPropertyChanged(nameof(FilterSummary));
        Refresh();
    }

    partial void OnRoleChanged(Position? value)
    {
        foreach (var o in RoleOptions) o.IsSelected = Equals(o.Value as Position?, value);
        OnPropertyChanged(nameof(FilterSummary));
        Refresh();
    }

    /// <summary>Phones: the queue and role picked, on the button that opens them in a sheet.</summary>
    public string FilterSummary
    {
        get
        {
            var queue = Queue == GamesQueue.All ? L.T("All queues") : QueueOptions.FirstOrDefault(q => q.Queue == Queue)?.Label ?? "";
            if (!ShowRoles) return queue;
            return queue + " · " + (RoleOptions.FirstOrDefault(o => o.IsSelected)?.Label ?? L.T("All roles"));
        }
    }

    [ObservableProperty]
    private bool _filtersOpen;

    [RelayCommand]
    private void OpenFilters() => FiltersOpen = true;

    partial void OnChampionQueryChanged(string value) => Refresh();

    [RelayCommand]
    private void SetQueue(GamesQueueChoice choice) => Queue = choice.Queue;

    [RelayCommand]
    private void SetRole(FilterOption option) => Role = option.Value as Position?;

    [RelayCommand]
    private void ClearFilters()
    {
        // One rebuild for all of them, not one per filter.
        _clearing = true;
        try
        {
            WithPlayer = null;
            Day = null;
            ChampionQuery = "";
            Role = null;
            Queue = GamesQueue.All;
        }
        finally
        {
            _clearing = false;
        }
        Refresh();
    }

    private bool _clearing;

    [RelayCommand]
    private Task OpenSettings() => Main?.NavigateAsync(Section.Settings) ?? Task.CompletedTask;

    public Task OnNavigatedToAsync()
    {
        Refresh();
        // Coming here is a good moment to look for new games (the list shows that it's looking).
        Main?.RefreshRiotOnVisit();
        return Task.CompletedTask;
    }

    public void OnPlayerStatsChanged() => Refresh();

    /// <summary>A game to bring into view (a post-game notification); the view scrolls to it.</summary>
    public event EventHandler<GameRowViewModel>? ShowRequested;

    /// <summary>Opens one game (from its post-game notification): filters cleared, its scoreboard open, scrolled to.</summary>
    public void ShowMatch(string matchId)
    {
        if (Queue != GamesQueue.All || Role is not null || ChampionQuery.Length > 0) ClearFilters();
        else Refresh();
        if (_rows.FirstOrDefault(g => g.Match.Id == matchId) is not { } row) return;
        while (!Games.Contains(row)) ShowMore();
        row.IsExpanded = true;
        ShowRequested?.Invoke(this, row);
    }

    /// <summary>A few games per column of line 2 with its longest text (text length stands in for width).</summary>
    private static List<GameRowViewModel> Widest(IReadOnlyList<GameRowViewModel> rows)
    {
        IEnumerable<GameRowViewModel> Top(Func<GameRowViewModel, int> length) => rows.OrderByDescending(length).Take(3);
        return Top(r => r.Me.ChampionName.Length)
            .Concat(Top(r => Math.Max(r.Me.KdaText.Length, r.Me.KdaRatioText.Length)))
            .Concat(Top(r => r.CsPerMinuteText.Length))
            .Distinct()
            .ToList();
    }

    private static bool SameLp(IReadOnlyDictionary<string, GameLp> a, IReadOnlyDictionary<string, GameLp> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var other) && other == p.Value);

    internal static bool InQueue(GamesQueue queue, int riotQueue) => queue switch
    {
        GamesQueue.RankedSolo => riotQueue == RiotQueues.RankedSolo,
        GamesQueue.RankedFlex => riotQueue == RiotQueues.RankedFlex,
        GamesQueue.NormalDraft => riotQueue == RiotQueues.NormalDraft,
        GamesQueue.Aram => riotQueue == RiotQueues.Aram,
        _ => RiotQueues.All.Contains(riotQueue),
    };

    /// <summary>What the listed rows were made from: a visit that finds the same keeps them (a new list rebuilds every row).</summary>
    private object? _builtFrom;
    private IReadOnlyDictionary<string, GameLp>? _builtLp;

    internal void Refresh()
    {
        if (_clearing) return;
        OnPropertyChanged(nameof(HasAccount));
        var stats = _shell.PlayerStats;
        IReadOnlyDictionary<string, GameLp>? lp = null;
        if (stats?.History.Account is { } known)
        {
            lp = Main?.LpByMatch() ?? new Dictionary<string, GameLp>();
            var from = (stats, known.Puuid, Queue, Role, ChampionQuery, WithPlayer, Day, _shell.Game, PageSize);
            if (from.Equals(_builtFrom) && _builtLp is { } builtLp && SameLp(builtLp, lp)) return;
            _builtFrom = from;
            _builtLp = lp;
        }
        else
        {
            _builtFrom = null;
            _builtLp = null;
        }
        var expanded = _rows.Where(g => g.IsExpanded).Select(g => g.Match.Id).ToHashSet();
        _rows = [];
        Games.Clear();
        SizerRows = [];
        TopChampions.Clear();
        if (stats?.History.Account is not { } account)
        {
            HasGames = HasSummary = false;
            QueueMix = [];
            CalendarDays = new Dictionary<DateOnly, CalendarDay>();
            EmptyText = L.T("Connect your Riot account in Settings to see your games here.");
            CountText = "";
            return;
        }
        var game = _shell.Game;
        if (_byKey.Count != game.Champions.Count) _byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        var query = ChampionInfo.Normalize(ChampionQuery);
        var shown = new List<(RiotMatch Match, RiotPlayer Me, ChampionInfo? Champion)>();
        foreach (var match in stats.History.Matches)
        {
            if (!InQueue(Queue, match.Queue) || match.Player(account.Puuid) is not { } me) continue;
            var champion = _byKey.GetValueOrDefault(me.Champion);
            if (query.Length > 0 && champion?.Matches(ChampionQuery) != true) continue;
            if (Role is { } role && (RiotQueues.ModeOf(match.Queue) == RiotGameMode.Aram || me.Role != role)) continue;
            if (WithPlayer is { } with && !match.Players.Any(p => p.Puuid == with.Puuid && (p.Team == me.Team) != with.Against)) continue;
            shown.Add((match, me, champion));
        }
        // The calendar counts what the other filters leave; a picked day then narrows the list and the summary.
        CalendarDays = shown.Where(s => !s.Match.Remake)
            .GroupBy(s => DateOnly.FromDateTime(s.Match.StartedAt.ToLocalTime().DateTime))
            .ToDictionary(g => g.Key, g => new CalendarDay(g.Key, g.Count(), g.Count(x => x.Me.Win)));
        if (Day is { } day) shown = shown.Where(s => DateOnly.FromDateTime(s.Match.StartedAt.ToLocalTime().DateTime) == day).ToList();
        var rows = shown.Take(MaxRows)
            .Select(s => new GameRowViewModel(this, game, s.Match, s.Me, _byKey, account.Puuid) { IsExpanded = expanded.Contains(s.Match.Id), Lp = lp!.GetValueOrDefault(s.Match.Id) })
            .ToList();
        _rows = rows;
        SizerRows = Widest(rows);
        foreach (var row in rows.Take(Math.Min(FirstBatch, PageSize))) Games.Add(row);
        if (rows.Count > Games.Count)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                // Still the same list (a filter change rebuilds it): fill the first page, unless scrolling already did.
                if (!ReferenceEquals(_rows, rows)) return;
                foreach (var row in rows.Skip(Games.Count).Take(PageSize - Games.Count)) Games.Add(row);
            }, Avalonia.Threading.DispatcherPriority.Background);
        HasGames = Games.Count > 0;
        EmptyText = stats.History.Matches.Count == 0
            ? (stats.History.Pending > 0 ? L.T("Your games are being fetched…") : L.T("No games yet. Press Refresh in Settings → Riot account."))
            : L.T("No games match these filters.");
        CountText = shown.Count > MaxRows ? L.F("Newest {0} of {1} games", MaxRows, shown.Count) : L.P("{0} game", "{0} games", shown.Count);

        // The summary: games that count (no remakes).
        var counted = shown.Where(s => !s.Match.Remake).ToList();
        HasSummary = counted.Count > 0;
        QueueMix = [];
        if (!HasSummary) return;
        var wins = counted.Count(s => s.Me.Win);
        var rate = (double)wins / counted.Count;
        RecordText = L.F("{0} · {1}", PlayerStatsFormat.Record(wins, counted.Count - wins), PlayerStatsFormat.Percent(rate));
        RecordBrush = PlayerStatsFormat.Brush(rate);

        // The newest 20: a square each (oldest first), and the LP each ranked one brought.
        var recent = counted.OrderBy(s => s.Match.Start).TakeLast(RecentGames).ToList();
        string Line(RiotMatch m, RiotPlayer me, ChampionInfo? c) =>
            L.F("{0} · {1} · {2}", L.MonthDay(m.StartedAt.ToLocalTime().DateTime), c?.Name ?? "", me.Win ? L.T("Victory") : L.T("Defeat"));
        RecentPips = recent.Select(s =>
        {
            var line = Line(s.Match, s.Me, s.Champion);
            if (lp?.GetValueOrDefault(s.Match.Id) is { } change)
                line += " · " + L.F("{0} LP", GameTimelineViewModel.Signed(change.Change)) + (change.Estimated ? " " + L.T("(about)") : "");
            return new Controls.Pip(s.Me.Win, line);
        }).ToList();
        // Under each square, the LP it brought (ranked games the rank was checked around).
        RecentLpBars = recent.Select(s => lp?.GetValueOrDefault(s.Match.Id) is { } change
            ? new Controls.PipBar(change.Change, Line(s.Match, s.Me, s.Champion) + " · " + L.F("{0} LP", GameTimelineViewModel.Signed(change.Change))
                + (change.Estimated ? " · " + L.T("about: some changes span several games") : ""), change.Estimated)
            : new Controls.PipBar(double.NaN, "")).ToList();
        RecentText = L.F("LAST {0}", recent.Count);

        // All queues: where the games went, a colour per queue (always the same one).
        int Slot(int queue) => queue switch
        {
            RiotQueues.RankedSolo => 0,
            RiotQueues.RankedFlex => 1,
            RiotQueues.NormalDraft => 2,
            RiotQueues.Aram => 3,
            _ => 4,
        };
        var queues = counted.GroupBy(s => Slot(s.Match.Queue)).OrderBy(g => g.Key).ToList();
        QueueMix = Queue == GamesQueue.All && queues.Count > 1
            ? queues.Select(g => new Controls.BarSegment(MainWindowViewModel.OverlayQueueName(g.First().Match.Queue), g.Count(), g.Key,
                L.P("{0} game", "{0} games", g.Count()))).ToList()
            : [];
        double Avg(Func<RiotPlayer, int> f) => counted.Average(s => f(s.Me));
        var kda = (double)counted.Sum(s => s.Me.Kills + s.Me.Assists) / Math.Max(1, counted.Sum(s => s.Me.Deaths));
        KdaText = L.F("{0} KDA · {1} / {2} / {3}", kda.ToString("0.0", L.Culture), Avg(p => p.Kills).ToString("0.0", L.Culture),
            Avg(p => p.Deaths).ToString("0.0", L.Culture), Avg(p => p.Assists).ToString("0.0", L.Culture));
        var minutes = counted.Sum(s => s.Match.Duration) / 60.0;
        CsText = minutes > 0 ? L.F("{0} CS/min", (counted.Sum(s => s.Me.Cs) / minutes).ToString("0.0", L.Culture)) : "";
        foreach (var top in counted.Where(s => s.Champion is not null).GroupBy(s => s.Champion!.Id)
                     .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Count(s => s.Me.Win)).Take(5))
        {
            var c = top.First().Champion!;
            var w = top.Count(s => s.Me.Win);
            TopChampions.Add(new GamesChampionViewModel(c, AssetUrls.ChampionSquare(game.Version, c.ImageFile), PlayerStatsFormat.Record(w, top.Count() - w),
                PlayerStatsFormat.Percent((double)w / top.Count()), PlayerStatsFormat.Brush((double)w / top.Count())));
        }
    }
}

public sealed partial class GamesQueueChoice(GamesQueue queue, string label) : ObservableObject
{
    public GamesQueue Queue { get; } = queue;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A most-played champion in the summary.</summary>
public sealed record GamesChampionViewModel(ChampionInfo Champion, string IconUrl, string RecordText, string WinRateText, IBrush WinRateBrush)
{
    public string Name => Champion.Name;
}

/// <summary>One game in the list: the player's line, and the full scoreboard when opened.</summary>
public sealed partial class GameRowViewModel : ObservableObject
{
    private readonly GamesViewModel _owner;
    private readonly GameDataSnapshot _game;
    private readonly IReadOnlyDictionary<int, ChampionInfo> _byKey;
    private readonly string _puuid;
    private readonly RiotPlayer? _opponent;
    private IReadOnlyList<GameTeamViewModel>? _teams;

    public GameRowViewModel(GamesViewModel owner, GameDataSnapshot game, RiotMatch match, RiotPlayer me, IReadOnlyDictionary<int, ChampionInfo> byKey, string puuid)
    {
        _owner = owner;
        _game = game;
        _byKey = byKey;
        _puuid = puuid;
        Match = match;
        Me = new GamePlayerViewModel(game, match, me, byKey, isYou: true);
        var opponent = me.Role is { } role ? match.Players.FirstOrDefault(p => p.Team != me.Team && p.Role == role) : null;
        _opponent = opponent;
        Opponent = opponent is not null && byKey.GetValueOrDefault(opponent.Champion) is { } oc ? oc : null;
        OpponentIconUrl = Opponent is { } o ? AssetUrls.ChampionSquare(game.Version, o.ImageFile) : null;
        SplashUrl = Me.Champion is { } c ? AssetUrls.ChampionCentered(c.Id) : null;
        SplashFallbackUrl = Me.Champion is { } f ? AssetUrls.ChampionSplash(f.Id) : null;
    }

    /// <summary>The champion's splash art behind the row (as on the champion page's header).</summary>
    public string? SplashUrl { get; }
    public string? SplashFallbackUrl { get; }

    private string ResultHex => Remake ? Palette.Muted : Win ? Palette.Good : Palette.Bad;

    /// <summary>A glow in the result's colour from the left edge, over the art.</summary>
    public IBrush ResultGlow
    {
        get
        {
            var c = Color.Parse(ResultHex);
            return new LinearGradientBrush
            {
                StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
                EndPoint = new Avalonia.RelativePoint(1, 0, Avalonia.RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromArgb(0x48, c.R, c.G, c.B), 0), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.45) },
            };
        }
    }

    public RiotMatch Match { get; }
    public GamePlayerViewModel Me { get; }
    public ChampionInfo? Opponent { get; }
    public string? OpponentIconUrl { get; }
    public bool HasOpponent => Opponent is not null;
    public string OpponentText => Opponent is { } o ? L.F("vs {0}", o.Name) : "";

    public bool Win => Me.Player.Win;
    public bool Remake => Match.Remake;
    public string ResultText => Remake ? L.T("Remake") : Win ? L.T("Victory") : L.T("Defeat");
    public IBrush ResultBrush => Palette.Hex(ResultHex);

    public string QueueText => Controls.GameCardImage.QueueText(Match.Queue);

    /// <summary>The game's LP change, when known: exact, or estimated (several games in one change) with an asterisk.</summary>
    public GameLp? Lp { get; init; }
    public bool HasLp => Lp is not null;
    public string LpText => Lp is { } lp ? PlayerStatsFormat.LpChange(lp.Change, lp.Estimated) : "";
    public bool LpEstimated => Lp?.Estimated == true;
    public IBrush LpBrush => Palette.Hex(Lp is { Change: > 0 } ? Palette.Good : Lp is { Change: < 0 } ? Palette.Bad : Palette.Muted);
    public string LpTip => Lp?.TierDrop == true
        ? L.T("Estimated from your usual LP: this change includes a drop to a lower tier, after which Riot places you at 25, 50 or 75 LP.")
        : (LpEstimated
        ? L.T("Estimated: the app wasn't checking after each of these games, so the change is spread over them using your typical gains and losses.")
        : L.T("The LP this game was worth: the app checked your rank right after it."))
        + (Lp?.Unusual == true ? " " + L.T("Not your usual amount. Riot doesn't say why: autofill protection (Aegis of Valor), a teammate leaving, demotion protection, a dodge or decay can each change LP.") : "");

    public string DurationText => TimeSpan.FromSeconds(Match.Duration).ToString(Match.Duration >= 3600 ? @"h\:mm\:ss" : @"m\:ss", L.Culture);

    /// <summary>When it was played, local time: "Today 9:14 PM", "Yesterday…", or the date.</summary>
    public string WhenText
    {
        get
        {
            var at = Match.StartedAt.ToLocalTime();
            var days = (DateTimeOffset.Now.Date - at.Date).Days;
            var time = at.ToString("t", L.Culture);
            return days switch
            {
                0 => L.F("Today {0}", time),
                1 => L.F("Yesterday {0}", time),
                // The language's own day-month order ("Dec 6", "6 déc.", "12月6日"); other years as its short date.
                _ => (at.Year == DateTimeOffset.Now.Year ? L.MonthDay(at.DateTime) : at.ToString("d", L.Culture)) + " " + time,
            };
        }
    }

    public string CsPerMinuteText => Match.Duration > 0 ? L.F("{0} CS ({1}/min)", Me.Player.Cs, (Me.Player.Cs / (Match.Duration / 60.0)).ToString("0.0", L.Culture)) : L.F("{0} CS", Me.Player.Cs);

    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>Both teams, yours first; built when the scoreboard is first opened.</summary>
    public IReadOnlyList<GameTeamViewModel> Teams => _teams ??= Match.Players
        .GroupBy(p => p.Team)
        .OrderBy(g => g.Any(p => p.Puuid == _puuid) ? 0 : 1)
        .Select(g => new GameTeamViewModel(_game, Match, g.Key, g.OrderBy(p => RoleOrder(p.Role)).ToList(), _byKey, _puuid, this))
        .ToList();

    /// <summary>The opened game's view model for its details (timeline, scoreboard): null until it is first opened, so a
    /// collapsed row doesn't build them; kept after, like the rest of the opened game.</summary>
    public GameRowViewModel? Details => _opened ? this : null;

    private bool _opened;

    partial void OnIsExpandedChanged(bool value)
    {
        if (!value) return;
        if (!_opened)
        {
            _opened = true;
            OnPropertyChanged(nameof(Details));
        }
        OnPropertyChanged(nameof(Teams));
        OnPropertyChanged(nameof(ScoreBars));
        OnPropertyChanged(nameof(ScoreText));
        OnPropertyChanged(nameof(Breakdowns));
        OnPropertyChanged(nameof(HasBreakdowns));
        // The timeline is a big extra request, so it's only fetched when a game is opened (and then kept).
        _ = LoadTimelineAsync();
        // The players' ranks now, at each opening (reused for a few minutes).
        _ = LoadRanksAsync();
    }

    /// <summary>The queue whose rank the scoreboard shows: Flex for Flex games, otherwise Solo/Duo.</summary>
    public string RankQueue => Match.Queue == 440 ? RiotRank.Flex : RiotRank.Solo;

    /// <summary>Over the scoreboard once ranks are in: they're today's, not the game's.</summary>
    public string RanksNote => L.F("Ranks are each player's current {0} rank, not the rank they had in this game.",
        RankQueue == RiotRank.Flex ? L.T("Flex") : L.T("Solo/Duo"));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRanksLoading))]
    private bool _isRanksLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRanksLoading))]
    private bool _hasRanks;

    /// <summary>"Looking up ranks…" the first time (a later opening keeps the ranks shown while they're checked).</summary>
    public bool ShowRanksLoading => IsRanksLoading && !HasRanks;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRanksError), nameof(RanksErrorText))]
    private string? _ranksError;

    public bool HasRanksError => RanksError is not null;
    public string RanksErrorText => RanksError is { } e ? L.F("Couldn't look up ranks. {0}", e) : "";

    [RelayCommand]
    private Task RetryRanks() => LoadRanksAsync();

    internal async Task LoadRanksAsync()
    {
        if (IsRanksLoading || _owner.Main is not { } main) return;
        IsRanksLoading = true;
        RanksError = null;
        try
        {
            var ranks = await main.LoadRanksAsync(Match);
            foreach (var player in Teams.SelectMany(t => t.Players))
                player.SetRanks(ranks.TryGetValue(player.Player.Puuid, out var found) ? found : null, RankQueue);
            HasRanks = true;
        }
        catch (RiotException ex)
        {
            RanksError = ex.Message;
        }
        finally
        {
            IsRanksLoading = false;
        }
    }

    /// <summary>A player's name clicked: their quick details.</summary>
    internal void ShowPlayer(GamePlayerViewModel player) => _owner.ShowPlayer(this, player);

    /// <summary>The game's timeline (lane, gold lead, skill order, purchases), once loaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTimeline))]
    private GameTimelineViewModel? _timeline;

    [ObservableProperty]
    private bool _isTimelineLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTimelineError))]
    private string? _timelineError;

    public bool HasTimeline => Timeline is not null;
    public bool HasTimelineError => TimelineError is not null;

    /// <summary>Remakes have no timeline worth showing.</summary>
    public bool ShowTimelineArea => !Remake;

    [RelayCommand]
    private Task RetryTimeline() => LoadTimelineAsync();

    internal async Task LoadTimelineAsync()
    {
        if (Timeline is not null || IsTimelineLoading || Remake || _owner.Main is not { } main) return;
        IsTimelineLoading = true;
        TimelineError = null;
        try
        {
            var timeline = await main.LoadTimelineAsync(Match);
            var players = Match.Players.ToList();
            Timeline = new GameTimelineViewModel(_game, Match, timeline, players.IndexOf(Me.Player),
                _opponent is null ? -1 : players.IndexOf(_opponent), Opponent?.Name);
        }
        catch (RiotException ex)
        {
            TimelineError = ex.Message;
        }
        finally
        {
            IsTimelineLoading = false;
        }
    }

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    [RelayCommand]
    private void OpenChampion()
    {
        if (Me.Champion is { } c) _owner.Shell.OpenChampion(c.Id, ChampionTab.Matchups);
    }

    /// <summary>Opens the share-a-game preview for this game.</summary>
    [RelayCommand]
    private void Share() => _owner.Main?.ShareGame(Match.Id);

    public static string ShareText => Services.DeviceInfo.IsTouch ? L.T("Share as image") : L.T("Save as image…");

    private static int RoleOrder(Position? role) => role is { } r ? (int)r : 9;
}

/// <summary>A team in the scoreboard.</summary>
public sealed class GameTeamViewModel
{
    public GameTeamViewModel(GameDataSnapshot game, RiotMatch match, int team, IReadOnlyList<RiotPlayer> players, IReadOnlyDictionary<int, ChampionInfo> byKey, string puuid,
        GameRowViewModel? row = null)
    {
        var info = match.Teams.FirstOrDefault(t => t.Id == team);
        Win = info?.Win ?? players.FirstOrDefault()?.Win ?? false;
        Players = players.Select(p => new GamePlayerViewModel(game, match, p, byKey, p.Puuid == puuid, row)).ToList();
        Bans = (info?.Bans ?? []).Select(b => byKey.GetValueOrDefault(b)).OfType<ChampionInfo>()
            .Select(c => new GameIconViewModel(AssetUrls.ChampionSquare(game.Version, c.ImageFile), c.Name)).ToList();
        IsYours = players.Any(p => p.Puuid == puuid);
        var kills = players.Sum(p => p.Kills);
        Header = (match.Remake ? L.T("Remake") : Win ? L.T("Victory") : L.T("Defeat")) + " · " + (team == 100 ? L.T("Blue side") : L.T("Red side")) +
                 " · " + L.F("{0} kills", kills);
        Brush = Palette.Hex(match.Remake ? Palette.Muted : Win ? Palette.Good : Palette.Bad);
    }

    public bool Win { get; }
    public bool IsYours { get; }
    public string Header { get; }
    public IBrush Brush { get; }
    public IReadOnlyList<GamePlayerViewModel> Players { get; }
    public IReadOnlyList<GameIconViewModel> Bans { get; }
    public bool HasBans => Bans.Count > 0;
}

/// <summary>An icon with its name (items, spells, runes, bans).</summary>
public sealed record GameIconViewModel(string? Url, string Name)
{
    public bool IsEmpty => Url is null;
}

/// <summary>One player's line: champion, Riot ID, KDA, CS, damage, gold, items, spells and runes.</summary>
public sealed partial class GamePlayerViewModel : ObservableObject
{
    private readonly GameRowViewModel? _row;

    public GamePlayerViewModel(GameDataSnapshot game, RiotMatch match, RiotPlayer player, IReadOnlyDictionary<int, ChampionInfo> byKey, bool isYou,
        GameRowViewModel? row = null)
    {
        _row = row;
        Player = player;
        IsYou = isYou;
        Champion = byKey.GetValueOrDefault(player.Champion);
        ChampionIconUrl = Champion is { } c ? AssetUrls.ChampionSquare(game.Version, c.ImageFile) : null;
        RoleIconUrl = player.Role is { } r ? AssetUrls.PositionIcon(r) : null;
        // Six item slots, then the trinket (Riot's item6); empty slots stay as gaps so items line up.
        Items = player.Items.Select(id => id > 0 && game.Item(id.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } item
            ? new GameIconViewModel(AssetUrls.Item(game.Version, item.Id), item.Name)
            : new GameIconViewModel(null, "")).ToList();
        Spells = player.Spells.Select(game.SpellByKey).OfType<SummonerSpellInfo>()
            .Select(s => new GameIconViewModel(AssetUrls.Spell(game.Version, s.ImageFile), s.Name)).ToList();
        var keystone = player.Runes?.Perks.Count > 0 ? game.Rune(player.Runes.Perks[0]) : null;
        Keystone = keystone is not null ? new GameIconViewModel(AssetUrls.Rune(keystone.IconPath), keystone.Name) : null;
        var tree = game.Tree(player.Runes?.Secondary);
        SecondaryTree = tree is not null ? new GameIconViewModel(AssetUrls.Rune(tree.IconPath), tree.Name) : null;
        var minutes = match.Duration / 60.0;
        CsText = player.Cs.ToString(L.Culture);
        CsTip = minutes > 0 ? L.F("{0} CS, {1} a minute", player.Cs, (player.Cs / minutes).ToString("0.0", L.Culture)) : "";
    }

    public RiotPlayer Player { get; }
    public bool IsYou { get; }
    public ChampionInfo? Champion { get; }
    public string? ChampionIconUrl { get; }
    public string ChampionName => Champion?.Name ?? "?";
    public string? RoleIconUrl { get; }
    public bool HasRole => RoleIconUrl is not null;
    public int Level => Player.Level;
    public string RiotId => Player.Removed && !IsYou ? L.T("Removed by user")
        : Player.Name.Length == 0 ? L.T("Unknown player") : Player.Tag.Length == 0 ? Player.Name : $"{Player.Name}#{Player.Tag}";
    public string KdaText => $"{Player.Kills} / {Player.Deaths} / {Player.Assists}";
    public string KdaRatioText => L.F("{0} KDA", ((double)(Player.Kills + Player.Assists) / Math.Max(1, Player.Deaths)).ToString("0.0", L.Culture));
    public string CsText { get; }
    public string CsTip { get; }
    public string DamageText => Player.Damage.ToString("N0", L.Culture);
    public string GoldText => Player.Gold.ToString("N0", L.Culture);
    public IReadOnlyList<GameIconViewModel> Items { get; }
    public IReadOnlyList<GameIconViewModel> Spells { get; }
    public GameIconViewModel? Keystone { get; }
    public GameIconViewModel? SecondaryTree { get; }
    public bool HasRunes => Keystone is not null;
    public FontWeight NameWeight => IsYou ? FontWeight.Bold : FontWeight.Normal;

    /// <summary>The name opens the player's quick details (not for players taken out at their request).</summary>
    public bool CanShowDetails => _row is not null && !(Player.Removed && !IsYou);

    [RelayCommand]
    private void ShowDetails()
    {
        if (CanShowDetails) _row!.ShowPlayer(this);
    }

    /// <summary>Their ranked entries now (null until looked up, or when Riot didn't answer for them; empty: unranked).</summary>
    public IReadOnlyList<RiotRank>? Ranks { get; private set; }

    /// <summary>"Gold II, 64 LP" or "Unranked" in the game's queue, under the name; null until looked up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRank))]
    private string? _rankText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RankOpacity))]
    private bool _isUnranked;

    public bool HasRank => RankText is not null;
    public double RankOpacity => IsUnranked ? 0.6 : 1;

    /// <summary>Solo/Duo, then Flex: the quick details' rank lines.</summary>
    [ObservableProperty]
    private IReadOnlyList<PlayerRankLineViewModel> _rankLines = [];

    internal void SetRanks(IReadOnlyList<RiotRank>? ranks, string queue)
    {
        Ranks = ranks;
        if (ranks is null)
        {
            RankText = null;
            RankLines = [];
            return;
        }
        var rank = ranks.FirstOrDefault(r => r.Queue == queue);
        IsUnranked = rank is null;
        RankText = rank is null ? L.T("Unranked") : MainWindowViewModel.RankText(rank.Tier, rank.Division, rank.Lp);
        RankLines = [PlayerRankLineViewModel.For(RiotRank.Solo, ranks), PlayerRankLineViewModel.For(RiotRank.Flex, ranks)];
    }
}

/// <summary>One queue's rank in a player's quick details: tier and LP, this season's record and Riot's flags.</summary>
public sealed record PlayerRankLineViewModel(string Queue, string RankText, bool IsUnranked, string RecordText, IReadOnlyList<PlayerRankTag> Tags)
{
    public double Opacity => IsUnranked ? 0.6 : 1;
    public bool HasRecord => RecordText.Length > 0;
    public bool HasTags => Tags.Count > 0;

    internal static PlayerRankLineViewModel For(string queue, IReadOnlyList<RiotRank> ranks)
    {
        var name = MainWindowViewModel.QueueName(queue);
        if (ranks.FirstOrDefault(r => r.Queue == queue) is not { } r) return new(name, L.T("Unranked"), true, "", []);
        var games = r.Wins + r.Losses;
        var record = games == 0 ? "" : L.F("{0} · {1} this season", PlayerStatsFormat.Record(r.Wins, r.Losses), PlayerStatsFormat.Percent((double)r.Wins / games));
        var tags = new List<PlayerRankTag>();
        if (r.HotStreak) tags.Add(new(L.T("Win streak"), L.T("Won 3 or more games in a row")));
        if (r.FreshBlood) tags.Add(new(L.T("New to this league"), L.T("Moved into this league recently")));
        if (r.Veteran) tags.Add(new(L.T("Veteran"), L.T("100 or more games in this league")));
        if (r.Inactive) tags.Add(new(L.T("Inactive"), L.T("Hasn't played ranked in a while, so their rank can drop")));
        return new(name, MainWindowViewModel.RankText(r.Tier, r.Division, r.Lp), false, record, tags);
    }
}

/// <summary>A flag Riot gives with a rank ("Win streak"), with what it means.</summary>
public sealed record PlayerRankTag(string Text, string Tip);

/// <summary>A player's quick details (their name clicked in an opened game): ranks now, your games with them, Copy Riot ID.</summary>
public sealed partial class PlayerDetailsViewModel(GameRowViewModel row, GamePlayerViewModel player, PlayerTogether? together, IShell shell) : ObservableObject
{
    public GameRowViewModel Row { get; } = row;
    public GamePlayerViewModel Player { get; } = player;
    public string Title => Player.RiotId;
    public string PlayedText => L.F("Played {0} in this game", Player.ChampionName);
    public bool HasTogether => together is not null;
    public string WithText => together is { WithGames: > 0 } t
        ? L.F("{0} · {1}", L.P("{0} game on your team", "{0} games on your team", t.WithGames), PlayerStatsFormat.Record(t.WithWins, t.WithGames - t.WithWins))
        : L.T("No games on your team");
    public string AgainstText => together is { AgainstGames: > 0 } t
        ? L.F("{0} · {1}", L.P("{0} game against you", "{0} games against you", t.AgainstGames), PlayerStatsFormat.Record(t.AgainstWins, t.AgainstGames - t.AgainstWins))
        : L.T("No games against you");
    public bool CanCopy => Player.Player.Name.Length > 0;

    [RelayCommand]
    private async Task CopyRiotIdAsync()
    {
        if (await shell.CopyTextAsync(Player.RiotId)) shell.ShowToast(L.F("Copied {0}", Player.RiotId), ToastKind.Success);
        else shell.ShowToast(L.T("Couldn't access the clipboard."), ToastKind.Error);
    }
}
