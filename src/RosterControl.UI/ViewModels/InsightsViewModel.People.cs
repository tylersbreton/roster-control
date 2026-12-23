using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Matchups page's people and champions beyond the lane: the Nemesis list (enemy champions in any role you lose to
/// most, and how they beat you), duo partners (the champions beside you in the partner role, best and hardest), and the
/// players you met on the other team more than once (Played against).
/// </summary>
public partial class InsightsViewModel
{
    /// <summary>Under this many games a row is drawn faded.</summary>
    internal const int Solid = 5;

    public ObservableCollection<InsightNemesisViewModel> Nemeses { get; } = [];
    public bool HasNemeses => Nemeses.Count > 0;
    [ObservableProperty] private string _nemesisText = "";

    public ObservableCollection<InsightOpponentViewModel> BestPartners { get; } = [];
    public ObservableCollection<InsightOpponentViewModel> HardestPartners { get; } = [];
    public bool HasPartners => BestPartners.Count + HardestPartners.Count > 0;
    [ObservableProperty] private string _partnersTitle = "";
    [ObservableProperty] private string _partnersText = "";

    public ObservableCollection<InsightTeammateViewModel> Rivals { get; } = [];
    public bool HasRivals => Rivals.Count > 0;
    [ObservableProperty] private string _rivalsText = "";

    private void ClearPeople()
    {
        Nemeses.Clear();
        BestPartners.Clear();
        HardestPartners.Clear();
        Rivals.Clear();
        NemesisText = PartnersText = PartnersTitle = RivalsText = "";
        OnPropertyChanged(nameof(HasNemeses));
        OnPropertyChanged(nameof(HasPartners));
        OnPropertyChanged(nameof(HasRivals));
    }

    private void RefreshPeople(MainWindowViewModel main, PlayerInsights insights, IReadOnlyDictionary<int, ChampionInfo> byKey, GameDataSnapshot game)
    {
        ClearPeople();
        if (!IsMatchupsPage) return;
        string Icon(ChampionInfo c) => AssetUrls.ChampionSquare(game.Version, c.ImageFile);

        // Nemesis: the enemy champions you lose to most, any role, two games or more.
        var killers = main.LaneReports.GroupBy(r => r.Match.Id).ToDictionary(g => g.Key, g => g.First().KilledBy);
        foreach (var n in insights.Nemeses(id => killers.GetValueOrDefault(id)).Where(n => n.WinRate < 0.5).Take(8))
            if (byKey.GetValueOrDefault(n.Champion) is { } info) Nemeses.Add(new InsightNemesisViewModel(_shell, info, Icon(info), n));
        OnPropertyChanged(nameof(HasNemeses));
        NemesisText = Nemeses.Count == 0 ? L.T("No enemy champion has beaten you in most of two or more games.")
            : L.F("Your nemesis: {0}, {1} against it.", Nemeses[0].Name, Nemeses[0].RecordText);

        // Duo partners: the role beside yours (the picked one, or the one you play most).
        var mine = Queue == InsightsQueue.Aram ? null : Role ?? insights.Games.Where(g => g.Me.Role is not null).GroupBy(g => g.Me.Role).MaxBy(g => g.Count())?.Key;
        if (PlayerInsights.PartnerRole(mine) is { } partnerRole && mine is { } myRole)
        {
            var partners = insights.Partners(partnerRole).Where(p => p.Games >= 2).ToList();
            InsightOpponentViewModel Row(Bucket<int> b, ChampionInfo info) => new(_shell, info, Icon(info), b, null);
            foreach (var p in partners.Where(p => p.WinRate > 0.5).OrderByDescending(p => p.WinRate).ThenByDescending(p => p.Games).Take(5))
                if (byKey.GetValueOrDefault(p.Key) is { } info) BestPartners.Add(Row(p, info));
            foreach (var p in partners.Where(p => p.WinRate < 0.5).OrderBy(p => p.WinRate).ThenByDescending(p => p.Games).Take(5))
                if (byKey.GetValueOrDefault(p.Key) is { } info) HardestPartners.Add(Row(p, info));
            PartnersTitle = L.F("When you play {0}, by your teammate's champion in {1}", myRole.DisplayName(), partnerRole.DisplayName());
            PartnersText = BestPartners.Count > 0 ? L.F("Best beside you: {0} ({1}).", BestPartners[0].Name, BestPartners[0].RecordText)
                : HardestPartners.Count > 0 ? L.F("Hardest beside you: {0} ({1}).", HardestPartners[0].Name, HardestPartners[0].RecordText)
                : L.T("Play a few more games for this to say something.");
        }
        OnPropertyChanged(nameof(HasPartners));

        // Played against: players on the other team in two or more of these games.
        foreach (var r in insights.Rivals().Take(10))
            Rivals.Add(new InsightTeammateViewModel(main, r,
                r.Champions.Select(k => byKey.GetValueOrDefault(k)).OfType<ChampionInfo>().Select(c => new GameIconViewModel(Icon(c), c.Name)).ToList(), against: true));
        OnPropertyChanged(nameof(HasRivals));
        RivalsText = Rivals.Count == 0 ? L.T("Nobody was on the other team in two or more of these games.")
            : L.F("You've met {0} most: {1} against them.", Rivals[0].RiotId, Rivals[0].RecordText);
    }

