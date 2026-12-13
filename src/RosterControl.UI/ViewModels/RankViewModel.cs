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
/// Rank (My history): the account's current rank in Solo/Duo or Flex, and its LP over time from the snapshots the app
/// keeps on each refresh (Riot only gives the current rank, so the chart starts when the account was connected), with
/// every change listed.
/// </summary>
public sealed partial class RankViewModel : ObservableObject, IPage, IPlayerStatsPage
{
    private readonly IShell _shell;

    public RankViewModel(IShell shell)
    {
        _shell = shell;
        QueueOptions = [new RankQueueChoice("RANKED_SOLO_5x5", L.T("Ranked Solo/Duo")), new RankQueueChoice("RANKED_FLEX_SR", L.T("Ranked Flex"))];
        QueueOptions[0].IsSelected = true;
    }

    public string Title => L.T("Rank");
    public MainWindowViewModel? Main => _shell as MainWindowViewModel;
    public IReadOnlyList<RankQueueChoice> QueueOptions { get; }
    public ObservableCollection<RankEntryViewModel> Entries { get; } = [];
    public ObservableCollection<GoalViewModel> Goals { get; } = [];
    public bool HasGoals => Goals.Count > 0;

    /// <summary>The form for a new goal while it's open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingGoal))]
    private GoalEditorViewModel? _goalEditor;

    public bool IsEditingGoal => GoalEditor is not null;

    [RelayCommand]
    private void NewGoal()
    {
        if (Main is { } main) GoalEditor = new GoalEditorViewModel(main, () => GoalEditor = null);
    }

    [ObservableProperty]
    private string _queue = "RANKED_SOLO_5x5";

    [ObservableProperty]
    private bool _hasAccount;

    [ObservableProperty]
    private bool _isRanked;

    [ObservableProperty]
    private string _rankText = "";

    [ObservableProperty]
    private string _recordText = "";

    [ObservableProperty]
    private IBrush _recordBrush = Palette.Hex(Palette.Muted);

    [ObservableProperty]
    private string _emptyText = "";

    [ObservableProperty]
    private IReadOnlyList<TrendPoint> _points = [];

    [ObservableProperty]
    private IReadOnlyList<TrendBand> _bands = [];

    [ObservableProperty]
    private bool _hasChart;

    [ObservableProperty]
    private string _sinceText = "";

    /// <summary>Some LP shown is an estimate (the footnote for the asterisks).</summary>
    [ObservableProperty]
    private bool _hasEstimates;

    /// <summary>The usual gain and loss the estimates go by (the player's own, or the default).</summary>
    [ObservableProperty]
    private string _typicalText = "";

    /// <summary>LP gained or lost each day of the last two weeks (bars below zero for a loss).</summary>
    [ObservableProperty] private IReadOnlyList<BarItem> _lpDayBars = [];

    /// <summary>Ranked games each day, coloured by that day's win rate.</summary>
    [ObservableProperty] private IReadOnlyList<BarItem> _gameDayBars = [];

    [ObservableProperty] private bool _hasDays;
    [ObservableProperty] private string _daysText = "";

    /// <summary>Days on the bars: two weeks.</summary>
    internal const int Days = 14;

    /// <summary>LP on the chart's axis: the rank at that value ("Gold II").</summary>
    public Func<double, string> LadderFormat { get; } = v => Ladder((int)Math.Round(v));

    /// <summary>The time axis: days, or times of day while the history covers less than two days.</summary>
    [ObservableProperty]
    private Func<double, string> _dateFormat = Day;

    private static string Day(double v) => L.MonthDay(DateTimeOffset.FromUnixTimeSeconds((long)v).ToLocalTime().DateTime);
    private static string Time(double v) => DateTimeOffset.FromUnixTimeSeconds((long)v).ToLocalTime().ToString("t", L.Culture);

    partial void OnQueueChanged(string value)
    {
        foreach (var q in QueueOptions) q.IsSelected = q.Queue == value;
        Refresh();
    }

    [RelayCommand]
    private void SetQueue(RankQueueChoice choice) => Queue = choice.Queue;

    [RelayCommand]
    private Task OpenSettings() => Main?.NavigateAsync(Section.Settings) ?? Task.CompletedTask;

    public Task OnNavigatedToAsync()
    {
        Refresh();
        return Task.CompletedTask;
    }

    public void OnPlayerStatsChanged() => Refresh();

