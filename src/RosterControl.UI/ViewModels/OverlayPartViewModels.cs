using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Model;
using RosterControl.Core.GameData;
using RosterControl.Core.Localization;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// What an overlay (or a carousel's slide) shows, with its look: the type's settings, its preview on the overlays page
/// (the same figures its page gets), and why it's hidden right now when it is (no streak, no game yet, no roll).
/// </summary>
public abstract partial class OverlayPartViewModel : ObservableObject
{
    protected readonly OverlaysViewModel Owner;
    protected bool Loading;

    protected OverlayPartViewModel(OverlaysViewModel owner, OverlayContent content)
    {
        Owner = owner;
        Content = content;
        Style = new OverlayStyleViewModel(content.Style, () => OverlayStyle.ForType(content.Type), Changed, OverlayTypes.ShowsInGameChampion(content.Type), ArtMode);
    }

    public static OverlayPartViewModel Create(OverlaysViewModel owner, OverlayContent content) => content.Type switch
    {
        OverlayTypes.Badge => new BadgePartViewModel(owner, content),
        OverlayTypes.LastGame => new LastGamePartViewModel(owner, content),
        OverlayTypes.Goal => new GoalPartViewModel(owner, content),
        OverlayTypes.Streak => new StreakPartViewModel(owner, content),
        OverlayTypes.Randomizer => new RandomizerPartViewModel(owner, content),
        OverlayTypes.Dashboard => new DashboardPartViewModel(owner, content),
        _ => new RecordPartViewModel(owner, content),
    };

    public OverlayContent Content { get; }
    public string Type => Content.Type;

    /// <summary>The live dashboard: a page of its own, so no preview and no look.</summary>
    public bool IsDashboard => Content.Type == OverlayTypes.Dashboard;
    public string TypeName => MainWindowViewModel.OverlayTypeName(Content.Type);
    public string Icon => OverlaysViewModel.TypeIcon(Content.Type);
    public OverlayStyleViewModel Style { get; }
    protected MainWindowViewModel Main => Owner.Main;

    /// <summary>The slide that's open in its carousel.</summary>
    [ObservableProperty]
    private bool _isSelected;

    // ── As a carousel's slide: its place in the turn ─────────────────────────────────────────────────

    public int Index { get; private set; }
    private int _count;
    public string Number => (Index + 1).ToString(L.Culture);
    public bool CanMoveUp => Index > 0;
    public bool CanMoveDown => Index < _count - 1;

    internal void SetPosition(int index, int count)
    {
        Index = index;
        _count = count;
        OnPropertyChanged(nameof(Number));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
    }

    // ── The preview ────────────────────────────────────────────────────────────────────────────────

    /// <summary>The art the type shows instead of your in-game champion (the last game's, the pick's); null for the look's own setting.</summary>
    protected virtual string? ArtMode() => null;

    /// <summary>The champion the preview's icon or splash art is of.</summary>
    public virtual OverlayChampionArt? Art => Style.ShowsChampion ? Owner.PreviewChampion : null;

    /// <summary>The preview's figures (a type's own preview record, drawn by its template).</summary>
    public abstract object? Preview { get; }

    /// <summary>Why the overlay is hidden right now (the preview then shows an example); null when it's showing.</summary>
    public virtual string? HiddenNote => null;
    public bool IsHidden => HiddenNote is not null;

    /// <summary>Hidden now: the example in the preview is dimmed.</summary>
    public double PreviewOpacity => IsHidden ? 0.6 : 1;

    /// <summary>The list's short "what it shows now".</summary>
    public virtual string? Summary => null;

    /// <summary>A slide's line in its carousel: "Streak · 4 win streak".</summary>
    public string SlideSummary => Summary is { Length: > 0 } s ? L.F("{0} · {1}", TypeName, s) : TypeName;

    protected void Changed()
    {
        if (Loading) return;
        Owner.Save();
    }

    /// <summary>New figures or settings: the preview, the art, and the notes.</summary>
    public void Refresh()
    {
        foreach (var name in new[] { nameof(Preview), nameof(Art), nameof(HiddenNote), nameof(IsHidden), nameof(PreviewOpacity), nameof(Summary), nameof(SlideSummary) }) OnPropertyChanged(name);
        OnRefresh();
    }

    public void RefreshSummary()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(SlideSummary));
    }

    protected virtual void OnRefresh() { }

    protected static string Clip(string value) => value.Length > 40 ? value[..40] : value;

    protected static List<Choice<string>> ArtChoices(bool withNone) => withNone
        ? [new(OverlayChampionModes.Splash, L.T("Splash art")), new(OverlayChampionModes.Icon, L.T("Icon")), new(OverlayChampionModes.Off, L.T("Don't show"))]
        : [new(OverlayChampionModes.Splash, L.T("Splash art")), new(OverlayChampionModes.Icon, L.T("Icon"))];
}

/// <summary>A W/L counter: label, reset, the queues that count, win rate, LP change and streak.</summary>
public sealed partial class RecordPartViewModel : OverlayPartViewModel
{
    public RecordPartViewModel(OverlaysViewModel owner, OverlayContent content) : base(owner, content)
    {
        Loading = true;
        _label = S.Label;
        _showWinRate = S.ShowWinRate;
        _showLpChange = S.ShowLpChange;
        _showStreak = S.ShowStreak;
        _streakLosses = S.StreakLosses;
        Queues = OverlayQueueChoice.For(S.Queues, picked => { S.Queues = picked; OnPropertyChanged(nameof(NoQueuePicked)); Changed(); });
        Loading = false;
    }

    private RecordOverlay S => Content.Record!;

    public IReadOnlyList<OverlayQueueChoice> Queues { get; }

    [ObservableProperty] private string _label;
    [ObservableProperty] private bool _showWinRate;
    [ObservableProperty] private bool _showLpChange;
    [ObservableProperty] private bool _showStreak;
    [ObservableProperty] private bool _streakLosses;

    partial void OnLabelChanged(string value) { S.Label = Clip(value); Changed(); }
    partial void OnShowWinRateChanged(bool value) { S.ShowWinRate = value; Changed(); }
    partial void OnShowLpChangeChanged(bool value) { S.ShowLpChange = value; Changed(); }
    partial void OnShowStreakChanged(bool value) { S.ShowStreak = value; Changed(); }
    partial void OnStreakLossesChanged(bool value) { S.StreakLosses = value; Changed(); }

    /// <summary>Starts counting again from now.</summary>
    [RelayCommand]
    private void Reset()
    {
        S.ResetAt = DateTimeOffset.UtcNow;
        Changed();
    }

    /// <summary>"3W 1L since Dec 9, 3:42 PM"</summary>
    public string RecordText
    {
        get
        {
            var (wins, losses, _) = Main.OverlayRecordCount(S);
            var since = S.ResetAt.ToLocalTime();
            return L.F("{0} since {1}", PlayerStatsFormat.Record(wins, losses), L.MonthDay(since.DateTime) + " " + since.ToString("t", L.Culture));
        }
    }

    /// <summary>Said when the count has a game only the League client has reported so far.</summary>
    public string? RecordNote => Main.OverlayRecordCount(S).Waiting > 0 ? L.T("The newest game is from the League client until Riot publishes it, a minute or two after it ends.") : null;

    public bool NoQueuePicked => Queues.All(q => !q.IsSelected);

    public override object? Preview => Main.RecordOverlayData(S) is { } data ? new RecordPreview(data, Style) : null;

    public override string? Summary => Main.RecordOverlayData(S) is { } d ? PlayerStatsFormat.Record(d.Wins, d.Losses) : null;

    protected override void OnRefresh()
    {
        OnPropertyChanged(nameof(RecordText));
        OnPropertyChanged(nameof(RecordNote));
    }
}

/// <summary>A rank badge: queue, name, which stats, top champions.</summary>
public sealed partial class BadgePartViewModel : OverlayPartViewModel
{
    public BadgePartViewModel(OverlaysViewModel owner, OverlayContent content) : base(owner, content)
    {
        Loading = true;
        BadgeQueues = [new("RANKED_SOLO_5x5", L.T("Ranked Solo/Duo")), new("RANKED_FLEX_SR", L.T("Ranked Flex"))];
        _badgeQueue = BadgeQueues.FirstOrDefault(c => c.Value == S.Queue) ?? BadgeQueues[0];
        TopChampionChoices = [new(0, L.T("None")), new(1, "1"), new(2, "2"), new(3, "3")];
        _topChampions = TopChampionChoices.FirstOrDefault(c => c.Value == S.TopChampions) ?? TopChampionChoices[0];
        _nameOverride = S.NameOverride;
        _showEmblem = S.ShowEmblem;
        _showName = S.ShowName;
        _showRank = S.ShowRank;
        _showSeasonRecord = S.ShowSeasonRecord;
        _showLpToday = S.ShowLpChange;
        _showKda = S.ShowKda;
        _showCsPerMinute = S.ShowCsPerMinute;
        Loading = false;
    }