    /// <summary>"Mostly support · KDA 3.2 · 24% of their team's damage": a player's own numbers in your games.</summary>
    internal static string PersonStats(Position? role, double kda, double share)
    {
        var parts = new List<string>();
        if (role is { } r) parts.Add(L.F("Mostly {0}", r.DisplayName()));
        if (double.IsFinite(kda)) parts.Add(L.F("KDA {0}", kda.ToString("0.0", L.Culture)));
        if (double.IsFinite(share)) parts.Add(L.F("{0} of their team's damage", PlayerStatsFormat.Percent(share)));
        return string.Join(" · ", parts);
    }
}

/// <summary>An enemy champion you lose to: your record against it and how it beat you; click opens its page.</summary>
public sealed partial class InsightNemesisViewModel(IShell shell, ChampionInfo champion, string iconUrl, Nemesis nemesis)
{
    public string Name => champion.Name;
    public string IconUrl { get; } = iconUrl;
    public string RecordText { get; } = PlayerStatsFormat.Record(nemesis.Wins, nemesis.Losses);
    public string WinRateText { get; } = PlayerStatsFormat.Percent(nemesis.WinRate);
    public double WinRate { get; } = nemesis.WinRate;
    public int Games { get; } = nemesis.Games;
    public IBrush WinRateBrush { get; } = PlayerStatsFormat.Brush(nemesis.WinRate);
    /// <summary>Under five games: drawn faded.</summary>
    public double RowOpacity { get; } = nemesis.Games < InsightsViewModel.Solid ? 0.55 : 1;

    public string DetailText { get; } = Detail(nemesis);

    private static string Detail(Nemesis n)
    {
        var parts = new List<string>();
        if (n.Role is { } r) parts.Add(L.F("Mostly {0}", r.DisplayName()));
        if (double.IsFinite(n.KillsOnYou))
            parts.Add(n.TimelineGames < n.Games
                ? L.F("killed you {0} a game (in {1} with a timeline)", n.KillsOnYou.ToString("0.0", L.Culture), n.TimelineGames)
                : L.F("killed you {0} a game", n.KillsOnYou.ToString("0.0", L.Culture)));
        if (double.IsFinite(n.DamageShare)) parts.Add(L.F("{0} of their team's damage", PlayerStatsFormat.Percent(n.DamageShare)));
        parts.Add(L.F("KDA {0}", n.Kda.ToString("0.0", L.Culture)));
        return string.Join(" · ", parts);
    }

    [RelayCommand]
    private void Open() => shell.OpenChampion(champion.Id, ChampionTab.Matchups);
}
