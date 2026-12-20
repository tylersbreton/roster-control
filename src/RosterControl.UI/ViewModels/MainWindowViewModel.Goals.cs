using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Goals (the Rank page, and a card on Insights): reach a rank, a stat average, a win rate, or a playing habit. Kept on
/// the device per account (preferences "riot.goals"); measured from the games and the LP history each time they're
/// shown. A broken habit gets one notification a day.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string GoalsKey = "riot.goals";
    /// <summary>Per goal: the last day its habit nudge was sent.</summary>
    private const string HabitNudgedKey = "riot.goals.nudged";

    private List<Goal> StoredGoals() => _preferences.Get(GoalsKey, new List<Goal>());

    /// <summary>The account's goals, measured now.</summary>
    public IReadOnlyList<GoalViewModel> GoalViewModels()
    {
        if (RiotAccount is not { } account || _game is null) return [];
        var names = _game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Name);
        var snapshots = RankSnapshots;
        return StoredGoals().Where(g => g.Puuid == account.Puuid)
            .Select(g => new GoalViewModel(this, g, Goals.Progress(g, RiotHistory, snapshots, DateTimeOffset.UtcNow), key => names.GetValueOrDefault(key)))
            .ToList();
    }

    public void AddGoal(Goal goal)
    {
        var goals = StoredGoals();
        goals.Add(goal);
        _preferences.Set(GoalsKey, goals);
        GoalsChanged();
    }

    public void RemoveGoal(Goal goal)
    {
        var goals = StoredGoals();
        goals.RemoveAll(g => g.Id == goal.Id);
        _preferences.Set(GoalsKey, goals);
        GoalsChanged();
    }

    private void GoalsChanged()
    {
        Rank?.OnPlayerStatsChanged();
        Insights?.OnPlayerStatsChanged();
        // A goal overlay follows them.
        PublishOverlays();
    }

    /// <summary>After a refresh: a nudge (once a day) for each habit the newest games broke.</summary>
    private void CheckHabits(RiotAccount account)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.Now).ToString("O");
        var nudged = _preferences.Get(HabitNudgedKey, new Dictionary<string, string>());
        var changed = false;
        foreach (var goal in StoredGoals().Where(g => g.Puuid == account.Puuid && g.Kind == GoalKind.Habit))
        {
            if (!Goals.HabitBroken(goal, RiotHistory, now) || nudged.GetValueOrDefault(goal.Id) == today) continue;
            var progress = Goals.Progress(goal, RiotHistory, [], now);
            Notify(NotificationKind.Rank, L.T("Time for a break?"), goal.Habit == HabitKind.MaxGamesPerDay
                ? L.F("That's {0} games today; your goal is at most {1}.", (int)progress.Current, goal.Limit)
                : L.F("{0} losses in a row; your goal is to stop after {1}.", (int)progress.Current, goal.Limit));
            nudged[goal.Id] = today;
            changed = true;
        }
        if (changed) _preferences.Set(HabitNudgedKey, nudged);
    }

    /// <summary>Remove goals along with the account (Settings → Remove).</summary>
    private void ForgetGoals(string puuid) => _preferences.Set(GoalsKey, StoredGoals().Where(g => g.Puuid != puuid).ToList());
}

/// <summary>A goal and where it stands: a title, a line of progress, a bar, and a chart of the measure over time.</summary>
public sealed partial class GoalViewModel
{
    private readonly MainWindowViewModel _main;

    public GoalViewModel(MainWindowViewModel main, Goal goal, GoalProgress progress, Func<int, string?> championName)
    {
        _main = main;
        Goal = goal;
        Progress = progress;
        var scope = Scope(goal, championName);
        Title = goal.Kind switch
        {
            GoalKind.Rank => goal.By is { } by
                ? L.F("Reach {0} in {1} by {2}", MainWindowViewModel.RankName(goal.Tier, goal.Division), MainWindowViewModel.QueueName(goal.RankQueue), L.MonthDay(by.ToDateTime(TimeOnly.MinValue)))
                : L.F("Reach {0} in {1}", MainWindowViewModel.RankName(goal.Tier, goal.Division), MainWindowViewModel.QueueName(goal.RankQueue)),
            GoalKind.Stat => L.F("{0} {1} over my last {2} games{3}", Goals.LowerIsBetter(goal.Stat) ? L.T("At most") : L.T("At least"),
                StatValue(goal.Stat, goal.Target, withName: true), goal.LastGames, scope),
            GoalKind.WinRate => L.F("Win {0} of my last {1} games{2}", PlayerStatsFormat.Percent(goal.Target), goal.LastGames, scope),
            _ => goal.Habit == HabitKind.MaxGamesPerDay ? L.P("At most {0} game a day", "At most {0} games a day", goal.Limit)
                : L.P("Stop after {0} loss in a row", "Stop after {0} losses in a row", goal.Limit),
        };
        ProgressText = goal.Kind switch
        {
            GoalKind.Rank when progress.Reached => L.T("Reached!"),
            GoalKind.Rank when progress.Current == 0 => L.T("Unranked in this queue."),
            GoalKind.Rank => progress.GamesNeeded is { } n
                ? L.F("{0} LP to go · about {1} games at your recent win rate", (int)(progress.Target - progress.Current), n)
                : L.F("{0} LP to go · not climbing at your recent win rate", (int)(progress.Target - progress.Current)),
            GoalKind.Stat => progress.Games == 0 ? L.T("No games for this yet.")
                : L.F("Now {0} over {1}", StatValue(goal.Stat, progress.Current, withName: false), L.P("{0} game", "{0} games", progress.Games)),
            GoalKind.WinRate => progress.Games == 0 ? L.T("No games for this yet.")
                : L.F("Now {0} over {1}", PlayerStatsFormat.Percent(progress.Current), L.P("{0} game", "{0} games", progress.Games)),
            _ => progress.Reached ? L.F("Kept today ({0})", HabitNow(goal, progress)) : L.F("Over today ({0})", HabitNow(goal, progress)),
        };
        Percent = progress.Fraction * 100;
        StateBrush = Palette.Hex(progress.Reached ? Palette.Good : goal.Kind == GoalKind.Habit ? Palette.Bad : Palette.Gold);
        Points = progress.Points.Select(p => new TrendPoint(p.At.ToUnixTimeSeconds(), p.Value, L.MonthDay(p.At.ToLocalTime().DateTime) + " · " + Format(p.Value))).ToList();
        Baseline = goal.Kind is GoalKind.Rank or GoalKind.Stat or GoalKind.WinRate ? progress.Target : double.NaN;
        ValueFormat = Format;
        Bands = goal.Kind == GoalKind.Rank
            ? RankLadder.Steps().Select(s => new TrendBand(s.Value, s.Tier == "MASTER" ? MainWindowViewModel.TierName("MASTER") : MainWindowViewModel.RankName(s.Tier, s.Division))).ToList()
            : [];
    }