    private BadgeOverlay S => Content.Badge!;

    public IReadOnlyList<Choice<string>> BadgeQueues { get; }
    public IReadOnlyList<Choice<int>> TopChampionChoices { get; }

    [ObservableProperty] private Choice<string> _badgeQueue;
    [ObservableProperty] private Choice<int> _topChampions;
    [ObservableProperty] private string _nameOverride;
    [ObservableProperty] private bool _showEmblem;
    [ObservableProperty] private bool _showName;
    [ObservableProperty] private bool _showRank;
    [ObservableProperty] private bool _showSeasonRecord;
    [ObservableProperty] private bool _showLpToday;
    [ObservableProperty] private bool _showKda;
    [ObservableProperty] private bool _showCsPerMinute;

    partial void OnBadgeQueueChanged(Choice<string> value) { if (value is not null) { S.Queue = value.Value; Changed(); } }
    partial void OnTopChampionsChanged(Choice<int> value) { if (value is not null) { S.TopChampions = value.Value; Changed(); } }
    partial void OnNameOverrideChanged(string value) { S.NameOverride = Clip(value); Changed(); }
    partial void OnShowEmblemChanged(bool value) { S.ShowEmblem = value; Changed(); }
    partial void OnShowNameChanged(bool value) { S.ShowName = value; Changed(); }
    partial void OnShowRankChanged(bool value) { S.ShowRank = value; Changed(); }
    partial void OnShowSeasonRecordChanged(bool value) { S.ShowSeasonRecord = value; Changed(); }
    partial void OnShowLpTodayChanged(bool value) { S.ShowLpChange = value; Changed(); }
    partial void OnShowKdaChanged(bool value) { S.ShowKda = value; Changed(); }
    partial void OnShowCsPerMinuteChanged(bool value) { S.ShowCsPerMinute = value; Changed(); }

    /// <summary>The Riot ID's name, shown when no other name is set.</summary>
    public string NamePlaceholder => Main.RiotAccount?.GameName ?? "";

    /// <summary>The badge's rank now ("Gold II · 64 LP"), or Unranked.</summary>
    public string RankText => Main.RiotHistory.Ranks.FirstOrDefault(r => r.Queue == S.Queue && r.Tier.Length > 0) is { } rank
        ? MainWindowViewModel.RankText(rank.Tier, rank.Division, rank.Lp)
        : L.T("Unranked");

    public override object? Preview
    {
        get
        {
            if (Main.BadgeOverlayData(S) is not { } data) return null;
            var stats = data.Stats.Select(x => new OverlayPreviewStat(x.Label, x.Value,
                x.Tone == "win" ? Style.WinBrush : x.Tone == "loss" ? Style.LossBrush : Style.TextBrush)).ToList();
            return new BadgePreview(data, Owner.Emblem(data.Emblem), stats, Style);
        }
    }

    public override string? Summary => RankText;

    protected override void OnRefresh()
    {
        OnPropertyChanged(nameof(RankText));
        OnPropertyChanged(nameof(NamePlaceholder));
    }
}

/// <summary>The last game: which games, the champion's art, and which figures.</summary>
public sealed partial class LastGamePartViewModel : OverlayPartViewModel
{
    public LastGamePartViewModel(OverlaysViewModel owner, OverlayContent content) : base(owner, content)
    {
        Loading = true;
        Arts = ArtChoices(withNone: true);
        _artChoice = Arts.FirstOrDefault(a => a.Value == S.Art) ?? Arts[0];
        _label = S.Label;
        _showKda = S.ShowKda;
        _showCs = S.ShowCs;
        _showLp = S.ShowLp;
        _showDuration = S.ShowDuration;
        _showQueue = S.ShowQueue;
        Queues = OverlayQueueChoice.For(S.Queues, picked => { S.Queues = picked; OnPropertyChanged(nameof(NoQueuePicked)); Changed(); });
        Loading = false;
    }

    private LastGameOverlay S => Content.LastGame!;

    public IReadOnlyList<OverlayQueueChoice> Queues { get; }
    public IReadOnlyList<Choice<string>> Arts { get; }
    public bool NoQueuePicked => Queues.All(q => !q.IsSelected);

    [ObservableProperty] private Choice<string> _artChoice;
    [ObservableProperty] private string _label;
    [ObservableProperty] private bool _showKda;
    [ObservableProperty] private bool _showCs;
    [ObservableProperty] private bool _showLp;
    [ObservableProperty] private bool _showDuration;
    [ObservableProperty] private bool _showQueue;

    partial void OnArtChoiceChanged(Choice<string> value)
    {
        if (value is null) return;
        S.Art = value.Value;
        Style.NotifyPreview();
        Changed();
    }

    partial void OnLabelChanged(string value) { S.Label = Clip(value); Changed(); }
    partial void OnShowKdaChanged(bool value) { S.ShowKda = value; Changed(); }
    partial void OnShowCsChanged(bool value) { S.ShowCs = value; Changed(); }
    partial void OnShowLpChanged(bool value) { S.ShowLp = value; Changed(); }
    partial void OnShowDurationChanged(bool value) { S.ShowDuration = value; Changed(); }
    partial void OnShowQueueChanged(bool value) { S.ShowQueue = value; Changed(); }

    protected override string? ArtMode() => S.Art;

    /// <summary>The game's figures, or an example before there's a game in these queues.</summary>
    private LastGameOverlayData Data => Main.LastGameOverlayData(S) ?? Example();

    private LastGameOverlayData Example()
    {
        var art = Owner.PreviewChampion;
        return new LastGameOverlayData(0, S.Label.Trim(), L.T("Victory"), true, art?.Name,
            S.Art == OverlayChampionModes.Icon ? art?.Icon : null, S.Art == OverlayChampionModes.Splash ? art?.Splash : null,
            S.Art == OverlayChampionModes.Splash ? art?.SplashBase : null,
            S.ShowKda ? "7 / 2 / 9" : null, S.ShowKda ? L.F("{0} KDA", 8.0.ToString("0.0", L.Culture)) : null,
            S.ShowCs ? L.F("{0} CS · {1}/min", 187, 6.8.ToString("0.0", L.Culture)) : null, S.ShowLp ? PlayerStatsFormat.LpChange(21, false) : null, true,
            S.ShowDuration ? "27:31" : null, S.ShowQueue ? L.T("Ranked Solo/Duo") : null, null);
    }

    public override OverlayChampionArt? Art => Data is { Champion: { } name } d ? new OverlayChampionArt(name, d.Icon ?? "", d.Splash ?? "", d.SplashBase ?? "") : null;

    public override object? Preview => new LastGamePreview(Data, Style);

    public override string? HiddenNote => Main.LastGameOverlayData(S) is null ? L.T("Hidden until you play a game in these queues. The preview is an example.") : null;

    public override string? Summary => Main.LastGameOverlayData(S) is { } d ? (d.Champion is { } c ? L.F("{0} · {1}", d.Result, c) : d.Result) : null;
}

/// <summary>A goal: which one, and whether the bar shows.</summary>
public sealed partial class GoalPartViewModel : OverlayPartViewModel
{
    public GoalPartViewModel(OverlaysViewModel owner, OverlayContent content) : base(owner, content)
    {
        Loading = true;
        _label = S.Label;
        _showBar = S.ShowBar;
        LoadGoals();
        Loading = false;
    }

    private GoalOverlay S => Content.Goal!;

    /// <summary>"The first goal not reached yet", then each of the account's goals.</summary>
    public ObservableCollection<Choice<string>> Goals { get; } = [];

    [ObservableProperty] private Choice<string>? _goal;
    [ObservableProperty] private string _label;
    [ObservableProperty] private bool _showBar;

    partial void OnGoalChanged(Choice<string>? value)
    {
        if (value is null || Loading) return;
        S.GoalId = value.Value;
        Changed();
    }

    partial void OnLabelChanged(string value) { S.Label = Clip(value); Changed(); }
    partial void OnShowBarChanged(bool value) { S.ShowBar = value; Changed(); }

    public bool NoGoals => Goals.Count <= 1;

