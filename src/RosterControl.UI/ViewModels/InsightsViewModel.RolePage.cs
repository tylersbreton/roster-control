using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>Which lead the Roles page's lead curves follow.</summary>
public enum LeadStat
{
    Gold,
    Cs,
    Xp,
}

/// <summary>
/// The Roles page's own parts: every role side by side (the picked one marked), the lead over the lane opponent minute
/// by minute in wins and in losses (from the timelines on the device), and each of the role's champions' gold lead at 15.
/// </summary>
public partial class InsightsViewModel
{
    [ObservableProperty] private IReadOnlyList<RoleCompareRowViewModel> _roleRows = [];
    [ObservableProperty] private string _roleCompareText = "";
    [ObservableProperty] private bool _hasLeadCurves;
    [ObservableProperty] private IReadOnlyList<TrendPoint> _leadWinPoints = [];
    [ObservableProperty] private IReadOnlyList<TrendPoint> _leadLossPoints = [];
    [ObservableProperty] private string _leadText = "";
    [ObservableProperty] private string _leadTitle = "";
    [ObservableProperty] private string _leadCoverageText = "";
    [ObservableProperty] private double _leadMinSpan = 500;
    [ObservableProperty] private Func<double, string> _leadFormat = v => Signed(v, "N0");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LeadByGold), nameof(LeadByCs), nameof(LeadByXp))]
    private LeadStat _leadStat;

    public bool LeadByGold => LeadStat == LeadStat.Gold;
    public bool LeadByCs => LeadStat == LeadStat.Cs;
    public bool LeadByXp => LeadStat == LeadStat.Xp;
    /// <summary>A support's CS says little: no CS chip.</summary>
    public bool ShowLeadCs => Role != Position.Support;
    public bool HasRoleRows => RoleRows.Count > 0;

    /// <summary>Your games in the queue split by role, as one bar.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRoleMix))] private IReadOnlyList<BarSegment> _roleMix = [];

    /// <summary>Only worth a bar with two roles or more.</summary>
    public bool HasRoleMix => RoleMix.Count > 1;
    public Func<double, string> MinuteFormat { get; } = m => L.F("{0}m", Math.Round(m).ToString(L.Culture));

    partial void OnLeadStatChanged(LeadStat value) => RefreshLeadCurves();

    [RelayCommand]
    private void SetLeadStat(LeadStat stat) => LeadStat = stat;

    /// <summary>The Roles page's parts that need the timelines (with Early game) and the ones that don't.</summary>
    private void RefreshRolePage()
    {
        if (!IsRolesPage) return;
        OnPropertyChanged(nameof(ShowLeadCs));
        if (Role == Position.Support && LeadStat == LeadStat.Cs) LeadStat = LeadStat.Gold;
        RefreshRoleCompare();
        RefreshLeadCurves();
        RefreshPoolLeads();
    }

    /// <summary>Every Summoner's Rift role you've played in the queue: games, win rate, KDA, gold a minute, damage share.</summary>
    private void RefreshRoleCompare()
    {
        if (IsAramPicked || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            RoleRows = [];
            OnPropertyChanged(nameof(HasRoleRows));
            return;
        }
        var games = history.Matches.Where(m => !m.Remake && InQueue(Queue, m)).Select(m => (Match: m, Me: m.Player(account.Puuid)))
            .Where(g => g.Me?.Role is not null).Select(g => (g.Match, g.Me!)).ToList();
        var rows = new List<RoleCompareRowViewModel>();
        var mix = new List<BarSegment>();
        foreach (var position in PositionInfo.All)
        {
            var mine = games.Where(g => g.Item2.Role == position).ToList();
            if (mine.Count == 0) continue;
            var rate = StatTrends.Of(TrendStat.WinRate, mine);
            rows.Add(new RoleCompareRowViewModel(position.DisplayName(), AssetUrls.PositionIcon(position), mine.Count,
                PlayerStatsFormat.Record(mine.Count(g => g.Item2.Win), mine.Count(g => !g.Item2.Win)), Pct(rate), Palette.Hex(Hex(rate)),
                StatTrends.Of(TrendStat.Kda, mine).ToString("0.0", L.Culture),
                StatTrends.Of(TrendStat.GoldPerMinute, mine).ToString("N0", L.Culture),
                StatTrends.Of(TrendStat.DamageShare, mine) is var share && double.IsFinite(share) ? share.ToString("P0", L.Culture) : "–",
                position == Role, mine.Count < Few, rate) { RoleBrush = Palette.Hex(Palette.RoleHex(position)) });
            // Each role keeps its colour wherever it shows: the one its filter chip takes.
            mix.Add(new BarSegment(position.DisplayName(), mine.Count, PositionInfo.All.ToList().IndexOf(position), L.P("{0} game", "{0} games", mine.Count),
                Palette.RoleHex(position)));
        }
        RoleRows = rows;
        RoleMix = mix;
        OnPropertyChanged(nameof(HasRoleRows));
        var solid = rows.Where(r => !r.Weak).ToList();
        var picked = rows.FirstOrDefault(r => r.IsPicked);
        RoleCompareText = picked is null ? L.T("No games in this role yet.")
            : solid.Count < 2 ? L.F("{0}: {1} in {2}.", picked.Name, picked.WinRateText, L.P("{0} game", "{0} games", picked.Games))
            : solid.MaxBy(r => r.Games)!.IsPicked
                ? L.F("{0} is your most played role: {1} in {2}.", picked.Name, picked.WinRateText, L.P("{0} game", "{0} games", picked.Games))
                : L.F("{0}: {1} in {2}; your most played, {3}: {4}.", picked.Name, picked.WinRateText, L.P("{0} game", "{0} games", picked.Games),
                    solid.MaxBy(r => r.Games)!.Name, solid.MaxBy(r => r.Games)!.WinRateText);
    }

    /// <summary>The lead over the lane opponent minute by minute, in the role's wins and in its losses.</summary>
    private void RefreshLeadCurves()
    {
        var main = Main;
        if (!IsRolesPage || IsAramPicked || main is null || Role is not { } role || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            HasLeadCurves = false;
            return;
        }
        var ids = history.Matches.Where(m => InQueue(Queue, m) && MainWindowViewModel.HasLanes(m) && m.Player(account.Puuid)?.Role == role).Select(m => m.Id).ToHashSet();
        var reports = main.LaneReports.Where(r => ids.Contains(r.Match.Id) && r.Opponent >= 0).ToList();
        IReadOnlyList<(int T, int Lead)> Series(LaneReport r) => LeadStat switch
        {
            LeadStat.Cs when r.Jungle is { } jungle => jungle.JungleCsLead,
            LeadStat.Cs => r.CsLead,
            LeadStat.Xp => r.XpLead,
            _ => r.GoldLead,
        };
        var curves = LeadCurves.Average(reports.Select(r => (r.Match.Players[r.Me].Win, Series(r))));
        LeadCoverageText = L.F("From {0} with an opponent in the lane and a timeline.", L.P("{0} game", "{0} games", reports.Count));
        HasLeadCurves = curves.Count > 1;
        var format = LeadStat == LeadStat.Cs ? "0.0" : "N0";
        LeadFormat = v => Signed(v, LeadStat == LeadStat.Cs ? "0" : "N0");
        LeadMinSpan = LeadStat == LeadStat.Cs ? 10 : 500;
        LeadTitle = LeadStat switch
        {
            LeadStat.Cs when role == Position.Jungle => L.T("Jungle CS lead over the enemy jungler"),
            LeadStat.Cs => L.T("CS lead over your lane opponent"),
            LeadStat.Xp => L.T("XP lead over your lane opponent"),
            _ => L.T("Gold lead over your lane opponent"),
        };
        string Detail(LeadMinute m) => L.F("{0} min · wins {1} · losses {2}", m.Minute.ToString(L.Culture),
            double.IsNaN(m.Wins) ? "–" : Signed(m.Wins, format), double.IsNaN(m.Losses) ? "–" : Signed(m.Losses, format));
        LeadWinPoints = curves.Where(m => !double.IsNaN(m.Wins)).Select(m => new TrendPoint(m.Minute, m.Wins, Detail(m))).ToList();
        LeadLossPoints = curves.Where(m => !double.IsNaN(m.Losses)).Select(m => new TrendPoint(m.Minute, m.Losses, Detail(m))).ToList();
        var at15 = curves.FirstOrDefault(m => m.Minute == 15);
        LeadText = !HasLeadCurves ? (main.TimelinesPending > 0 ? L.T("Fetching your games' timelines…") : L.T("Play a few more games for this to say something."))
            : at15 is { } m15 && !double.IsNaN(m15.Wins) && !double.IsNaN(m15.Losses)
                ? L.F("At 15 minutes: {0} in your wins, {1} in your losses.", Signed(m15.Wins, format), Signed(m15.Losses, format))
                : L.T("Wins and losses, minute by minute.");
    }

    /// <summary>Each champion's gold lead at 15 in the role, beside its record.</summary>
    private void RefreshPoolLeads()
    {
        var main = Main;
        if (main is null || IsAramPicked || Role is not { } role || _shell.PlayerStats?.History is not { Account: { } account } history) return;
        var ids = history.Matches.Where(m => InQueue(Queue, m) && MainWindowViewModel.HasLanes(m) && m.Player(account.Puuid)?.Role == role).Select(m => m.Id).ToHashSet();
        var trends = new LaneTrends(main.LaneReports.Where(r => ids.Contains(r.Match.Id)).ToList());
        var byChampion = trends.Champions.ToDictionary(c => c.Champion);
        foreach (var c in Champions)
            if (byChampion.GetValueOrDefault(c.Champion.Key) is { } lane && !double.IsNaN(lane.GoldLeadAt15))
            {
                c.LeadText = L.F("{0} gold at 15", Signed(lane.GoldLeadAt15, "N0"));
                c.LeadBrush = Palette.Hex(lane.GoldLeadAt15 > 0 ? Palette.Good : lane.GoldLeadAt15 < 0 ? Palette.Bad : Palette.Muted);
            }
            else c.LeadText = "";
    }
}

/// <summary>A role beside the others: games, record, win rate, KDA, gold a minute, damage share; the picked one marked.</summary>
public sealed record RoleCompareRowViewModel(string Name, string IconUrl, int Games, string RecordText, string WinRateText, IBrush WinRateBrush,
    string KdaText, string GoldText, string DamageText, bool IsPicked, bool Weak, double WinRate = double.NaN)
{
    public double RowOpacity => Weak ? 0.6 : 1;

    /// <summary>The role's colour, as on its filter chip and in the role mix.</summary>
    public IBrush? RoleBrush { get; init; }
}
