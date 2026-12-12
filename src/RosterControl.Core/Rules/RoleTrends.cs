using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>
/// Top or mid over many games: the lane duel (kills on your opponent and theirs on you before 14:00, and who helped),
/// Riot's solo kills, and (timelines in version 5) turret plates taken and lost and your lane's first tower.
/// </summary>
public sealed class DuelTrends
{
    public DuelTrends(IReadOnlyList<LaneDuelReport> reports)
    {
        var lane = reports.Where(r => r.HasOpponent).ToList();
        Games = lane.Count;
        WonPerGame = Average(lane.Select(r => (double)r.Won));
        LostPerGame = Average(lane.Select(r => (double)r.Lost));
        var kills = lane.SelectMany(r => r.Kills).ToList();
        Kills = kills.GroupBy(k => (k.Won, k.Help)).ToDictionary(g => g.Key, g => g.Count());
        var won = kills.Count(k => k.Won);
        var lost = kills.Count - won;
        WonAlone = won == 0 ? double.NaN : (double)kills.Count(k => k.Won && k.Help == DuelHelp.Alone) / won;
        LostToJungler = lost == 0 ? double.NaN : (double)kills.Count(k => !k.Won && k.Help == DuelHelp.Jungler) / lost;
        var stats = lane.Where(r => r.HasStats && r.OpponentSoloKills is not null).ToList();
        StatGames = stats.Count;
        SoloKills = Average(stats.Select(r => (double)r.SoloKills));
        OpponentSoloKills = Average(stats.Select(r => (double)r.OpponentSoloKills!.Value));
        var plates = reports.Where(r => r.HasPlates).ToList();
        PlateGames = plates.Count;
        PlatesTaken = Average(plates.Select(r => (double)r.PlatesTaken));
        PlatesLost = Average(plates.Select(r => (double)r.PlatesLost));
        PlatesByYou = Average(plates.Select(r => (double)r.PlatesByYou));
        var towers = reports.Where(r => r.Tower is not null).ToList();
        TowerGames = towers.Count;
        TowerFirst = towers.Count == 0 ? double.NaN : (double)towers.Count(r => r.Tower!.Ours) / towers.Count;
    }

    /// <summary>Games with a lane opponent.</summary>
    public int Games { get; }
    public double WonPerGame { get; }
    public double LostPerGame { get; }
    /// <summary>Duel kills by (you won it, who helped the winner).</summary>
    public IReadOnlyDictionary<(bool Won, DuelHelp Help), int> Kills { get; }
    /// <summary>The share of your duel kills you got alone.</summary>
    public double WonAlone { get; }
    /// <summary>The share of your duel deaths their jungler was in on.</summary>
    public double LostToJungler { get; }
    public int StatGames { get; }
    public double SoloKills { get; }
    public double OpponentSoloKills { get; }
    /// <summary>Games whose timelines have plates (version 5).</summary>
    public int PlateGames { get; }
    public double PlatesTaken { get; }
    public double PlatesLost { get; }
    public double PlatesByYou { get; }
    public int TowerGames { get; }
    /// <summary>The share of games where your lane's first tower to fall was theirs.</summary>
    public double TowerFirst { get; }

    internal static double Average(IEnumerable<double> values)
    {
        var list = values.Where(v => !double.IsNaN(v)).ToList();
        return list.Count == 0 ? double.NaN : list.Average();
    }
}

/// <summary>Damage over many games: your share of your team's and your lane opponent's, damage per 1,000 gold, time dead.</summary>
public sealed class DamageTrends
{
    public DamageTrends(IReadOnlyList<(RiotMatch Match, int Me)> games)
    {
        var lines = games.Select(g => (Me: DamageLine.Of(g.Match, g.Me), Them: DamageLine.Of(g.Match, LaneReport.OpponentOf(g.Match, g.Me))))
            .Where(l => l.Me is not null).ToList();
        Games = lines.Count;
        Share = DuelTrends.Average(lines.Select(l => l.Me!.Share));
        OpponentShare = DuelTrends.Average(lines.Where(l => l.Them is not null).Select(l => l.Them!.Share));
        PerGold = DuelTrends.Average(lines.Select(l => l.Me!.PerThousandGold));
        OpponentPerGold = DuelTrends.Average(lines.Where(l => l.Them is not null).Select(l => l.Them!.PerThousandGold));
        var withStats = games.Where(g => g.Match.Players[g.Me].Stats is not null).ToList();
        TimeDeadShare = DuelTrends.Average(withStats.Where(g => g.Match.Duration > 0)
            .Select(g => (double)g.Match.Players[g.Me].Stats!.TimeDead / g.Match.Duration));
    }

    public int Games { get; }
    public double Share { get; }
    public double OpponentShare { get; }
    public double PerGold { get; }
    public double OpponentPerGold { get; }
    /// <summary>The share of the game spent dead, on average.</summary>
    public double TimeDeadShare { get; }
}