    private void LoadGoals()
    {
        var wasLoading = Loading;
        Loading = true;
        var goals = Main.GoalViewModels();
        var choices = new List<Choice<string>> { new("", L.T("The first goal not reached yet")) };
        choices.AddRange(goals.Select(g => new Choice<string>(g.Goal.Id, g.Title)));
        if (!Goals.Select(g => (g.Value, g.Label)).SequenceEqual(choices.Select(c => (c.Value, c.Label))))
        {
            Goals.Clear();
            foreach (var c in choices) Goals.Add(c);
        }
        Goal = Goals.FirstOrDefault(g => g.Value == S.GoalId) ?? Goals[0];
        Loading = wasLoading;
        OnPropertyChanged(nameof(NoGoals));
    }

    private GoalOverlayData Data => Main.GoalOverlayData(S)
        ?? new GoalOverlayData(S.Label.Trim(), L.F("Reach {0} in {1}", MainWindowViewModel.RankName("GOLD", "II"), L.T("Ranked Solo/Duo")),
            L.F("{0} LP to go · about {1} games at your recent win rate", 64, 4), S.ShowBar ? 0.62 : null, false, PlayerStatsFormat.Percent(0.62));

    public override object? Preview => new GoalPreview(Data, Style);

    public override string? HiddenNote => Main.GoalOverlayData(S) is not null ? null
        : NoGoals ? L.T("Hidden until you set a goal on the Rank page. The preview is an example.")
        : L.T("The goal it showed was removed: pick another. The preview is an example.");

    public override string? Summary => Main.GoalOverlayData(S) is { } d ? d.Percent : null;

    protected override void OnRefresh() => LoadGoals();
}

/// <summary>A streak: which games, from how many in a row, and whether losing streaks show.</summary>
public sealed partial class StreakPartViewModel : OverlayPartViewModel
{
    public StreakPartViewModel(OverlaysViewModel owner, OverlayContent content) : base(owner, content)
    {
        Loading = true;
        _label = S.Label;
        _minGames = S.MinGames;
        _showLosses = S.ShowLosses;
        Queues = OverlayQueueChoice.For(S.Queues, picked => { S.Queues = picked; OnPropertyChanged(nameof(NoQueuePicked)); Changed(); });
        Loading = false;
    }

    private StreakOverlay S => Content.Streak!;

    public IReadOnlyList<OverlayQueueChoice> Queues { get; }
    public bool NoQueuePicked => Queues.All(q => !q.IsSelected);

    [ObservableProperty] private string _label;
    [ObservableProperty] private double _minGames;
    [ObservableProperty] private bool _showLosses;

    public string MinGamesText => L.P("From {0} game in a row", "From {0} games in a row", (int)MinGames);

    partial void OnLabelChanged(string value) { S.Label = Clip(value); Changed(); }
    partial void OnShowLossesChanged(bool value) { S.ShowLosses = value; Changed(); }

    partial void OnMinGamesChanged(double value)
    {
        OnPropertyChanged(nameof(MinGamesText));
        S.MinGames = Math.Clamp((int)Math.Round(value), StreakOverlay.MinMinGames, StreakOverlay.MaxMinGames);
        Changed();
    }

    private StreakOverlayData? Live => Main.StreakOverlayData(S);

    public override object? Preview
    {
        get
        {
            // Hidden now: an example at the size it would be.
            var data = Live is { Shown: true } live ? live
                : new StreakOverlayData(S.Label.Trim(), S.MinGames, true, true, S.MinGames.ToString(L.Culture), L.T("Win streak"), L.P("{0} win streak", "{0} win streak", S.MinGames));
            return new StreakPreview(data, Style);
        }
    }

    public override string? HiddenNote => Live is { Shown: true } ? null
        : Live is { Count: > 0 } now
            ? L.F("Hidden now ({0}). It shows from {1} in a row. The preview is an example.",
                now.Win ? L.P("{0} win in a row", "{0} wins in a row", now.Count) : L.P("{0} loss in a row", "{0} losses in a row", now.Count), S.MinGames)
            : L.F("Hidden now. It shows from {0} in a row. The preview is an example.", S.MinGames);

    public override string? Summary => Live is { Shown: true } d ? d.Text : L.T("hidden now");
}

/// <summary>The randomizer: the pick's art, the spin, team rolls, and a test roll.</summary>
public sealed partial class RandomizerPartViewModel : OverlayPartViewModel
{
    public RandomizerPartViewModel(OverlaysViewModel owner, OverlayContent content) : base(owner, content)
    {
        Loading = true;
        Arts = ArtChoices(withNone: false);
        _artChoice = Arts.FirstOrDefault(a => a.Value == S.Art) ?? Arts[0];
        _label = S.Label;
        _spin = S.Spin;
        _showTeams = S.ShowTeams;
        Loading = false;
    }

    private RandomizerOverlay S => Content.Randomizer!;

    public IReadOnlyList<Choice<string>> Arts { get; }

    [ObservableProperty] private Choice<string> _artChoice;
    [ObservableProperty] private string _label;
    [ObservableProperty] private bool _spin;
    [ObservableProperty] private bool _showTeams;

    partial void OnArtChoiceChanged(Choice<string> value)
    {
        if (value is null) return;
        S.Art = value.Value;
        Style.NotifyPreview();
        Changed();
    }

    partial void OnLabelChanged(string value) { S.Label = Clip(value); Changed(); }
    partial void OnSpinChanged(bool value) { S.Spin = value; Changed(); }
    partial void OnShowTeamsChanged(bool value) { S.ShowTeams = value; Changed(); }

    /// <summary>A random champion on the overlay now, to see it spin and land while setting it up.</summary>
    [RelayCommand]
    private void TestRoll() => Main.TestRoll();

    private OverlayRollData Data
    {
        get
        {
            if (Main.RollOverlayData(S) is { } roll) return roll;
            var art = Owner.PreviewChampion;
            OverlayRollPick[] picks = art is null ? [] : [new OverlayRollPick(art.Name, art.Icon, art.SplashBase, art.SplashBase, null)];
            return new OverlayRollData(0, false, S.Label.Trim(), [], picks, null, S.Spin, S.Art);
        }
    }

    /// <summary>A team shows five portraits; a single pick its splash art or icon.</summary>
    protected override string? ArtMode() => Data.Team ? OverlayChampionModes.Off : S.Art;

    public override OverlayChampionArt? Art => !Data.Team && Data.Picks.FirstOrDefault() is { } p ? new OverlayChampionArt(p.Name, p.Icon, p.Splash, p.SplashBase) : null;

    public override object? Preview => new RollPreview(Data, Style);

    public override string? HiddenNote => Main.RollOverlayData(S) is null
        ? L.T("Shows when you roll on the Random pick page. Press Test roll to try it; the preview is an example.")
        : null;

    public override string? Summary => Main.RollOverlayData(S) is { } r ? (r.Team ? L.T("Team") : r.Picks.FirstOrDefault()?.Name) : null;

    protected override void OnRefresh() => Style.NotifyPreview();
}

/// <summary>
/// The live dashboard: its pages (added, ordered and set up one by one, as a carousel's slides), how long each stays,
/// and whether the screen may change a page's queue and period.
/// </summary>
public sealed partial class DashboardPartViewModel : OverlayPartViewModel
{
    public DashboardPartViewModel(OverlaysViewModel owner, OverlayContent content) : base(owner, content)
    {
        Loading = true;
        PageChoices = DashboardPages.All.Select(k => new DashboardPageKindChoice(k)).ToList();
        _pageSeconds = S.PageSeconds;
        _allowChanges = S.AllowChanges;
        foreach (var page in S.Items ?? []) Pages.Add(new DashboardPageViewModel(this, page));
        Positions();
        _selectedPage = Pages.FirstOrDefault();
        if (_selectedPage is not null) _selectedPage.IsSelected = true;
        Loading = false;
    }

    private DashboardOverlay S => Content.Dashboard!;
    internal MainWindowViewModel App => Main;
    internal int DefaultSeconds => S.PageSeconds;

