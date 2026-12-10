using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Insights → Support (Summoner's Rift games played as support, when the role filter allows them): the games' own
/// figures (vision, control wards, kill participation, healing and shielding, allies saved, the quest in time) and, from
/// the timelines on the device, the quest race, the bottom lane's gold at 15, roams, deaths caught out and dragon setup;
/// and the ADCs played with. Says how many games it's from.
/// </summary>
public sealed partial class InsightsViewModel
{
    [ObservableProperty] private bool _showSupport;
    [ObservableProperty] private bool _hasSupport;
    [ObservableProperty] private string _supportText = "";
    [ObservableProperty] private string _supportCoverageText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _supportTiles = [];
    public ObservableCollection<InsightLaneChampionViewModel> SupportPartners { get; } = [];
    public bool HasSupportPartners => SupportPartners.Count > 0;

    internal void RefreshSupport()
    {
        SupportPartners.Clear();
        OnPropertyChanged(nameof(HasSupportPartners));
        var main = Main;
        var role = Role;
        if (Queue == InsightsQueue.Aram || !HasGames || role is not (null or Position.Support) || main is null
            || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            ShowSupport = HasSupport = false;
            return;
        }
        var games = new List<(RiotMatch Match, int Me)>();
        foreach (var m in history.Matches)
        {
            if (!InQueue(Queue, m) || !MainWindowViewModel.HasLanes(m)) continue;
            for (var i = 0; i < m.Players.Count; i++)
                if (m.Players[i].Puuid == account.Puuid && m.Players[i].Role == Position.Support) { games.Add((m, i)); break; }
        }
        // Shown with the role filter on Support, or on All when support is a role you play.
        ShowSupport = games.Count > 0 && (role == Position.Support || games.Count >= Few);
        if (!ShowSupport) return;
        var ids = games.Select(g => g.Match.Id).ToHashSet();
        var reports = main.LaneReports.Where(r => ids.Contains(r.Match.Id) && r.Support is not null).Select(r => r.Support!).ToList();
        var trends = new SupportTrends(games, reports);
        SupportCoverageText = L.F("From {0}, {1} of them with timelines.", L.P("{0} support game", "{0} support games", trends.Games), trends.Reports)
            + (trends.PlacedGames < trends.Reports ? " " + L.T("Roams, deaths caught out and dragon setup need the newer timelines, which are on the way.") : "");
        HasSupport = trends.Games >= Few;
        if (!HasSupport)
        {
            SupportText = L.T("Play a few more games for this to say something.");
            SupportTiles = [];
            return;
        }

        static IBrush Lead(double v) => Palette.Hex(double.IsNaN(v) ? Palette.Muted : v > 0 ? Palette.Good : v < 0 ? Palette.Bad : Palette.Muted);
        static IBrush Share(double v) => Palette.Hex(double.IsNaN(v) ? Palette.Muted : v >= 0.55 ? Palette.Good : v <= 0.45 ? Palette.Bad : Palette.Gold);
        static IBrush Plain() => Palette.Hex(Palette.Muted);
        string AGame(double v, string format = "0.0") => double.IsNaN(v) ? "–" : L.F("{0} a game", v.ToString(format, L.Culture));
        string Of(int games) => L.P("in {0} game", "in {0} games", games);
        var tiles = new List<InsightTileViewModel>
        {
            new(L.T("Vision a minute"), double.IsNaN(trends.VisionPerMinute) ? "–" : trends.VisionPerMinute.ToString("0.00", L.Culture),
                L.T("vision score, on average"), Plain()),
            new(L.T("Vision score"), Signed(trends.VisionLead, "0"), L.T("against the enemy support, on average"), Lead(trends.VisionLead)),
            new(L.T("Control wards"), AGame(trends.ControlWards), L.T("bought"), Palette.Hex(trends.ControlWards < 1 ? Palette.Bad : Palette.Muted)),
            new(L.T("Kill participation"), Pct(trends.KillParticipation), L.T("on average"), Share(trends.KillParticipation)),
            new(L.T("Healing and shielding"), AGame(trends.HealShield, "N0"), L.T("on allies"), Plain()),
            new(L.T("Allies saved"), AGame(trends.Saves), L.T("from death"), Plain()),
            new(L.T("Quest in time"), Pct(trends.QuestInTime), L.T("support quest done in time (Riot's measure)"), Share(trends.QuestInTime)),
        };
        if (trends.Reports > 0)
        {
            tiles.Add(new(L.T("Support quest"), double.IsNaN(trends.QuestDone) ? "–" : GameTimelineViewModel.Clock((int)Math.Round(trends.QuestDone)),
                trends.QuestRaces > 0 ? L.F("done first {0} {1}", Pct(trends.QuestFirst), Of(trends.QuestRaces)) : L.T("done, on average"), Share(trends.QuestFirst)));
            tiles.Add(new(L.F("Bottom lane gold at {0}", 15), Signed(trends.PairGoldAt15, "N0"),
                trends.PairGames > 0 ? L.F("you and your ADC · ahead {0} {1}", Pct(trends.PairAheadAt15), Of(trends.PairGames)) : L.T("you and your ADC"), Lead(trends.PairGoldAt15)));
        }
        if (trends.PlacedGames > 0)
        {
            tiles.Add(new(L.T("Roams"), AGame(trends.RoamsPerGame), double.IsNaN(trends.RoamsPaid) ? L.T("before 14:00")
                : L.F("before 14:00 · {0} with a takedown or an objective", Pct(trends.RoamsPaid)), Share(trends.RoamsPaid)));
            tiles.Add(new(L.T("Caught out"), AGame(trends.CaughtPerGame), L.T("deaths in the river or their jungle, no fight around"),
                Palette.Hex(trends.CaughtPerGame >= 1 ? Palette.Bad : Palette.Muted)));
            if (trends.Dragons > 0)
                tiles.Add(new(L.T("Dragon setup"), Pct(trends.DragonsWithWards), L.F("of {0} with your ward in the 90 s before", L.P("{0} dragon", "{0} dragons", trends.Dragons)),
                    Share(trends.DragonsWithWards)));
        }
        SupportTiles = tiles;
        SupportText = double.IsNaN(trends.VisionLead) ? L.F("{0} vision score a minute on average.", trends.VisionPerMinute.ToString("0.00", L.Culture))
            : trends.VisionLead >= 0 ? L.F("You out-vision the enemy support by {0} on average.", trends.VisionLead.ToString("0", L.Culture))
            : L.F("The enemy support out-visions you by {0} on average.", (-trends.VisionLead).ToString("0", L.Culture));

        var game = _shell.Game;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var p in trends.Partners.Take(8))
            if (byKey.GetValueOrDefault(p.Champion) is { } info)
                SupportPartners.Add(new InsightLaneChampionViewModel(info.Name, AssetUrls.ChampionSquare(game.Version, info.ImageFile), L.P("{0} game", "{0} games", p.Games),
                    L.T("Win rate"), Pct(p.WinRate), L.F("Gold at {0}", 15), Signed(p.GoldLeadAt15, "N0"), Lead(p.GoldLeadAt15)));
        OnPropertyChanged(nameof(HasSupportPartners));
    }
}