    private static string Ladder(int value)
    {
        if (value >= RankLadder.ApexStart) return MainWindowViewModel.TierName("MASTER");
        var step = RankLadder.Steps().LastOrDefault(s => s.Value <= value);
        return step.Tier is null ? "" : MainWindowViewModel.RankName(step.Tier, step.Division);
    }

    internal void Refresh()
    {
        var main = Main;
        HasAccount = main?.RiotAccount is not null;
        Entries.Clear();
        Goals.Clear();
        foreach (var goal in main?.GoalViewModels() ?? []) Goals.Add(goal);
        OnPropertyChanged(nameof(HasGoals));
        if (main is null || !HasAccount)
        {
            IsRanked = HasChart = HasDays = false;
            EmptyText = L.T("Connect your Riot account in Settings to see your rank here.");
            return;
        }

        var current = main.RiotHistory.Ranks.FirstOrDefault(r => r.Queue == Queue);
        IsRanked = current is not null && current.Tier.Length > 0;
        if (IsRanked)
        {
            RankText = MainWindowViewModel.RankText(current!.Tier, current.Division, current.Lp);
            var games = current.Wins + current.Losses;
            var rate = games > 0 ? (double)current.Wins / games : double.NaN;
            RecordText = L.F("{0} · {1}", PlayerStatsFormat.Record(current.Wins, current.Losses), PlayerStatsFormat.Percent(rate));
            RecordBrush = PlayerStatsFormat.Brush(rate);
        }
        else
        {
            RankText = L.T("Unranked");
            RecordText = "";
        }

        var snapshots = main.RankSnapshots.Where(s => s.Queue == Queue).OrderBy(s => s.At).ToList();
        HasChart = snapshots.Count > 0;
        EmptyText = IsRanked ? L.T("Your LP history starts with the next refresh.") : L.T("No ranked games in this queue this season.");
        SinceText = snapshots.Count > 0
            ? L.F("Recorded since {0}. Riot only gives your current rank, so the app saves it each time it checks: when it starts, every hour, on Refresh and, on Windows with League client integration, a few minutes after each game. Games played while it wasn't running show up as one change.", L.MonthDay(snapshots[0].At.ToLocalTime().DateTime))
            : "";
        DateFormat = snapshots.Count > 1 && snapshots[^1].At - snapshots[0].At < TimeSpan.FromDays(2) ? Time : Day;
        // The snapshots, and between them an estimated point for each game a change covers (drawn dashed and hollow).
        var (lpPoints, lpGames, typical) = LpPerGame.For(main.RiotHistory, snapshots, main.RiotAccount!.Puuid, Queue);
        // What the estimates go by, so they can be checked against what the client showed.
        TypicalText = typical.From > 0
            ? L.F("Your usual LP: +{0} a win, −{1} a loss (the middle of the last {2} changes the app saw game by game). Riot doesn't say which games were autofilled or protected, so the estimates don't guess.", typical.Gain, typical.Loss, typical.From)
            : L.F("Until the app has seen a change game by game, estimates use {0} LP a win or loss.", LpPerGame.DefaultGain);
        Points = lpPoints.Select(p =>
        {
            var (tier, division, lp) = RankLadder.FromValue(p.Ladder);
            var when = L.MonthDay(p.At.ToLocalTime().DateTime) + " " + p.At.ToLocalTime().ToString("t", L.Culture);
            return new TrendPoint(p.At.ToUnixTimeSeconds(), p.Ladder, p.Estimated
                ? L.F("{0} · {1} · about {2}*", when, p.Win == true ? L.T("Victory") : L.T("Defeat"), MainWindowViewModel.RankText(tier, division, lp))
                : L.F("{0} · {1}", when, MainWindowViewModel.RankText(tier, division, lp)), p.Estimated);
        }).ToList();
        HasEstimates = lpGames.Any(g => g.Estimated) || lpPoints.Any(p => p.Estimated);
        UpdateDays(main, snapshots);
        Bands = RankLadder.Steps().Select(s => new TrendBand(s.Value, s.Tier == "MASTER" ? MainWindowViewModel.TierName("MASTER") : MainWindowViewModel.RankName(s.Tier, s.Division))).ToList();

        // The changes, newest first, each with its LP difference from the one before.
        for (var i = snapshots.Count - 1; i >= 0; i--)
        {
            var s = snapshots[i];
            var change = i > 0 ? s.Ladder - snapshots[i - 1].Ladder : (int?)null;
            // How many ranked games the change covers: several when they were played while the app wasn't checking.
            var (games, wins) = i > 0 ? RankHistory.GamesBetween(snapshots[i - 1], s) : (0, 0);
            var kind = i > 0 ? LpPerGame.Kind(snapshots[i - 1], s, typical) : LpSpanKind.Games;
            Entries.Add(new RankEntryViewModel(
                L.MonthDay(s.At.ToLocalTime().DateTime) + " " + s.At.ToLocalTime().ToString("t", L.Culture),
                MainWindowViewModel.RankText(s.Tier, s.Division, s.Lp),
                change is { } c ? (c > 0 ? "+" : c < 0 ? "−" : "±") + Math.Abs(c).ToString(L.Culture) + " LP" : "",
                Palette.Hex(change is > 0 ? Palette.Good : change is < 0 ? Palette.Bad : Palette.Muted),
                PlayerStatsFormat.Record(s.Wins, s.Losses))
            {
                GamesText = i == 0 ? L.T("History starts") : kind switch
                {
                    LpSpanKind.NewSeason => L.T("A new season: ranks were reset"),
                    LpSpanKind.Decay => L.T("No ranked games: decay from inactivity"),
                    LpSpanKind.Dodge => L.T("No ranked games (a dodge or an adjustment)"),
                    LpSpanKind.Adjustment => L.T("No ranked games (an adjustment)"),
                    _ when games == 1 => L.T("1 game"),
                    _ => L.F("Over {0} games ({1})", games, PlayerStatsFormat.Record(wins, games - wins)),
                },
                IsCombined = games > 1,
                IsUnusual = kind == LpSpanKind.Unusual,
                IsTierDrop = kind == LpSpanKind.TierDrop,
                // The games it covers, each with its estimated share (when they're on the device).
                Games = i == 0 || games < 2 ? [] : lpGames.Where(g => g.At > snapshots[i - 1].At && g.At <= s.At).OrderByDescending(g => g.At)
                    .Select(g => new RankGameViewModel(
                        L.MonthDay(g.At.ToLocalTime().DateTime) + " " + g.At.ToLocalTime().ToString("t", L.Culture),
                        g.Win ? L.T("Victory") : L.T("Defeat"),
                        PlayerStatsFormat.LpChange(g.Change, g.Estimated),
                        Palette.Hex(g.Win ? Palette.Good : Palette.Bad))).ToList(),
            });
        }
    }
}