    public ObservableCollection<DashboardPageViewModel> Pages { get; } = [];
    public IReadOnlyList<DashboardPageKindChoice> PageChoices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPageSelected))]
    private DashboardPageViewModel? _selectedPage;

    [ObservableProperty] private double _pageSeconds;
    [ObservableProperty] private bool _allowChanges;

    public bool HasPageSelected => SelectedPage is not null;
    public bool NoPages => Pages.Count == 0;
    public bool CanAddPage => Pages.Count < DashboardOverlay.MaxPages;
    public string PageSecondsText => L.F("{0} s", (int)PageSeconds);

    partial void OnSelectedPageChanged(DashboardPageViewModel? oldValue, DashboardPageViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
    }

    partial void OnPageSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(PageSecondsText));
        S.PageSeconds = Math.Clamp((int)Math.Round(value), DashboardOverlay.MinPageSeconds, DashboardOverlay.MaxPageSeconds);
        foreach (var page in Pages) page.DefaultSecondsChanged();
        Changed();
    }

    partial void OnAllowChangesChanged(bool value)
    {
        S.AllowChanges = value;
        Changed();
    }

    [RelayCommand]
    private void AddPage(string kind)
    {
        if (!CanAddPage || !DashboardPages.All.Contains(kind)) return;
        var page = DashboardPage.Create(kind);
        S.Items!.Add(page);
        var vm = new DashboardPageViewModel(this, page);
        Pages.Add(vm);
        SelectedPage = vm;
        PagesChanged();
    }

    [RelayCommand]
    private void SelectPage(DashboardPageViewModel page) => SelectedPage = page;

    [RelayCommand]
    private void RemovePage(DashboardPageViewModel page)
    {
        var index = Pages.IndexOf(page);
        if (index < 0) return;
        S.Items!.Remove(page.Page);
        Pages.Remove(page);
        if (SelectedPage == page) SelectedPage = Pages.Count == 0 ? null : Pages[Math.Clamp(index, 0, Pages.Count - 1)];
        PagesChanged();
    }

    [RelayCommand]
    private void DuplicatePage(DashboardPageViewModel page)
    {
        if (!CanAddPage) return;
        var copy = page.Page.Copy();
        var index = Pages.IndexOf(page) + 1;
        S.Items!.Insert(index, copy);
        var vm = new DashboardPageViewModel(this, copy);
        Pages.Insert(index, vm);
        SelectedPage = vm;
        PagesChanged();
    }

    [RelayCommand]
    private void MovePageUp(DashboardPageViewModel page) => MovePage(page, -1);

    [RelayCommand]
    private void MovePageDown(DashboardPageViewModel page) => MovePage(page, 1);

    private void MovePage(DashboardPageViewModel page, int by)
    {
        var from = Pages.IndexOf(page);
        var to = from + by;
        if (from < 0 || to < 0 || to >= Pages.Count) return;
        Pages.Move(from, to);
        var model = S.Items![from];
        S.Items.RemoveAt(from);
        S.Items.Insert(to, model);
        PagesChanged();
    }

    /// <summary>A link that opens the dashboard on this page and holds it there (a TV that shows one page).</summary>
    [RelayCommand]
    private async Task CopyPageLinkAsync(DashboardPageViewModel page)
    {
        if (Content is not OverlayItem item) return;
        var url = Owner.Url(item.Id) + "#page=" + page.Page.Id + "&pause";
        if (await Main.CopyTextAsync(url)) Main.ShowToast(L.T("Link copied: it opens on this page and stays on it."), ToastKind.Success);
    }

    private void PagesChanged()
    {
        Positions();
        OnPropertyChanged(nameof(NoPages));
        OnPropertyChanged(nameof(CanAddPage));
        RefreshSummary();
        Changed();
    }

    private void Positions()
    {
        for (var i = 0; i < Pages.Count; i++) Pages[i].SetPosition(i, Pages.Count);
    }

    /// <summary>A page's settings changed: saved (and sent to the screen).</summary>
    internal void PageChanged()
    {
        if (Loading) return;
        Changed();
    }

    public override object? Preview => null;

    public override string? Summary => L.P("{0} page", "{0} pages", Pages.Count);

    /// <summary>The goals may have changed (the Goals pages list them).</summary>
    protected override void OnRefresh()
    {
        foreach (var page in Pages) page.LoadGoals();
    }

    internal static string PageName(string page) => page switch
    {
        DashboardPages.Session => L.T("Today"),
        DashboardPages.Form => L.T("Form"),
        DashboardPages.Champions => L.T("Champions"),
        DashboardPages.Lane => L.T("Lane"),
        DashboardPages.Rank => L.T("Rank"),
        _ => L.T("Goals"),
    };

    internal static string PageIcon(string page) => page switch
    {
        DashboardPages.Session => "clock",
        DashboardPages.Form => "chart-line",
        DashboardPages.Champions => "users",
        DashboardPages.Lane => "swords",
        DashboardPages.Rank => "trending-up",
        _ => "target",
    };

    internal static string PageDescription(string page) => page switch
    {
        DashboardPages.Session => L.T("Today's record, LP and each game (or the last day you played)."),
        DashboardPages.Form => L.T("The record, the last games, the win rate as it went and games each day."),
        DashboardPages.Champions => L.T("Each champion's games, win rate, KDA, CS and LP, with your roles and share of games."),
        DashboardPages.Lane => L.T("Gold and CS leads over your lane opponent, and the opponents you met most."),
        DashboardPages.Rank => L.T("Your rank, LP over time and LP each day, for Solo/Duo or Flex."),
        _ => L.T("Your goals as rings."),
    };

    internal static string QueueName(string queue) => queue switch
    {
        DashboardQueues.Solo => L.T("Ranked Solo/Duo"),
        DashboardQueues.Flex => L.T("Ranked Flex"),
        DashboardQueues.Normal => L.T("Normal draft"),
        DashboardQueues.Aram => L.T("ARAM"),
        DashboardQueues.Other => L.T("Other"),
        _ => L.T("All queues"),
    };

    internal static string PeriodName(string period) => period switch
    {
        DashboardPeriods.Today => L.T("Today"),
        DashboardPeriods.Month => L.T("30 days"),
        DashboardPeriods.All => L.T("All games"),
        _ => L.T("7 days"),
    };

    internal static string RoleName(string role) => DashboardRoles.Ids.ToList().IndexOf(role) is var i and > 0
        ? PositionInfo.All[i - 1].DisplayName() : L.T("Every role");
}

/// <summary>A kind of page to add to a dashboard.</summary>
public sealed class DashboardPageKindChoice(string kind)
{
    public string Kind { get; } = kind;
    public string Name { get; } = DashboardPartViewModel.PageName(kind);
    public string Description { get; } = DashboardPartViewModel.PageDescription(kind);
    public string Icon { get; } = DashboardPartViewModel.PageIcon(kind);
}

/// <summary>One of a dashboard's pages: its title, the games it counts, its time on screen and its kind's own options.</summary>
public sealed partial class DashboardPageViewModel : ObservableObject
{
    private readonly DashboardPartViewModel _owner;
    private readonly bool _loading;

    public DashboardPageViewModel(DashboardPartViewModel owner, DashboardPage page)
    {
        _owner = owner;
        Page = page;
        _loading = true;
        _title = page.Title;
        Queues = (page.Kind == DashboardPages.Rank ? [DashboardQueues.Solo, DashboardQueues.Flex] : DashboardQueues.Ids)
            .Select(q => new Choice<string>(q, DashboardPartViewModel.QueueName(q))).ToList();
        Periods = DashboardPeriods.Ids.Select(p => new Choice<string>(p, DashboardPartViewModel.PeriodName(p))).ToList();
        Roles = DashboardRoles.Ids.Select(r => new Choice<string>(r, DashboardPartViewModel.RoleName(r))).ToList();
        _queue = Queues.FirstOrDefault(q => q.Value == page.Queue) ?? Queues[0];
        _period = Periods.FirstOrDefault(p => p.Value == page.Period) ?? Periods[1];
        _role = Roles.FirstOrDefault(r => r.Value == page.Role) ?? Roles[0];
        _ownTime = page.Seconds is not null;
        _seconds = page.Seconds ?? owner.DefaultSeconds;
        _games = page.Games;
        _champions = page.Champions;
        _showRoles = page.ShowRoles;
        _showShare = page.ShowShare;
        _lastDay = page.LastDay;
        (GamesMin, GamesMax, _) = DashboardPage.GamesRange(page.Kind);
        _loading = false;
        LoadGoals();
    }

    public DashboardPage Page { get; }
    public string Kind => Page.Kind;
    public string KindName => DashboardPartViewModel.PageName(Page.Kind);
    public string Icon => DashboardPartViewModel.PageIcon(Page.Kind);

    public bool HasQueue => Page.HasQueue;
    public bool HasPeriod => Page.HasPeriod;
    public bool IsSession => Kind == DashboardPages.Session;
    public bool IsForm => Kind == DashboardPages.Form;
    public bool IsChampions => Kind == DashboardPages.Champions;
    public bool IsLane => Kind == DashboardPages.Lane;
    public bool IsGoals => Kind == DashboardPages.Goals;
    public bool HasGames => GamesMax > 0;