/// <summary>
/// Mid over many games (timelines with places): roams a game, how many paid and what they cost in CS, and how often you
/// were in on or near your jungler's early epic monsters and river and jungle fights.
/// </summary>
public sealed class MidTrends
{
    public MidTrends(IReadOnlyList<MidReport> reports)
    {
        var placed = reports.Where(r => r.HasPlaces).ToList();
        PlacedGames = placed.Count;
        RoamsPerGame = DuelTrends.Average(placed.Select(r => (double)r.Roams.Count));
        var roams = placed.SelectMany(r => r.Roams).ToList();
        Roams = roams.Count;
        RoamsPaid = roams.Count == 0 ? double.NaN : (double)roams.Count(r => r.Paid) / roams.Count;
        RoamsDied = roams.Count == 0 ? double.NaN : (double)roams.Count(r => !r.Paid && r.Deaths > 0) / roams.Count;
        CsPerRoam = DuelTrends.Average(roams.Select(r => r.CsSwing).OfType<int>().Select(v => (double)v));
        var monsters = placed.SelectMany(r => r.Help).Where(h => !h.IsFight && h.Ours).ToList();
        Monsters = monsters.Count;
        MonstersThere = monsters.Count == 0 ? double.NaN : (double)monsters.Count(h => h.You != Presence.Away) / monsters.Count;
        var fights = placed.SelectMany(r => r.Help).Where(h => h.IsFight).ToList();
        Fights = fights.Count;
        FightsThere = fights.Count == 0 ? double.NaN : (double)fights.Count(h => h.You != Presence.Away) / fights.Count;
        FightsWon = fights.Count == 0 ? double.NaN : (double)fights.Count(h => h.Ours) / fights.Count;
        FightsWonThere = fights.Count(h => h.You != Presence.Away) is var there and > 0 ? (double)fights.Count(h => h.You != Presence.Away && h.Ours) / there : double.NaN;
        FightsWonAway = fights.Count(h => h.You == Presence.Away) is var away and > 0 ? (double)fights.Count(h => h.You == Presence.Away && h.Ours) / away : double.NaN;
    }

    public int PlacedGames { get; }
    public double RoamsPerGame { get; }
    public int Roams { get; }
    /// <summary>The share of roams with a takedown or an objective.</summary>
    public double RoamsPaid { get; }
    /// <summary>The share of roams with nothing to show and a death.</summary>
    public double RoamsDied { get; }
    /// <summary>Your CS swing against the enemy mid over a roam, on average (negative: it cost you).</summary>
    public double CsPerRoam { get; }
    /// <summary>Your team's epic monsters before 20:00, and the share you were in on or near.</summary>
    public int Monsters { get; }
    public double MonstersThere { get; }
    /// <summary>Your jungler's fights in the river or a jungle before 14:00, the share you were in on or near, and how they went.</summary>
    public int Fights { get; }
    public double FightsThere { get; }
    public double FightsWon { get; }
    public double FightsWonThere { get; }
    public double FightsWonAway { get; }
}

/// <summary>
/// ADC over many games: the bottom lane pair's gold at 15, your first legendary item against the enemy ADC's, the gold on
/// hand at trips to the shop, and how deaths after 14:00 came about.
/// </summary>
public sealed class AdcTrends
{
    /// <summary>Gold on hand at a trip from this much on counts as sitting on gold.</summary>
    public const int Plenty = 1_500;

    public AdcTrends(IReadOnlyList<AdcReport> reports, IReadOnlyList<SupportReport> pairs)
    {
        Reports = reports.Count;
        var at15 = pairs.Select(p => p.PairAt(15)).OfType<PairSnapshot>().ToList();
        PairGames = at15.Count;
        PairGoldAt15 = DuelTrends.Average(at15.Select(p => (double)p.GoldLead));
        PairAheadAt15 = at15.Count == 0 ? double.NaN : (double)at15.Count(p => p.GoldLead > 0) / at15.Count;
        FirstItem = DuelTrends.Average(reports.Select(r => r.MyItems.First).OfType<int>().Select(v => (double)v));
        var races = reports.Where(r => r.FirstItemLead is not null).ToList();
        ItemRaces = races.Count;
        FirstItemLead = DuelTrends.Average(races.Select(r => (double)r.FirstItemLead!.Value));
        var trips = reports.Where(r => r.HasGold).SelectMany(r => r.Trips).Where(t => t.OnHand is not null).ToList();
        Trips = trips.Count;
        OnHand = DuelTrends.Average(trips.Select(t => (double)t.OnHand!.Value));
        SatOnGold = trips.Count == 0 ? double.NaN : (double)trips.Count(t => t.OnHand >= Plenty) / trips.Count;
        var deaths = reports.SelectMany(r => r.LateDeaths).ToList();
        LateDeathsPerGame = DuelTrends.Average(reports.Select(r => (double)r.LateDeaths.Count));
        DeathKinds = Enum.GetValues<LateDeathKind>().ToDictionary(k => k, k => deaths.Count(d => d.Kind == k));
        FirstInFight = deaths.Count == 0 ? double.NaN : (double)DeathKinds[LateDeathKind.FirstInFight] / deaths.Count;
        CaughtAlone = deaths.Count == 0 ? double.NaN : (double)DeathKinds[LateDeathKind.CaughtAlone] / deaths.Count;
    }

    public int Reports { get; }
    public int PairGames { get; }
    public double PairGoldAt15 { get; }
    public double PairAheadAt15 { get; }
    /// <summary>When your first legendary item was done, in seconds, on average.</summary>
    public double FirstItem { get; }
    public int ItemRaces { get; }
    /// <summary>Seconds your first legendary item was done before the enemy ADC's, on average.</summary>
    public double FirstItemLead { get; }
    public int Trips { get; }
    public double OnHand { get; }
    /// <summary>The share of trips with at least <see cref="Plenty"/> gold on hand.</summary>
    public double SatOnGold { get; }
    public double LateDeathsPerGame { get; }
    public IReadOnlyDictionary<LateDeathKind, int> DeathKinds { get; }
    public double FirstInFight { get; }
    public double CaughtAlone { get; }
}