public sealed partial class RankViewModel
{
    private void UpdateDays(MainWindowViewModel main, IReadOnlyList<RankSnapshot> snapshots)
    {
        var days = RankDays.For(snapshots, main.RiotHistory, main.RiotAccount!.Puuid, Queue, DateOnly.FromDateTime(DateTime.Now), Days);
        HasDays = days.Any(d => d.Changed || d.Games > 0);
        string Lp(int lp) => (lp > 0 ? "+" : lp < 0 ? "−" : "±") + Math.Abs(lp).ToString(L.Culture);
        string Day(DateOnly d) => L.MonthDay(d.ToDateTime(TimeOnly.MinValue));
        LpDayBars = days.Select(d => new BarItem(Day(d.Day), d.Lp, d.Changed ? Lp(d.Lp) : "",
            Day(d.Day) + " · " + (!d.Tracked ? L.T("before your LP history starts") : !d.Changed ? L.T("no change seen") : Lp(d.Lp) + " LP" + (d.SeasonReset ? " · " + L.T("a season reset, left out") : "")),
            d.Lp > 0 ? Palette.Good : d.Lp < 0 ? Palette.Bad : Palette.Muted)).ToList();
        GameDayBars = days.Select(d => new BarItem(Day(d.Day), d.Games, d.Games > 0 ? d.Games.ToString(L.Culture) : "",
            Day(d.Day) + " · " + (d.Games == 0 ? L.T("No games") : L.P("{0} game", "{0} games", d.Games) + " · " + PlayerStatsFormat.Record(d.Wins, d.Losses)),
            d.Games == 0 ? Palette.Muted : (double)d.Wins / d.Games >= 0.55 ? Palette.Good : (double)d.Wins / d.Games <= 0.45 ? Palette.Bad : Palette.Gold)).ToList();
        var games = days.Sum(d => d.Games);
        var wins = days.Sum(d => d.Wins);
        DaysText = L.F("Last {0} days: {1} LP over {2} ({3}).", days.Count, Lp(days.Sum(d => d.Lp)), L.P("{0} game", "{0} games", games), PlayerStatsFormat.Record(wins, games - wins));
    }
}