    public IReadOnlyList<Choice<string>> Queues { get; }
    public IReadOnlyList<Choice<string>> Periods { get; }
    public IReadOnlyList<Choice<string>> Roles { get; }
    public ObservableCollection<DashboardChoice> Goals { get; } = [];

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _title;
    [ObservableProperty] private Choice<string> _queue;
    [ObservableProperty] private Choice<string> _period;
    [ObservableProperty] private Choice<string> _role;
    [ObservableProperty] private bool _ownTime;
    [ObservableProperty] private double _seconds;
    [ObservableProperty] private double _games;
    [ObservableProperty] private double _champions;
    [ObservableProperty] private bool _showRoles;
    [ObservableProperty] private bool _showShare;
    [ObservableProperty] private bool _lastDay;

    public int GamesMin { get; }
    public int GamesMax { get; }

    public string SecondsText => L.F("{0} s", (int)Seconds);

    public string GamesText => Kind switch
    {
        DashboardPages.Session => L.F("Game cards: up to {0}", (int)Games),
        DashboardPages.Form => L.F("Games in the strip: {0}", (int)Games),
        _ => L.F("Games in the chart: up to {0}", (int)Games),
    };

    public string ChampionsText => L.F("Champions listed: up to {0}", (int)Champions);

    public bool NoGoals => Goals.Count == 0;
    public bool NoGoalPicked => Goals.Count > 0 && Goals.All(g => !g.IsSelected);

    // ── In the list ────────────────────────────────────────────────────────────────────────────────

    public int Index { get; private set; }
    private int _count;
    public string Number => (Index + 1).ToString(L.Culture);
    public bool CanMoveUp => Index > 0;
    public bool CanMoveDown => Index < _count - 1;

    internal void SetPosition(int index, int count)
    {
        Index = index;
        _count = count;
        OnPropertyChanged(nameof(Number));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
    }

    /// <summary>Its line in the list: "Flex with friends · Ranked Flex · 30 days".</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string> { Page.Title.Length > 0 ? Page.Title : KindName };
            if (HasQueue) parts.Add(DashboardPartViewModel.QueueName(Page.Queue));
            if (HasPeriod) parts.Add(DashboardPartViewModel.PeriodName(Page.Period));
            if (IsLane && Page.Role.Length > 0) parts.Add(DashboardPartViewModel.RoleName(Page.Role));
            if (IsGoals && Page.Goals.Count > 0) parts.Add(L.P("{0} goal", "{0} goals", Goals.Count(g => g.IsSelected)));
            return string.Join(" · ", parts);
        }
    }

    // ── Changes ────────────────────────────────────────────────────────────────────────────────────

    private void Changed()
    {
        if (_loading) return;
        OnPropertyChanged(nameof(Summary));
        _owner.PageChanged();
    }

    partial void OnTitleChanged(string value)
    {
        var title = value.Trim();
        Page.Title = title.Length > DashboardPage.MaxTitleLength ? title[..DashboardPage.MaxTitleLength] : title;
        Changed();
    }

    partial void OnQueueChanged(Choice<string> value)
    {
        if (value is null) return;
        Page.Queue = value.Value;
        Changed();
    }

    partial void OnPeriodChanged(Choice<string> value)
    {
        if (value is null) return;
        Page.Period = value.Value;
        Changed();
    }

    partial void OnRoleChanged(Choice<string> value)
    {
        if (value is null) return;
        Page.Role = value.Value;
        Changed();
    }

    partial void OnOwnTimeChanged(bool value)
    {
        Page.Seconds = value ? (int)Math.Round(Seconds) : null;
        Changed();
    }

    partial void OnSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(SecondsText));
        if (!OwnTime) return;
        Page.Seconds = Math.Clamp((int)Math.Round(value), DashboardOverlay.MinPageSeconds, DashboardOverlay.MaxPageSeconds);
        Changed();
    }

    /// <summary>The dashboard's time changed: a page without its own follows it (shown when it's switched on).</summary>
    internal void DefaultSecondsChanged()
    {
        if (!OwnTime) Seconds = _owner.DefaultSeconds;
    }

    partial void OnGamesChanged(double value)
    {
        OnPropertyChanged(nameof(GamesText));
        if (GamesMax == 0) return;
        Page.Games = Math.Clamp((int)Math.Round(value), GamesMin, GamesMax);
        Changed();
    }

    partial void OnChampionsChanged(double value)
    {
        OnPropertyChanged(nameof(ChampionsText));
        Page.Champions = Math.Clamp((int)Math.Round(value), DashboardPage.MinChampions, DashboardPage.MaxChampions);
        Changed();
    }

    partial void OnShowRolesChanged(bool value) { Page.ShowRoles = value; Changed(); }
    partial void OnShowShareChanged(bool value) { Page.ShowShare = value; Changed(); }
    partial void OnLastDayChanged(bool value) { Page.LastDay = value; Changed(); }

    /// <summary>A Goals page: every goal, ticked when it's one of the page's (none ticked: all show).</summary>
    internal void LoadGoals()
    {
        if (!IsGoals) return;
        var goals = _owner.App.GoalViewModels();
        if (!Goals.Select(g => (g.Value, g.Label)).SequenceEqual(goals.Select(g => (g.Goal.Id, g.Title))))
        {
            Goals.Clear();
            foreach (var g in goals) Goals.Add(new DashboardChoice(g.Goal.Id, g.Title, Page.Goals.Contains(g.Goal.Id), GoalsChanged));
        }
        OnPropertyChanged(nameof(NoGoals));
        OnPropertyChanged(nameof(NoGoalPicked));
        OnPropertyChanged(nameof(Summary));
    }

    private void GoalsChanged()
    {
        // Goals removed since stay out of the list; the ones ticked here are the page's
        Page.Goals = Goals.Where(g => g.IsSelected).Select(g => g.Value).ToList();
        OnPropertyChanged(nameof(NoGoalPicked));
        Changed();
    }
}

/// <summary>A choice that's ticked or not (a Goals page's goals).</summary>
public sealed partial class DashboardChoice(string value, string label, bool selected, Action changed) : ObservableObject
{
    public string Value { get; } = value;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected = selected;

    partial void OnIsSelectedChanged(bool value) => changed();
}

/// <summary>A queue an overlay counts (W/L counter, last game, streak), ticked or not.</summary>
public sealed partial class OverlayQueueChoice(int queue, string label) : ObservableObject
{
    public int Queue { get; } = queue;
    public string Label { get; } = label;

    /// <summary>The queues by name and "Other queues", ticked as <paramref name="picked"/>; <paramref name="changed"/> gets the new list.</summary>
    public static IReadOnlyList<OverlayQueueChoice> For(IReadOnlyCollection<int> picked, Action<List<int>> changed)
    {
        List<OverlayQueueChoice> choices =
        [
            new(RiotQueues.RankedSolo, L.T("Ranked Solo/Duo")),
            new(RiotQueues.RankedFlex, L.T("Ranked Flex")),
            new(RiotQueues.NormalDraft, L.T("Normal draft")),
            new(RiotQueues.Aram, L.T("ARAM")),
            new(OverlayQueues.Other, L.T("Other queues")),
        ];
        foreach (var q in choices)
        {
            q.IsSelected = picked.Contains(q.Queue);
            q.PropertyChanged += (_, _) => changed(choices.Where(c => c.IsSelected).Select(c => c.Queue).ToList());
        }
        return choices;
    }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>An overlay's look: a preset, then layout, alignment, font, size, colors, background, corners and effects.</summary>
public sealed partial class OverlayStyleViewModel : ObservableObject
{
    private readonly OverlayStyle _style;
    private readonly Func<OverlayStyle> _defaults;
    private readonly Action _changed;
    private readonly Func<string?>? _artMode;
    private bool _loading;

    /// <param name="championOption">The look offers "Your champion in a game" (not for the last game and the randomizer, which have art of their own).</param>
    /// <param name="artMode">The art the overlay shows instead (the last game's, the pick's), for the preview's layout; null for the look's own.</param>
    public OverlayStyleViewModel(OverlayStyle style, Func<OverlayStyle> defaults, Action changed, bool championOption = true, Func<string?>? artMode = null)
    {
        _style = style;
        _defaults = defaults;
        _changed = changed;
        _artMode = artMode;
        ChampionOption = championOption;
        Presets = [new(OverlayPresets.Bar, L.T("Bar")), new(OverlayPresets.Card, L.T("Card")), new(OverlayPresets.Large, L.T("Large"))];
        Layouts = [new("horizontal", L.T("Side by side")), new("vertical", L.T("Stacked"))];
        Aligns = [new("left", L.T("Left")), new("center", L.T("Center")), new("right", L.T("Right"))];
        Champions = [new(OverlayChampionModes.Off, L.T("Don't show")), new(OverlayChampionModes.Icon, L.T("Icon")), new(OverlayChampionModes.Splash, L.T("Splash art"))];
        Load();
    }

