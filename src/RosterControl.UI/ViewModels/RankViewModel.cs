using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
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
        if (main is null || !HasAccount)
        {
            IsRanked = HasChart = false;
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
            ? L.F("Recorded since {0}. Riot only gives your current rank, so the app saves it each time it checks.", L.MonthDay(snapshots[0].At.ToLocalTime().DateTime))
            : "";
        DateFormat = snapshots.Count > 1 && snapshots[^1].At - snapshots[0].At < TimeSpan.FromDays(2) ? Time : Day;
        Points = snapshots.Select(s => new TrendPoint(s.At.ToUnixTimeSeconds(), s.Ladder,
            L.F("{0} · {1}", L.MonthDay(s.At.ToLocalTime().DateTime), MainWindowViewModel.RankText(s.Tier, s.Division, s.Lp)))).ToList();
        Bands = RankLadder.Steps().Select(s => new TrendBand(s.Value, s.Tier == "MASTER" ? MainWindowViewModel.TierName("MASTER") : MainWindowViewModel.RankName(s.Tier, s.Division))).ToList();

        // The changes, newest first, each with its LP difference from the one before.
        for (var i = snapshots.Count - 1; i >= 0; i--)
        {
            var s = snapshots[i];
            var change = i > 0 ? s.Ladder - snapshots[i - 1].Ladder : (int?)null;
            Entries.Add(new RankEntryViewModel(
                L.MonthDay(s.At.ToLocalTime().DateTime) + " " + s.At.ToLocalTime().ToString("t", L.Culture),
                MainWindowViewModel.RankText(s.Tier, s.Division, s.Lp),
                change is { } c ? (c > 0 ? "+" : c < 0 ? "−" : "±") + Math.Abs(c).ToString(L.Culture) + " LP" : "",
                Palette.Hex(change is > 0 ? Palette.Good : change is < 0 ? Palette.Bad : Palette.Muted),
                PlayerStatsFormat.Record(s.Wins, s.Losses)));
        }
    }
}

public sealed partial class RankQueueChoice(string queue, string label) : ObservableObject
{
    public string Queue { get; } = queue;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>One change in the LP history.</summary>
public sealed record RankEntryViewModel(string WhenText, string RankText, string ChangeText, IBrush ChangeBrush, string RecordText)
{
    public bool HasChange => ChangeText.Length > 0;
}