    /// <summary>Rank goals: the divisions as the chart's lines (as on the LP chart).</summary>
    public IReadOnlyList<TrendBand> Bands { get; }

    public Goal Goal { get; }
    public GoalProgress Progress { get; }
    public string Title { get; }
    public string ProgressText { get; }
    public double Percent { get; }
    /// <summary>For the ring: 0–1, and its middle ("70%").</summary>
    public double Fraction => Percent / 100;
    public string PercentText => Math.Round(Math.Clamp(Percent, 0, 100)).ToString(L.Culture) + "%";
    public IBrush StateBrush { get; }
    public bool Reached => Progress.Reached;
    public IReadOnlyList<TrendPoint> Points { get; }
    public bool HasChart => Points.Count > 1;
    /// <summary>The target as the chart's dividing line: above it is good (below it for "at most" stats).</summary>
    public double Baseline { get; }
    public Func<double, string> ValueFormat { get; }
    public Func<double, string> DateFormat { get; } = v => L.MonthDay(DateTimeOffset.FromUnixTimeSeconds((long)v).ToLocalTime().DateTime);

    private string Format(double v) => Goal.Kind switch
    {
        GoalKind.Rank => RankAt((int)Math.Round(v)),
        GoalKind.WinRate => PlayerStatsFormat.Percent(v),
        GoalKind.Stat => StatValue(Goal.Stat, v, withName: false),
        _ => v.ToString("0", L.Culture),
    };

    private static string RankAt(int ladder)
    {
        if (ladder >= RankLadder.ApexStart) return MainWindowViewModel.TierName("MASTER");
        var step = RankLadder.Steps().LastOrDefault(s => s.Value <= ladder);
        return step.Tier is null ? "" : MainWindowViewModel.RankName(step.Tier, step.Division);
    }

    private static string HabitNow(Goal goal, GoalProgress p) => goal.Habit == HabitKind.MaxGamesPerDay
        ? L.P("{0} game", "{0} games", (long)p.Current) : L.P("{0} loss in a row", "{0} losses in a row", (long)p.Current);

    private static string Scope(Goal goal, Func<int, string?> championName)
    {
        var parts = new List<string>();
        if (goal.Champion is { } c && championName(c) is { } name) parts.Add(name);
        if (goal.Role is { } r) parts.Add(r.DisplayName());
        if (goal.Queue != 0) parts.Add(goal.Queue switch
        {
            RiotQueues.RankedSolo => L.T("Ranked Solo/Duo"),
            RiotQueues.RankedFlex => L.T("Ranked Flex"),
            RiotQueues.NormalDraft => L.T("Normal draft"),
            _ => L.T("ARAM"),
        });
        return parts.Count == 0 ? "" : " (" + string.Join(", ", parts) + ")";
    }

    public static string StatName(GoalStat stat) => stat switch
    {
        GoalStat.CsPerMinute => L.T("CS a minute"),
        GoalStat.Kda => L.T("KDA"),
        GoalStat.Deaths => L.T("deaths a game"),
        GoalStat.VisionPerMinute => L.T("vision score a minute"),
        GoalStat.KillParticipation => L.T("kill participation"),
        _ => L.T("share of your team's damage"),
    };

    public static string StatValue(GoalStat stat, double value, bool withName)
    {
        var number = stat is GoalStat.KillParticipation or GoalStat.DamageShare ? PlayerStatsFormat.Percent(value) : value.ToString("0.0", L.Culture);
        return withName ? number + " " + StatName(stat) : number;
    }

    [RelayCommand]
    private void Remove() => _main.RemoveGoal(Goal);
}