    public IReadOnlyList<Choice<string>> Presets { get; }
    public IReadOnlyList<Choice<string>> Layouts { get; }
    public IReadOnlyList<Choice<string>> Aligns { get; }
    public IReadOnlyList<Choice<string>> Champions { get; }

    /// <summary>"Your champion in a game" is offered.</summary>
    public bool ChampionOption { get; }

    /// <summary>The note on where your champion comes from: when it's offered and on.</summary>
    public bool ChampionNoteShown => ChampionOption && _style.Champion != OverlayChampionModes.Off;

    /// <summary>Fonts every Windows PC has; any other installed font's name can be typed.</summary>
    public IReadOnlyList<string> Fonts { get; } = ["Segoe UI", "Bahnschrift", "Arial", "Arial Black", "Impact", "Trebuchet MS", "Verdana", "Georgia", "Consolas", "Segoe UI Black"];

    [ObservableProperty] private Choice<string>? _preset;
    [ObservableProperty] private Choice<string>? _layout;
    [ObservableProperty] private Choice<string>? _align;
    [ObservableProperty] private Choice<string>? _champion;
    [ObservableProperty] private string _font = "";
    [ObservableProperty] private double _size;
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private string _muted = "";
    [ObservableProperty] private string _accent = "";
    [ObservableProperty] private string _win = "";
    [ObservableProperty] private string _loss = "";
    [ObservableProperty] private string _background = "";
    [ObservableProperty] private double _backgroundOpacity;
    [ObservableProperty] private double _radius;
    [ObservableProperty] private bool _shadow;
    [ObservableProperty] private bool _border;
    [ObservableProperty] private bool _animate;

    public IBrush TextBrush => Swatch(Text);
    public IBrush MutedBrush => Swatch(Muted);
    public IBrush AccentBrush => Swatch(Accent);
    public IBrush WinBrush => Swatch(Win);
    public IBrush LossBrush => Swatch(Loss);
    public IBrush BackgroundBrush => Swatch(Background);

    public string SizeText => L.F("{0}%", (int)Size);
    public string OpacityText => L.F("{0}%", (int)BackgroundOpacity);
    public string RadiusText => L.F("{0} px", (int)Radius);

    private static IBrush Swatch(string hex) => OverlayColors.Normalize(hex, "") is { Length: 7 } color ? Palette.Fixed(color) : Brushes.Transparent; // the colour as the stream shows it

    // ── The preview: the page's sizes (CSS px at 100%), scaled down to fit the overlays page ─────────

    public bool IsBar => _style.Preset == OverlayPresets.Bar;
    public bool IsCard => _style.Preset == OverlayPresets.Card;
    public bool IsLarge => _style.Preset == OverlayPresets.Large;
    public bool IsVertical => _style.Layout == "vertical";
    public Avalonia.Layout.Orientation PanelOrientation => IsVertical ? Avalonia.Layout.Orientation.Vertical : Avalonia.Layout.Orientation.Horizontal;
    /// <summary>The badge's name, rank, stats and champions: one line in the bar look, stacked otherwise.</summary>
    public Avalonia.Layout.Orientation LineOrientation => IsBar ? Avalonia.Layout.Orientation.Horizontal : Avalonia.Layout.Orientation.Vertical;
    public double LineSpacing => IsBar ? 14 : 3;

    /// <summary>The art the overlay shows: the type's own (the last game's champion, the pick), else your champion in a game.</summary>
    private string EffectiveArt => _artMode?.Invoke() ?? _style.Champion;

    /// <summary>A champion's art: its icon at the start of the overlay, or its splash art behind it.</summary>
    public bool ShowsChampion => EffectiveArt != OverlayChampionModes.Off;
    public bool ShowsIcon => EffectiveArt == OverlayChampionModes.Icon;
    public bool ShowsSplash => EffectiveArt == OverlayChampionModes.Splash;
    /// <summary>The icon's size (overlay.html: PORTRAIT).</summary>
    public double PortraitPx => BasePx * (IsBar ? 1.5 : IsCard ? 3 : 4.4);

    /// <summary>Where the splash art goes: away from the text (right; left when right-aligned; top when stacked). overlay.html: art-*.</summary>
    private string ArtSide => IsVertical ? "top" : _style.Align == "right" ? "left" : "right";

    private static Avalonia.RelativePoint At(double x, double y) => new(x, y, Avalonia.RelativeUnit.Relative);

    /// <summary>From the text's side toward the art's.</summary>
    private (Avalonia.RelativePoint Start, Avalonia.RelativePoint End) ArtDirection => ArtSide switch
    {
        "top" => (At(0.5, 1), At(0.5, 0)),
        "left" => (At(1, 0.5), At(0, 0.5)),
        _ => (At(0, 0.5), At(1, 0.5)),
    };

    /// <summary>Over everything: the background color, solid behind the text, fading out over the champion.</summary>
    public IBrush SplashShade
    {
        get
        {
            if (!Avalonia.Media.Color.TryParse(_style.Background, out var c)) c = Colors.Black;
            var solid = Avalonia.Media.Color.FromArgb((byte)Math.Round(Math.Max(70, _style.BackgroundOpacity) * 2.55), c.R, c.G, c.B);
            var (start, end) = ArtDirection;
            return new LinearGradientBrush
            {
                StartPoint = start, EndPoint = end,
                GradientStops = { new GradientStop(solid, 0), new GradientStop(solid, 0.3), new GradientStop(Avalonia.Media.Color.FromArgb(0, c.R, c.G, c.B), 0.85) },
            };
        }
    }

