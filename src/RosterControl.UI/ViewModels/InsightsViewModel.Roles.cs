using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Insights → Top, Mid and ADC (Summoner's Rift games in each role, when the role filter allows them), each like the
/// Jungle card: a takeaway, tiles, a bar chart, and how many games it's from.
/// Top: the lane duel before 14:00 (kills on your opponent and theirs on you, who helped), solo kills, turret plates and
/// your lane's first tower. Mid: the same duel and plates, roams and what they cost, your part in your jungler's epic
/// monsters and fights, your share of the team's damage. ADC: the bottom lane pair at 15, the first item against the enemy
/// ADC's, gold on hand at trips to the shop, your share of the team's damage, and how deaths after 14:00 came about.
/// </summary>
public sealed partial class InsightsViewModel
{
    [ObservableProperty] private bool _showTop;
    [ObservableProperty] private bool _hasTop;
    [ObservableProperty] private string _topText = "";
    [ObservableProperty] private string _topCoverageText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _topTiles = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _topDuelBars = [];

    [ObservableProperty] private bool _showMid;
    [ObservableProperty] private bool _hasMid;
    [ObservableProperty] private string _midText = "";
    [ObservableProperty] private string _midCoverageText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _midTiles = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _midRoamBars = [];

    [ObservableProperty] private bool _showAdc;
    [ObservableProperty] private bool _hasAdc;
    [ObservableProperty] private string _adcText = "";
    [ObservableProperty] private string _adcCoverageText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _adcTiles = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _adcDeathBars = [];

    private static IBrush LeadBrush(double v) => Palette.Hex(double.IsNaN(v) ? Palette.Muted : v > 0 ? Palette.Good : v < 0 ? Palette.Bad : Palette.Muted);
    private static IBrush ShareBrush(double v) => Palette.Hex(Hex(v));
    private static IBrush PlainBrush() => Palette.Hex(Palette.Muted);
    private static string AGame(double v, string format = "0.0") => double.IsNaN(v) ? "–" : L.F("{0} a game", v.ToString(format, L.Culture));
    private static string Number(double v, string format = "0.0") => double.IsNaN(v) ? "–" : v.ToString(format, L.Culture);

    /// <summary>The account's Summoner's Rift games in a role (queue filter applied), or null when the card can't show.</summary>
    private List<(RiotMatch Match, int Me)>? RoleGames(Position position, out MainWindowViewModel? main)
    {
        main = Main;
        var role = Role;
        if (Queue == InsightsQueue.Aram || !HasGames || role is not null && role != position || main is null
            || _shell.PlayerStats?.History is not { Account: { } account } history)
            return null;
        var games = new List<(RiotMatch Match, int Me)>();
        foreach (var m in history.Matches)
        {
            if (!InQueue(Queue, m) || !MainWindowViewModel.HasLanes(m)) continue;
            for (var i = 0; i < m.Players.Count; i++)
                if (m.Players[i].Puuid == account.Puuid && m.Players[i].Role == position) { games.Add((m, i)); break; }
        }
        // Shown with the role filter on this role, or on All when it's a role you play.
        return games.Count > 0 && (role == position || games.Count >= Few) ? games : null;
    }

    /// <summary>The duel and plate tiles (top and mid).</summary>
    private static void DuelTiles(List<InsightTileViewModel> tiles, DuelTrends duel)
    {
        if (duel.Games > 0)
            tiles.Add(new(L.T("Lane duel"), L.F("{0}–{1}", Number(duel.WonPerGame), Number(duel.LostPerGame)),
                L.F("kills on your opponent and theirs on you before 14:00, a game · {0} of yours alone", Pct(duel.WonAlone)),
                LeadBrush(duel.WonPerGame - duel.LostPerGame)));
        if (!double.IsNaN(duel.LostToJungler))
            tiles.Add(new(L.T("Their jungler"), Pct(duel.LostToJungler), L.T("of your lane deaths to your opponent had their jungler in on it"), PlainBrush()));
        if (duel.StatGames > 0)
            tiles.Add(new(L.T("Solo kills"), AGame(duel.SoloKills, "0.00"), L.F("your opponents: {0} a game", Number(duel.OpponentSoloKills, "0.00")),
                LeadBrush(duel.SoloKills - duel.OpponentSoloKills)));
        if (duel.PlateGames > 0)
            tiles.Add(new(L.T("Turret plates"), L.F("{0}–{1}", Number(duel.PlatesTaken), Number(duel.PlatesLost)),
                L.F("taken and lost in your lane, a game · {0} by you", Number(duel.PlatesByYou)), LeadBrush(duel.PlatesTaken - duel.PlatesLost)));
        if (duel.TowerGames > 0)
            tiles.Add(new(L.T("First tower in your lane"), Pct(duel.TowerFirst), L.F("theirs fell first, in {0}", L.P("{0} game", "{0} games", duel.TowerGames)),
                ShareBrush(duel.TowerFirst)));
    }

    /// <summary>The duel's kills by who won them and who helped, as bars.</summary>
    private static IReadOnlyList<BarItem> DuelBars(DuelTrends duel)
    {
        var bars = new List<BarItem>();
        foreach (var won in new[] { true, false })
            foreach (var help in Enum.GetValues<DuelHelp>())
            {
                var count = duel.Kills.GetValueOrDefault((won, help));
                var label = (won, help) switch
                {
                    (true, DuelHelp.Alone) => L.T("You, alone"),
                    (true, DuelHelp.Jungler) => L.T("You, with your jungler"),
                    (true, _) => L.T("You, with others"),
                    (false, DuelHelp.Alone) => L.T("Them, alone"),
                    (false, DuelHelp.Jungler) => L.T("Them, with their jungler"),
                    _ => L.T("Them, with others"),
                };
                bars.Add(new BarItem(label, count, count.ToString(L.Culture), label + " · " + L.P("{0} kill", "{0} kills", count),
                    won ? Palette.Good : Palette.Bad, count < Few));
            }
        return bars;
    }

    private static void DamageTiles(List<InsightTileViewModel> tiles, DamageTrends damage, bool timeDead)
    {
        if (damage.Games == 0) return;
        tiles.Add(new(L.T("Share of team damage"), Pct(damage.Share), L.F("your lane opponents: {0}", Pct(damage.OpponentShare)),
            LeadBrush(damage.Share - (double.IsNaN(damage.OpponentShare) ? damage.Share : damage.OpponentShare))));
        tiles.Add(new(L.T("Damage per 1,000 gold"), Number(damage.PerGold, "N0"), L.F("your lane opponents: {0}", Number(damage.OpponentPerGold, "N0")),
            LeadBrush(damage.PerGold - (double.IsNaN(damage.OpponentPerGold) ? damage.PerGold : damage.OpponentPerGold))));
        if (timeDead && !double.IsNaN(damage.TimeDeadShare))
            tiles.Add(new(L.T("Time dead"), Pct(damage.TimeDeadShare), L.T("of the game, on average"), PlainBrush()));
    }

    internal void RefreshTop()
    {
        if (RoleGames(Position.Top, out var main) is not { } games)
        {
            ShowTop = HasTop = false;
            return;
        }
        ShowTop = true;
        var ids = games.Select(g => g.Match.Id).ToHashSet();
        var reports = main!.LaneReports.Where(r => ids.Contains(r.Match.Id) && r.Duel is not null).Select(r => r.Duel!).ToList();
        var duel = new DuelTrends(reports);
        TopCoverageText = L.F("From {0}, {1} of them with timelines.", L.P("{0} top game", "{0} top games", games.Count), reports.Count)
            + (duel.PlateGames < reports.Count ? " " + L.T("Plates need the newer timelines, which are on the way.") : "");
        HasTop = games.Count >= Few && reports.Count > 0;
        if (!HasTop)
        {
            TopText = games.Count >= Few ? L.T("Your top games' timelines are on the way.") : L.T("Play a few more games for this to say something.");
            TopTiles = [];
            TopDuelBars = [];
            return;
        }
        var tiles = new List<InsightTileViewModel>();
        DuelTiles(tiles, duel);
        TopTiles = tiles;
        TopDuelBars = DuelBars(duel);
        TopText = DuelTakeaway(duel);
    }

    private static string DuelTakeaway(DuelTrends duel) =>
        duel.Games == 0 ? L.T("No lane opponent in these games.")
        : duel.WonPerGame + duel.LostPerGame == 0 ? L.T("Quiet lanes: no kills between you and your opponent before 14:00.")
        : L.F("Before 14:00 you kill your opponent {0} times a game and die to them {1}; {2} of your kills are alone.",
            Number(duel.WonPerGame), Number(duel.LostPerGame), Pct(duel.WonAlone));

    internal void RefreshMid()
    {
        if (RoleGames(Position.Middle, out var main) is not { } games)
        {
            ShowMid = HasMid = false;
            return;
        }
        ShowMid = true;
        var ids = games.Select(g => g.Match.Id).ToHashSet();
        var lanes = main!.LaneReports.Where(r => ids.Contains(r.Match.Id)).ToList();
        var duel = new DuelTrends(lanes.Where(r => r.Duel is not null).Select(r => r.Duel!).ToList());
        var mid = new MidTrends(lanes.Where(r => r.Mid is not null).Select(r => r.Mid!).ToList());
        var damage = new DamageTrends(games);
        MidCoverageText = L.F("From {0}, {1} of them with timelines.", L.P("{0} mid game", "{0} mid games", games.Count), lanes.Count)
            + (duel.PlateGames < lanes.Count ? " " + L.T("Plates need the newer timelines, which are on the way.") : "");
        HasMid = games.Count >= Few;
        if (!HasMid)
        {
            MidText = L.T("Play a few more games for this to say something.");
            MidTiles = [];
            MidRoamBars = [];
            return;
        }
        var tiles = new List<InsightTileViewModel>();
        DuelTiles(tiles, duel);
        if (mid.PlacedGames > 0)
        {
            tiles.Add(new(L.T("Roams"), AGame(mid.RoamsPerGame), L.F("before 14:00 · {0} with a takedown or an objective", Pct(mid.RoamsPaid)), ShareBrush(mid.RoamsPaid)));
            if (!double.IsNaN(mid.CsPerRoam))
                tiles.Add(new(L.T("CS on a roam"), Signed(mid.CsPerRoam, "0.0"), L.T("against the enemy mid laner while you were away, on average"), LeadBrush(mid.CsPerRoam)));
            if (mid.Monsters > 0)
                tiles.Add(new(L.T("Your team's early objectives"), Pct(mid.MonstersThere), L.F("of {0} before 20:00 you were in on or near", mid.Monsters), ShareBrush(mid.MonstersThere)));
            if (mid.Fights > 0)
            {
                var won = new List<string>();
                if (!double.IsNaN(mid.FightsWonThere)) won.Add(L.F("won {0} with you", Pct(mid.FightsWonThere)));
                if (!double.IsNaN(mid.FightsWonAway)) won.Add(L.F("won {0} without you", Pct(mid.FightsWonAway)));
                tiles.Add(new(L.T("Your jungler's fights"), Pct(mid.FightsThere),
                    string.Join(" · ", new[] { L.F("of {0} in the river or a jungle before 14:00 you were in on or near", mid.Fights) }.Concat(won)),
                    ShareBrush(mid.FightsThere)));
            }
        }
        DamageTiles(tiles, damage, timeDead: false);
        MidTiles = tiles;
        var roams = mid.Roams;
        var paid = (int)Math.Round(double.IsNaN(mid.RoamsPaid) ? 0 : mid.RoamsPaid * roams);
        var died = (int)Math.Round(double.IsNaN(mid.RoamsDied) ? 0 : mid.RoamsDied * roams);
        var nothing = Math.Max(0, roams - paid - died);
        MidRoamBars = roams == 0 ? [] :
        [
            new(L.T("Paid off"), paid, paid.ToString(L.Culture), L.T("A takedown or an objective") + " · " + L.P("{0} roam", "{0} roams", paid), Palette.Good, paid < Few),
            new(L.T("Nothing"), nothing, nothing.ToString(L.Culture), L.T("Nothing came of it") + " · " + L.P("{0} roam", "{0} roams", nothing), Palette.Muted, nothing < Few),
            new(L.T("You died"), died, died.ToString(L.Culture), L.T("No takedown and you died") + " · " + L.P("{0} roam", "{0} roams", died), Palette.Bad, died < Few),
        ];
        MidText = mid.PlacedGames == 0 ? DuelTakeaway(duel)
            : L.F("{0} roams a game before 14:00, {1} paying off; you were there for {2} of your team's early objectives.",
                Number(mid.RoamsPerGame), Pct(mid.RoamsPaid), Pct(mid.MonstersThere));
    }

    internal void RefreshAdc()
    {
        if (RoleGames(Position.Bottom, out var main) is not { } games)
        {
            ShowAdc = HasAdc = false;
            return;
        }
        ShowAdc = true;
        var ids = games.Select(g => g.Match.Id).ToHashSet();
        var lanes = main!.LaneReports.Where(r => ids.Contains(r.Match.Id) && r.Adc is not null).ToList();
        var adc = new AdcTrends(lanes.Select(r => r.Adc!).ToList(), lanes.Where(r => r.Support is not null).Select(r => r.Support!).ToList());
        var damage = new DamageTrends(games);
        AdcCoverageText = L.F("From {0}, {1} of them with timelines.", L.P("{0} ADC game", "{0} ADC games", games.Count), lanes.Count)
            + (lanes.Count(r => r.Adc!.HasGold) < lanes.Count ? " " + L.T("Gold on hand needs the newer timelines, which are on the way.") : "");
        HasAdc = games.Count >= Few;
        if (!HasAdc)
        {
            AdcText = L.T("Play a few more games for this to say something.");
            AdcTiles = [];
            AdcDeathBars = [];
            return;
        }
        var tiles = new List<InsightTileViewModel>();
        if (adc.PairGames > 0)
            tiles.Add(new(L.F("Bottom lane gold at {0}", 15), Signed(adc.PairGoldAt15, "N0"), L.F("you and your support against their pair · ahead in {0}", Pct(adc.PairAheadAt15)),
                LeadBrush(adc.PairGoldAt15)));
        if (!double.IsNaN(adc.FirstItem))
            tiles.Add(new(L.T("First legendary item"), GameTimelineViewModel.Clock((int)Math.Round(adc.FirstItem)),
                adc.ItemRaces == 0 ? L.T("on average") : L.F("on average · {0} against the enemy ADC", SignedClock(adc.FirstItemLead)), LeadBrush(adc.FirstItemLead)));
        if (adc.Trips > 0)
            tiles.Add(new(L.T("Gold on hand at the shop"), Number(adc.OnHand, "N0"),
                L.F("about, on average · {0} of trips with {1} or more", Pct(adc.SatOnGold), AdcTrends.Plenty.ToString("N0", L.Culture)), PlainBrush()));
        DamageTiles(tiles, damage, timeDead: true);
        if (adc.Reports > 0)
            tiles.Add(new(L.T("Deaths after 14:00"), AGame(adc.LateDeathsPerGame),
                L.F("{0} first of your team in a fight · {1} caught alone", Pct(adc.FirstInFight), Pct(adc.CaughtAlone)), PlainBrush()));
        AdcTiles = tiles;
        AdcDeathBars = adc.Reports == 0 ? [] : Enum.GetValues<LateDeathKind>().Select(k =>
        {
            var count = adc.DeathKinds[k];
            var label = k switch
            {
                LateDeathKind.FirstInFight => L.T("First in a fight"),
                LateDeathKind.LaterInFight => L.T("Later in a fight"),
                _ => L.T("Caught alone"),
            };
            return new BarItem(label, count, count.ToString(L.Culture), label + " · " + L.P("{0} death", "{0} deaths", count),
                k == LateDeathKind.LaterInFight ? Palette.Muted : Palette.Bad, count < Few);
        }).ToList();
        AdcText = adc.Reports == 0 ? L.T("Your ADC games' timelines are on the way.")
            : L.F("After 14:00 you die {0} times a game: {1} as the first of your team in a fight, {2} caught alone.",
                Number(adc.LateDeathsPerGame), Pct(adc.FirstInFight), Pct(adc.CaughtAlone));
    }

    /// <summary>"0:40 sooner" / "1:05 later".</summary>
    private static string SignedClock(double seconds) => double.IsNaN(seconds) ? "–"
        : (int)Math.Round(seconds) is var s && s == 0 ? L.T("together")
        : s > 0 ? L.F("{0} sooner", GameTimelineViewModel.Clock(s)) : L.F("{0} later", GameTimelineViewModel.Clock(-s));
}