public sealed partial class RankQueueChoice(string queue, string label) : ObservableObject
{
    public string Queue { get; } = queue;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>One change in the LP history, with the ranked games it covers.</summary>
public sealed record RankEntryViewModel(string WhenText, string RankText, string ChangeText, IBrush ChangeBrush, string RecordText)
{
    public bool HasChange => ChangeText.Length > 0;
    public string GamesText { get; init; } = "";
    /// <summary>Several games in one change: the app wasn't checking between them.</summary>
    public bool IsCombined { get; init; }
    /// <summary>The games a combined change covers, each with its estimated share.</summary>
    public IReadOnlyList<RankGameViewModel> Games { get; init; } = [];
    public bool HasGames => Games.Count > 0;
    /// <summary>Far off the player's usual gains and losses (Riot doesn't say why): the entry lists the possible reasons.</summary>
    public bool IsUnusual { get; init; }
    /// <summary>Includes dropping a tier: Riot places the player at 25, 50 or 75 LP, so the games show the usual LP.</summary>
    public bool IsTierDrop { get; init; }
}

/// <summary>One game under a combined LP change: its estimated share ("+21 LP*").</summary>
public sealed record RankGameViewModel(string WhenText, string ResultText, string LpText, IBrush ResultBrush);

/// <summary>A choice in a picker (its label shown).</summary>
public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Adding a goal (the Rank page): pick the kind, then its fields: a rank (queue, tier, division, optional date); a stat
/// (which, target, over how many games, optionally a queue, champion and role); a win rate (target, games, scope); or a
/// habit (at most N games a day, or stop after N losses).
/// </summary>
public sealed partial class GoalEditorViewModel : ObservableObject
{
    private readonly MainWindowViewModel _main;
    private readonly Action _close;

    public GoalEditorViewModel(MainWindowViewModel main, Action close)
    {
        _main = main;
        _close = close;
        Kinds = [new(GoalKind.Rank, L.T("Reach a rank")), new(GoalKind.Stat, L.T("A stat")), new(GoalKind.WinRate, L.T("A win rate")), new(GoalKind.Habit, L.T("A playing habit"))];
        RankQueues = [new("RANKED_SOLO_5x5", L.T("Ranked Solo/Duo")), new("RANKED_FLEX_SR", L.T("Ranked Flex"))];
        Tiers = RankLadder.Tiers.Select(t => new Choice<string>(t, MainWindowViewModel.TierName(t))).ToList();
        Divisions = RankLadder.Divisions.Select(d => new Choice<string>(d, d)).ToList();
        Stats = Enum.GetValues<GoalStat>().Select(s => new Choice<GoalStat>(s, GoalViewModel.StatName(s))).ToList();
        Habits = [new(HabitKind.MaxGamesPerDay, L.T("At most this many games a day")), new(HabitKind.StopAfterLosses, L.T("Stop after this many losses in a row"))];
        Queues = [new(0, L.T("Summoner's Rift")), new(RiotQueues.RankedSolo, L.T("Ranked Solo/Duo")), new(RiotQueues.RankedFlex, L.T("Ranked Flex")),
            new(RiotQueues.NormalDraft, L.T("Normal draft")), new(RiotQueues.Aram, L.T("ARAM"))];
        Roles = [new(null, L.T("Any role")), .. PositionInfo.All.Select(p => new Choice<Position?>(p, p.DisplayName()))];
        // Champions played (Rift and ARAM), most played first.
        var played = main.PlayerStats?.History is { Account.Puuid: { } puuid } history
            ? history.Matches.Select(m => m.Player(puuid)?.Champion ?? 0).Where(k => k > 0).GroupBy(k => k).OrderByDescending(g => g.Count()).Select(g => g.Key)
            : [];
        var byKey = main.Game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        Champions = [new(null, L.T("Any champion")), .. played.Where(byKey.ContainsKey).Select(k => new Choice<int?>(k, byKey[k].Name))];
        _kind = Kinds[0];
        _rankQueue = RankQueues[0];
        // A rank goal starts one division above the current one.
        var current = main.RiotHistory.Ranks.FirstOrDefault(r => r.Queue == "RANKED_SOLO_5x5");
        var next = current is null ? 12 : Math.Min(28, RankLadder.Step(current.Tier, current.Division) + 1);
        _tier = Tiers[Math.Min(7, next / 4)];
        _division = Divisions[next >= 28 ? 0 : next % 4];
        _stat = Stats[0];
        _habit = Habits[0];
        _queue = Queues[0];
        _role = Roles[0];
        _champion = Champions[0];
    }

