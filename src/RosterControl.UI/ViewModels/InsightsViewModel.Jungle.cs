using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Insights → Jungle (Summoner's Rift games played in the jungle, when the role filter allows them): from the timelines
/// on the device, jungle CS at 4 and 10 against the enemy jungler, your ganks and theirs, how yours went lane by lane,
/// and your team's share of the epic monsters; from the games' own figures, camps taken on their side and yours,
/// scuttles, buffs stolen and epic monsters taken on spawn. Says how many games it's from.
/// Also the death map (<see cref="RefreshDeathMap"/>): where you died, or got takedowns, over the games shown.
/// </summary>
public sealed partial class InsightsViewModel
{
    [ObservableProperty] private bool _showJungle;
    [ObservableProperty] private bool _hasJungle;
    [ObservableProperty] private string _jungleText = "";
    [ObservableProperty] private string _jungleCoverageText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _jungleTiles = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _gankBars = [];
    [ObservableProperty] private string _gankText = "";

    [ObservableProperty] private bool _showDeathMap;
    [ObservableProperty] private DeathMapViewModel? _deathMap;
    [ObservableProperty] private string _deathMapCoverageText = "";

    internal void RefreshJungle()
    {
        var main = Main;
        var role = Role;
        if (Queue == InsightsQueue.Aram || !HasGames || role is not (null or Position.Jungle) || main is null
            || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            ShowJungle = HasJungle = false;
            return;
        }
        var games = new List<(RiotMatch Match, int Me)>();
        foreach (var m in history.Matches)
        {
            if (!InQueue(Queue, m) || !MainWindowViewModel.HasLanes(m)) continue;
            for (var i = 0; i < m.Players.Count; i++)
                if (m.Players[i].Puuid == account.Puuid && m.Players[i].Role == Position.Jungle) { games.Add((m, i)); break; }
        }
        // Shown with the role filter on Jungle, or on All when the jungle is a role you play.
        ShowJungle = games.Count > 0 && (role == Position.Jungle || games.Count >= Few);
        if (!ShowJungle) return;
        var ids = games.Select(g => g.Match.Id).ToHashSet();
        var reports = main.LaneReports.Where(r => ids.Contains(r.Match.Id) && r.Jungle is not null).Select(r => r.Jungle!).ToList();
        var trends = new JungleTrends(games, reports);
        JungleCoverageText = L.F("From {0}, {1} of them with timelines.", L.P("{0} jungle game", "{0} jungle games", trends.Games), trends.Reports)
            + (trends.StatGames < trends.Games ? " " + L.T("Camps, scuttles and steals are from the games fetched since they were added.") : "");
        HasJungle = trends.Games >= Few;
        if (!HasJungle)
        {
            JungleText = L.T("Play a few more games for this to say something.");
            JungleTiles = [];
            GankBars = [];
            return;
        }

        static IBrush Lead(double v) => Palette.Hex(double.IsNaN(v) ? Palette.Muted : v > 0 ? Palette.Good : v < 0 ? Palette.Bad : Palette.Muted);
        static IBrush Share(double v) => Palette.Hex(double.IsNaN(v) ? Palette.Muted : v >= 0.55 ? Palette.Good : v <= 0.45 ? Palette.Bad : Palette.Gold);
        static IBrush Plain() => Palette.Hex(Palette.Muted);
        string AGame(double v, string format = "0.0") => double.IsNaN(v) ? "–" : L.F("{0} a game", v.ToString(format, L.Culture));
        var tiles = new List<InsightTileViewModel>();
        if (trends.Reports > 0)
        {
            tiles.Add(new(L.F("Jungle CS at {0}", JungleReport.FirstClearMinute), Signed(trends.ClearLead, "0.0"), L.T("against the enemy jungler, on average (your first clear)"), Lead(trends.ClearLead)));
            tiles.Add(new(L.F("Jungle CS at {0}", 10), Signed(trends.CsLeadAt10, "0.0"), L.T("against the enemy jungler, on average"), Lead(trends.CsLeadAt10)));
            tiles.Add(new(L.T("Ganks"), AGame(trends.GanksPerGame), L.F("before 14:00 · {0} with a takedown and no death", Pct(trends.GanksPaid)), Share(trends.GanksPaid)));
            tiles.Add(new(L.T("Enemy jungler's ganks"), AGame(trends.TheirGanksPerGame), L.T("before 14:00"), Plain()));
            void Epic(string label, (double Ours, double You, int Taken) share)
            {
                if (share.Taken == 0) return;
                tiles.Add(new(label, Pct(share.Ours), L.F("your team's share of {0} · you there for {1} of yours", share.Taken, Pct(share.You)), Share(share.Ours)));
            }
            Epic(L.T("Dragons"), trends.Dragons);
            Epic(L.T("Void Grubs"), trends.Grubs);
            Epic(L.T("Rift Herald"), trends.Heralds);
            Epic(L.T("Baron Nashor"), trends.Barons);
        }
        if (trends.StatGames > 0)
        {
            tiles.Add(new(L.T("Camps on their side"), AGame(trends.EnemyCamps), double.IsNaN(trends.CampsLost) ? L.T("camps taken")
                : L.F("they took {0} a game on yours", trends.CampsLost.ToString("0.0", L.Culture)), Lead(trends.EnemyCamps - (double.IsNaN(trends.CampsLost) ? trends.EnemyCamps : trends.CampsLost))));
            tiles.Add(new(L.T("Scuttle crabs"), AGame(trends.Scuttles), L.T("taken"), Plain()));
            tiles.Add(new(L.T("Buffs stolen"), AGame(trends.BuffsStolen, "0.00"), L.T("from the enemy jungle"), Plain()));
            tiles.Add(new(L.T("On spawn"), AGame(trends.EpicOnSpawn, "0.00"), L.T("epic monsters taken within 30 s of spawning"), Plain()));
        }
        JungleTiles = tiles;
        JungleText = double.IsNaN(trends.GanksPerGame) ? L.T("Your jungle games' timelines are on the way.")
            : L.F("{0} ganks a game before 14:00, {1} with a takedown and no death; the enemy jungler: {2}.",
                trends.GanksPerGame.ToString("0.0", L.Culture), Pct(trends.GanksPaid),
                double.IsNaN(trends.TheirGanksPerGame) ? "–" : trends.TheirGanksPerGame.ToString("0.0", L.Culture));

        // Ganks by lane: how many, coloured by how often they paid.
        GankBars = trends.ByLane.Select(l => new BarItem(GameTimelineViewModel.LaneText(l.Lane), l.Ganks, l.Ganks.ToString(L.Culture),
            GameTimelineViewModel.LaneText(l.Lane) + " · " + L.P("{0} gank", "{0} ganks", l.Ganks) + " · " + L.F("{0} with a takedown and no death", Pct(l.PaidShare)),
            Hex(l.PaidShare), l.Ganks < Few)).ToList();
        var busiest = trends.ByLane.MaxBy(l => l.Ganks);
        GankText = busiest is not { Ganks: > 0 } ? L.T("No ganks in these games.")
            : L.F("You gank {0} most; {1} of those paid off.", GameTimelineViewModel.LaneText(busiest.Lane).ToLower(L.Culture), Pct(busiest.PaidShare));
    }

    /// <summary>The death map over the games shown (queue and role filters): Summoner's Rift, or the Howling Abyss for ARAM.</summary>
    internal void RefreshDeathMap()
    {
        var main = Main;
        if (!HasGames || main is null || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            ShowDeathMap = false;
            DeathMap = null;
            return;
        }
        var role = Queue == InsightsQueue.Aram ? null : Role;
        var games = history.Matches.Where(m => !m.Remake && InQueue(Queue, m) && (role is null || m.Player(account.Puuid)?.Role == role)).ToDictionary(m => m.Id);
        var aram = Queue == InsightsQueue.Aram;
        var marks = aram
            ? main.AramReports.Values.Where(r => games.ContainsKey(r.Match.Id) && r.Marks is { HasPlaces: true }).Select(r => r.Marks!).ToList()
            : main.LaneReports.Where(r => games.ContainsKey(r.Match.Id) && r.Marks.HasPlaces).Select(r => r.Marks).ToList();
        ShowDeathMap = games.Count > 0;
        DeathMapCoverageText = L.F("From {0} of {1} with places (timelines on the device).", marks.Count, L.P("{0} game", "{0} games", games.Count));
        if (marks.Count == 0)
        {
            DeathMap = null;
            return;
        }
        var game = _shell.Game;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Name);
        string Detail(MapMark m)
        {
            var match = games[m.MatchId];
            var name = match.Player(account.Puuid) is { } me ? byKey.GetValueOrDefault(me.Champion) ?? "" : "";
            return $"{name} · {L.MonthDay(match.StartedAt.ToLocalTime().DateTime)} · {GameTimelineViewModel.Clock(m.T)}";
        }
        var showTakedowns = DeathMap?.ShowTakedowns ?? false;
        DeathMap = new DeathMapViewModel(game.Version, aram ? 12 : 11, marks.SelectMany(m => m.Deaths).ToList(), marks.SelectMany(m => m.Takedowns).ToList(), Detail)
        {
            ShowTakedowns = showTakedowns,
        };
    }
}