    /// <summary>The art's own edge on the text's side fades out.</summary>
    public IBrush SplashMask
    {
        get
        {
            var (start, end) = ArtDirection;
            return new LinearGradientBrush { StartPoint = start, EndPoint = end, GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 0.35) } };
        }
    }

    // The art's area in a 4×4 grid over the panel: three quarters on its side; in the bar look a block at the end.
    public int SplashColumn => ArtSide == "right" ? 1 : 0;
    public int SplashColumnSpan => ArtSide == "top" ? 4 : 3;
    public int SplashRowSpan => ArtSide == "top" ? 3 : 4;
    public double SplashWidth => IsBar && ArtSide != "top" ? BasePx * 7.5 : double.NaN;
    public Avalonia.Layout.HorizontalAlignment SplashAlign => !IsBar ? Avalonia.Layout.HorizontalAlignment.Stretch
        : ArtSide == "left" ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right;

    /// <summary>The page's base font size for the preset (overlay.html: BASE).</summary>
    public double BasePx => IsCard ? 24 : 26;
    public double SmallPx => BasePx * 0.72;
    public double LabelPx => BasePx * 0.7;
    public double NotePx => BasePx * 0.6;
    public double BigPx => BasePx * (IsBar ? 1 : IsCard ? 1.9 : 3.2);
    /// <summary>A heading: the last game's result, the pick's name (overlay.html: .title).</summary>
    public double TitlePx => BasePx * (IsBar ? 1 : IsCard ? 1.3 : 2);
    public double EmblemPx => BasePx * (IsBar ? 2.2 : IsCard ? 4.6 : 7);
    public double ChampPx => SmallPx * 1.9;
    public Avalonia.Thickness PanelPadding
    {
        get
        {
            // With splash art: room for it on its side (overlay.html: .panel.art-*).
            double x = BasePx * 0.85, y = BasePx * 0.55, room = BasePx * (IsBar ? 6 : 5.5);
            return !ShowsSplash ? new(x, y)
                : ArtSide == "top" ? new(x, BasePx * 5, x, y)
                : ArtSide == "left" ? new(room, y, x, y)
                : new(x, y, room, y);
        }
    }
    public Avalonia.CornerRadius PanelRadius => new(_style.Radius);
    public IBrush PanelBorderBrush => _style.Border ? AccentBrush : Brushes.Transparent;
    public FontFamily PreviewFont => new(_style.Font + ", Segoe UI, Inter");
    /// <summary>Stacked: centered, as the page centers a vertical layout.</summary>
    public Avalonia.Layout.HorizontalAlignment ContentAlign => IsVertical ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Left;

    /// <summary>The section's one-line summary: "Card · Segoe UI · 100%".</summary>
    public string Summary => ChampionOption && _style.Champion != OverlayChampionModes.Off
        ? L.F("{0} · {1}", L.F("{0} · {1} · {2}", Preset?.Label ?? "", _style.Font, SizeText), Champion?.Label ?? "")
        : L.F("{0} · {1} · {2}", Preset?.Label ?? "", _style.Font, SizeText);

    public Avalonia.Layout.HorizontalAlignment PreviewAlign => _style.Align switch
    {
        "center" => Avalonia.Layout.HorizontalAlignment.Center,
        "right" => Avalonia.Layout.HorizontalAlignment.Right,
        _ => Avalonia.Layout.HorizontalAlignment.Left,
    };

    /// <summary>The background color at its opacity.</summary>
    public IBrush PanelBrush
    {
        get
        {
            if (!Avalonia.Media.Color.TryParse(_style.Background, out var c)) c = Colors.Black;
            return new SolidColorBrush(Avalonia.Media.Color.FromArgb((byte)Math.Round(_style.BackgroundOpacity * 2.55), c.R, c.G, c.B));
        }
    }

    /// <summary>The overlay's size, at 80% so a card sits in the preview as it would in a corner of the stream.</summary>
    public ITransform PreviewTransform => new ScaleTransform(_style.Size / 100.0 * 0.8, _style.Size / 100.0 * 0.8);

    public IEffect? PreviewShadow => _style.Shadow ? new DropShadowEffect { BlurRadius = 5, OffsetX = 0, OffsetY = 2, Color = Colors.Black, Opacity = 0.85 } : null;

    private static readonly string[] PreviewProperties =
    [
        nameof(IsBar), nameof(IsCard), nameof(IsLarge), nameof(IsVertical), nameof(PanelOrientation), nameof(LineOrientation), nameof(LineSpacing), nameof(ShowsChampion), nameof(ChampionNoteShown), nameof(ShowsIcon), nameof(ShowsSplash), nameof(PortraitPx), nameof(SplashShade), nameof(SplashMask), nameof(SplashColumn), nameof(SplashColumnSpan), nameof(SplashRowSpan), nameof(SplashWidth), nameof(SplashAlign), nameof(BasePx), nameof(SmallPx), nameof(LabelPx),
        nameof(NotePx), nameof(BigPx), nameof(TitlePx), nameof(EmblemPx), nameof(ChampPx), nameof(PanelPadding), nameof(PanelRadius), nameof(PanelBorderBrush),
        nameof(PreviewFont), nameof(PreviewAlign), nameof(PanelBrush), nameof(PreviewTransform), nameof(PreviewShadow), nameof(ContentAlign), nameof(Summary),
    ];

    internal void NotifyPreview()
    {
        foreach (var name in PreviewProperties) OnPropertyChanged(name);
    }

    private void Load()
    {
        _loading = true;
        Preset = Presets.FirstOrDefault(p => p.Value == _style.Preset) ?? Presets[1];
        Layout = Layouts.FirstOrDefault(p => p.Value == _style.Layout) ?? Layouts[0];
        Align = Aligns.FirstOrDefault(p => p.Value == _style.Align) ?? Aligns[0];
        Champion = Champions.FirstOrDefault(p => p.Value == _style.Champion) ?? Champions[0];
        Font = _style.Font;
        Size = _style.Size;
        Text = _style.Text;
        Muted = _style.Muted;
        Accent = _style.Accent;
        Win = _style.Win;
        Loss = _style.Loss;
        Background = _style.Background;
        BackgroundOpacity = _style.BackgroundOpacity;
        Radius = _style.Radius;
        Shadow = _style.Shadow;
        Border = _style.Border;
        Animate = _style.Animate;
        _loading = false;
    }

    /// <summary>Back to the overlay's original look.</summary>
    [RelayCommand]
    private void ResetLook()
    {
        var d = _defaults();
        _style.Preset = d.Preset; _style.Layout = d.Layout; _style.Align = d.Align; _style.Font = d.Font; _style.Size = d.Size;
        _style.Text = d.Text; _style.Muted = d.Muted; _style.Accent = d.Accent; _style.Win = d.Win; _style.Loss = d.Loss;
        _style.Background = d.Background; _style.BackgroundOpacity = d.BackgroundOpacity; _style.Radius = d.Radius;
        _style.Shadow = d.Shadow; _style.Border = d.Border; _style.Animate = d.Animate; _style.Champion = d.Champion;
        Load();
        foreach (var name in new[] { nameof(TextBrush), nameof(MutedBrush), nameof(AccentBrush), nameof(WinBrush), nameof(LossBrush), nameof(BackgroundBrush) }) OnPropertyChanged(name);
        NotifyPreview();
        _changed();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading) return;
        switch (e.PropertyName)
        {
            case nameof(Preset) when Preset is not null: _style.Preset = Preset.Value; break;
            case nameof(Layout) when Layout is not null: _style.Layout = Layout.Value; break;
            case nameof(Align) when Align is not null: _style.Align = Align.Value; break;
            case nameof(Champion) when Champion is not null: _style.Champion = Champion.Value; break;
            case nameof(Font): _style.Font = Font; break;
            case nameof(Size): _style.Size = (int)Math.Round(Size); OnPropertyChanged(nameof(SizeText)); break;
            case nameof(Text): _style.Text = Color(Text, _style.Text); OnPropertyChanged(nameof(TextBrush)); break;
            case nameof(Muted): _style.Muted = Color(Muted, _style.Muted); OnPropertyChanged(nameof(MutedBrush)); break;
            case nameof(Accent): _style.Accent = Color(Accent, _style.Accent); OnPropertyChanged(nameof(AccentBrush)); break;
            case nameof(Win): _style.Win = Color(Win, _style.Win); OnPropertyChanged(nameof(WinBrush)); break;
            case nameof(Loss): _style.Loss = Color(Loss, _style.Loss); OnPropertyChanged(nameof(LossBrush)); break;
            case nameof(Background): _style.Background = Color(Background, _style.Background); OnPropertyChanged(nameof(BackgroundBrush)); break;
            case nameof(BackgroundOpacity): _style.BackgroundOpacity = (int)Math.Round(BackgroundOpacity); OnPropertyChanged(nameof(OpacityText)); break;
            case nameof(Radius): _style.Radius = (int)Math.Round(Radius); OnPropertyChanged(nameof(RadiusText)); break;
            case nameof(Shadow): _style.Shadow = Shadow; break;
            case nameof(Border): _style.Border = Border; break;
            case nameof(Animate): _style.Animate = Animate; break;
            default: return;
        }
        _style.Normalize();
        NotifyPreview();
        _changed();
    }

    /// <summary>A typed color once it's a whole one ("#2a9", "#22AA99"); until then the last good one stays.</summary>
    private static string Color(string typed, string current) => OverlayColors.Normalize(typed, current);
}

/// <summary>A transition an overlay can come and go with, picked or not.</summary>
public sealed partial class OverlayTransitionChoice(string value, string label) : ObservableObject
{
    public string Value { get; } = value;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>When an overlay is on screen (always, or now and then) and the transitions it comes and goes with.</summary>
public sealed partial class OverlayTimingViewModel : ObservableObject
{
    private readonly OverlayTiming _timing;
    private readonly Action _changed;
    private readonly Action _showNow;
    private readonly bool _loading;

    /// <param name="carousel">A carousel's: the same choices, said of the carousel (its slides turn while it's on screen).</param>
    public OverlayTimingViewModel(OverlayTiming timing, Action changed, Action showNow, bool carousel = false)
    {
        _timing = timing;
        _changed = changed;
        _showNow = showNow;
        _loading = true;
        IsCarousel = carousel;
        Modes = [new(OverlayTimingModes.Always, L.T("Always")), new(OverlayTimingModes.Periodic, L.T("Now and then")), new(OverlayTimingModes.Change, L.T("Only when it changes"))];
        _mode = Modes.FirstOrDefault(m => m.Value == timing.Mode) ?? Modes[0];
        _showSeconds = timing.ShowSeconds;
        _everyMinutes = timing.EveryMinutes;
        _showOnChange = timing.ShowOnChange;
        _transitionMs = timing.TransitionMs;
        Transitions =
        [
            new(OverlayTransitions.Fade, L.T("Fade")),
            new(OverlayTransitions.SlideLeft, L.T("Slide from the left")),
            new(OverlayTransitions.SlideRight, L.T("Slide from the right")),
            new(OverlayTransitions.SlideUp, L.T("Slide up")),
            new(OverlayTransitions.SlideDown, L.T("Slide down")),
            new(OverlayTransitions.Zoom, L.T("Zoom")),
            new(OverlayTransitions.Pop, L.T("Pop")),
            new(OverlayTransitions.Flip, L.T("Flip")),
            new(OverlayTransitions.Blur, L.T("Blur")),
            new(OverlayTransitions.Wipe, L.T("Wipe")),
        ];
        foreach (var t in Transitions)
        {
            t.IsSelected = timing.Transitions.Contains(t.Value);
            t.PropertyChanged += (_, _) => SaveTransitions();
        }
        _loading = false;
    }