    public IReadOnlyList<Choice<GoalKind>> Kinds { get; }
    public IReadOnlyList<Choice<string>> RankQueues { get; }
    public IReadOnlyList<Choice<string>> Tiers { get; }
    public IReadOnlyList<Choice<string>> Divisions { get; }
    public IReadOnlyList<Choice<GoalStat>> Stats { get; }
    public IReadOnlyList<Choice<HabitKind>> Habits { get; }
    public IReadOnlyList<Choice<int>> Queues { get; }
    public IReadOnlyList<Choice<Position?>> Roles { get; }
    public IReadOnlyList<Choice<int?>> Champions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRank), nameof(IsStat), nameof(IsWinRate), nameof(IsHabit), nameof(HasScope))]
    private Choice<GoalKind> _kind;

    [ObservableProperty] private Choice<string> _rankQueue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDivision))]
    private Choice<string> _tier;

    [ObservableProperty] private Choice<string> _division;
    [ObservableProperty] private DateTime? _by;
    [ObservableProperty] private Choice<GoalStat> _stat;
    [ObservableProperty] private decimal? _target = 7;
    [ObservableProperty] private decimal? _winRate = 55;
    [ObservableProperty] private decimal? _lastGames = 20;
    [ObservableProperty] private Choice<HabitKind> _habit;
    [ObservableProperty] private decimal? _limit = 5;
    [ObservableProperty] private Choice<int> _queue;
    [ObservableProperty] private Choice<Position?> _role;
    [ObservableProperty] private Choice<int?> _champion;

    public bool IsRank => Kind.Value == GoalKind.Rank;
    public bool IsStat => Kind.Value == GoalKind.Stat;
    public bool IsWinRate => Kind.Value == GoalKind.WinRate;
    public bool IsHabit => Kind.Value == GoalKind.Habit;
    public bool HasScope => IsStat || IsWinRate;
    public bool HasDivision => !RankLadder.IsApex(Tier.Value);

    /// <summary>A sensible target when the stat changes (7 CS a minute, 3 KDA, 5 deaths…).</summary>
    partial void OnStatChanged(Choice<GoalStat> value) => Target = value.Value switch
    {
        GoalStat.CsPerMinute => 7,
        GoalStat.Kda => 3,
        GoalStat.Deaths => 5,
        GoalStat.VisionPerMinute => 1,
        GoalStat.KillParticipation => 55,
        _ => 25,
    };

    private static bool IsPercent(GoalStat stat) => stat is GoalStat.KillParticipation or GoalStat.DamageShare;

    /// <summary>Percent stats are typed as percents (55) but stored as fractions (0.55).</summary>
    public bool StatIsPercent => IsPercent(Stat.Value);

    [RelayCommand]
    private void Save()
    {
        var account = _main.RiotAccount;
        if (account is null) return;
        var lastGames = (int)Math.Clamp(LastGames ?? 20, 3, 500);
        var goal = new Goal(Guid.NewGuid().ToString("N"), account.Puuid, Kind.Value, DateTimeOffset.UtcNow)
        {
            RankQueue = RankQueue.Value,
            Tier = Tier.Value,
            Division = HasDivision ? Division.Value : "I",
            By = By is { } by ? DateOnly.FromDateTime(by) : null,
            Stat = Stat.Value,
            Target = Kind.Value switch
            {
                GoalKind.Stat => (double)(Target ?? 0) / (IsPercent(Stat.Value) ? 100 : 1),
                GoalKind.WinRate => (double)(WinRate ?? 50) / 100,
                _ => 0,
            },
            LastGames = lastGames,
            Queue = Queue.Value,
            Champion = Champion.Value,
            Role = Role.Value,
            Habit = Habit.Value,
            Limit = (int)Math.Clamp(Limit ?? 5, 1, 50),
        };
        _main.AddGoal(goal);
        _close();
    }

    [RelayCommand]
    private void Cancel() => _close();
}