    public IReadOnlyList<Choice<string>> Modes { get; }
    public bool IsCarousel { get; }
    public IReadOnlyList<OverlayTransitionChoice> Transitions { get; }

    [ObservableProperty] private Choice<string> _mode;
    [ObservableProperty] private double _showSeconds;
    [ObservableProperty] private double _everyMinutes;
    [ObservableProperty] private bool _showOnChange;
    [ObservableProperty] private double _transitionMs;

    public bool IsPeriodic => Mode.Value == OverlayTimingModes.Periodic;
    public bool IsOnChange => Mode.Value == OverlayTimingModes.Change;

    /// <summary>How long it stays each time it comes up (now and then, or when it changes).</summary>
    public bool HasShowSeconds => IsPeriodic || IsOnChange;

    /// <summary>What the chosen mode means for this overlay.</summary>
    public string ModeNote => Mode.Value switch
    {
        OverlayTimingModes.Change => IsCarousel
            ? L.T("Comes up when a slide's figures change (a game ends, a new rank), turns through its slides, then goes.")
            : L.T("Comes up when its figures change (a game ends, a new rank, a roll), then goes after the time below."),
        OverlayTimingModes.Periodic => L.T("Comes up for a while every few minutes, then goes."),
        _ => IsCarousel ? L.T("Stays on screen, turning through its slides.") : L.T("Stays on screen (while it has something to show)."),
    };

    /// <summary>The section's one-line summary: "Always on screen · Fade" or "20 s every 5 min · 3 transitions".</summary>
    public string Summary
    {
        get
        {
            var when = IsPeriodic ? L.F("{0} s every {1} min", (int)ShowSeconds, (int)EveryMinutes)
                : IsOnChange ? L.F("{0} s when it changes", (int)ShowSeconds)
                : L.T("Always on screen");
            var picked = Transitions.Where(t => t.IsSelected).ToList();
            var how = picked.Count switch
            {
                0 => L.T("Fade"),
                1 => picked[0].Label,
                var n => L.P("{0} transition", "{0} transitions", n),
            };
            return when + " · " + how;
        }
    }
    public string ShowSecondsText => L.F("{0} s", (int)ShowSeconds);
    public string EveryMinutesText => L.F("{0} min", (int)EveryMinutes);
    public string TransitionText => L.F("{0} s", (TransitionMs / 1000).ToString("0.0", L.Culture));

    /// <summary>None picked: the page fades (and says so here).</summary>
    public bool NoTransitionPicked => Transitions.All(t => !t.IsSelected);

    /// <summary>More than one picked: one of them at random each time.</summary>
    public bool SeveralTransitions => Transitions.Count(t => t.IsSelected) > 1;

    /// <summary>Brings the overlay up on the stream now (or plays its entrance again when it's always shown).</summary>
    [RelayCommand]
    private void ShowNow() => _showNow();

    private void SaveTransitions()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(NoTransitionPicked));
        OnPropertyChanged(nameof(SeveralTransitions));
        if (_loading) return;
        _timing.Transitions = Transitions.Where(t => t.IsSelected).Select(t => t.Value).ToList();
        if (_timing.Transitions.Count == 0) _timing.Transitions = [OverlayTransitions.Fade];
        _changed();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading) return;
        switch (e.PropertyName)
        {
            case nameof(Mode) when Mode is not null:
                _timing.Mode = Mode.Value;
                foreach (var name in new[] { nameof(IsPeriodic), nameof(IsOnChange), nameof(HasShowSeconds), nameof(ModeNote) }) OnPropertyChanged(name);
                break;
            case nameof(ShowSeconds): _timing.ShowSeconds = (int)Math.Round(ShowSeconds); OnPropertyChanged(nameof(ShowSecondsText)); break;
            case nameof(EveryMinutes): _timing.EveryMinutes = (int)Math.Round(EveryMinutes); OnPropertyChanged(nameof(EveryMinutesText)); break;
            case nameof(ShowOnChange): _timing.ShowOnChange = ShowOnChange; break;
            case nameof(TransitionMs): _timing.TransitionMs = (int)Math.Round(TransitionMs); OnPropertyChanged(nameof(TransitionText)); break;
            default: return;
        }
        _timing.Normalize();
        OnPropertyChanged(nameof(Summary));
        _changed();
    }
}

/// <summary>A badge stat in the preview, colored as the page colors it.</summary>
public sealed record OverlayPreviewStat(string Label, string Value, IBrush Brush);

/// <summary>A W/L counter's figures for the preview, with its look.</summary>
public sealed record RecordPreview(RecordOverlayData Data, OverlayStyleViewModel Style)
{
    /// <summary>The label as the page shows it (in capitals).</summary>
    public string Label => Data.Label.ToUpper(L.Culture);
    public bool HasLabel => Label.Length > 0;
    public IBrush LpBrush => Data.LpPositive ? Style.WinBrush : Style.LossBrush;
    public bool HasStreak => Data.Streak is not null;
    public IBrush StreakBrush => Data.StreakWin ? Style.WinBrush : Style.LossBrush;
}

/// <summary>The rank badge's figures for the preview, with the emblem as an image.</summary>
public sealed record BadgePreview(BadgeOverlayData Data, Avalonia.Media.Imaging.Bitmap? Emblem, IReadOnlyList<OverlayPreviewStat> Stats, OverlayStyleViewModel Style)
{
    public bool HasEmblem => Emblem is not null;
    public bool HasName => Data.Name is not null;
    public bool HasRank => Data.Rank is not null;
    public bool HasStats => Stats.Count > 0;
    public bool HasChampions => Data.Champions.Count > 0;
    public bool HasNote => Data.Note is not null;
}

/// <summary>The last game's figures for the preview.</summary>
public sealed record LastGamePreview(LastGameOverlayData Data, OverlayStyleViewModel Style)
{
    public string Label => Data.Label.ToUpper(L.Culture);
    public bool HasLabel => Label.Length > 0;
    public IBrush ResultBrush => Data.Win ? Style.WinBrush : Style.LossBrush;
    public IBrush LpBrush => Data.LpPositive ? Style.WinBrush : Style.LossBrush;
    public bool HasChampion => Data.Champion is not null;
    public bool HasKda => Data.Kda is not null;
    public bool HasCs => Data.Cs is not null;
    public bool HasLp => Data.Lp is not null;
    public bool HasDuration => Data.Duration is not null;
    public bool HasQueue => Data.Queue is not null;
    public bool HasNote => Data.Note is not null;
}

/// <summary>A goal's figures for the preview: the bar as two widths (overlay.html: 10em, 14em in the large look).</summary>
public sealed record GoalPreview(GoalOverlayData Data, OverlayStyleViewModel Style)
{
    public string Label => Data.Label.ToUpper(L.Culture);
    public bool HasLabel => Label.Length > 0;
    public bool HasBar => Data.Fraction is not null;
    public double BarWidth => Style.BasePx * (Style.IsLarge ? 14 : 10);
    public double FillWidth => BarWidth * Math.Clamp(Data.Fraction ?? 0, 0, 1);
    public double BarHeight => Style.BasePx * 0.32;
    public IBrush FillBrush => Data.Reached ? Style.WinBrush : Style.AccentBrush;
}

/// <summary>A streak's figures for the preview.</summary>
public sealed record StreakPreview(StreakOverlayData Data, OverlayStyleViewModel Style)
{
    public string Label => Data.Label.ToUpper(L.Culture);
    public bool HasLabel => Label.Length > 0;
    public IBrush Brush => Data.Win ? Style.WinBrush : Style.LossBrush;
    public string Caption => Data.Caption.ToUpper(L.Culture);

    /// <summary>A flame for wins, a falling line for losses (overlay.html draws the same).</summary>
    public string Icon => Data.Win ? "flame" : "trending-down";
}

/// <summary>A roll for the preview: one pick (its name, and role), or a team's five.</summary>
public sealed record RollPreview(OverlayRollData Data, OverlayStyleViewModel Style)
{
    public string Label => Data.Label.ToUpper(L.Culture);
    public bool HasLabel => Label.Length > 0;
    public bool IsTeam => Data.Team;
    public bool IsSingle => !Data.Team;
    public OverlayRollPick? Pick => Data.Picks.FirstOrDefault();
    public bool HasRole => !Data.Team && Pick?.Role is not null;
    public double SeatPx => Style.BasePx * 2.6;
}
