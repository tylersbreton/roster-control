using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>Who was in on an early death.</summary>
public enum EarlyDeathCause
{
    /// <summary>Only the lane opponent(s): both enemies in the bottom lane, the enemy jungler for a jungler.</summary>
    Lane,
    /// <summary>The enemy jungler came (for a laner).</summary>
    Jungler,
    /// <summary>Someone from another lane came, without the jungler.</summary>
    Roam,
    /// <summary>No champion: a tower, minions or a monster.</summary>
    Tower,
}

/// <summary>A death before <see cref="LaneReport.EarlySeconds"/>: when, why, and the enemies in on it (player numbers).</summary>
public sealed record EarlyDeath(int T, EarlyDeathCause Cause, IReadOnlyList<int> By);

/// <summary>The player's and (when there is one) their lane opponent's CS, gold and XP at a minute.</summary>
public sealed record LaneSnapshot(int Minute, int Cs, int Gold, int Xp, int? OpponentCs, int? OpponentGold, int? OpponentXp)
{
    public int? CsLead => OpponentCs is { } o ? Cs - o : null;
    public int? GoldLead => OpponentGold is { } o ? Gold - o : null;
    public int? XpLead => OpponentXp is { } o ? Xp - o : null;
}

/// <summary>The first of something in a game: first blood, dragon, Rift Herald, Void Grubs, tower.</summary>
public enum FirstKind { Blood, Dragon, Herald, Grubs, Tower }

/// <summary>When the first <see cref="Kind"/> fell, whether the player's team took it, and whether the player was in on it.</summary>
public sealed record GameFirst(FirstKind Kind, int T, bool Ours, bool Involved);

/// <summary>
/// The early game from a game's timeline, for the player (<paramref name="me"/>, a player number) against their lane
/// opponent (the enemy in the same role; -1 when there's none, as in ARAM): CS, gold and XP at 10 and 15 minutes, who
/// reached level 6 first, deaths before 14 minutes and who was in on them, kills and assists before then, and the
/// game's firsts. Works on any timeline version; version 2's level events give the exact level 6 time. Each role adds
/// its own: the support's and the jungler's reports, the lane duel for top and mid, mid's roams and help for the jungler,
/// the ADC's items, trips to the shop and deaths after laning (<paramref name="isLegendary"/>, from the game data, for the
/// item timings).
/// </summary>
public sealed class LaneReport
{
    /// <summary>"Early": before 14 minutes, when turret plating falls off and lanes usually break up.</summary>
    public const int EarlySeconds = 14 * 60;

    public LaneReport(RiotMatch match, RiotTimeline timeline, int me, int opponent, Func<int, bool>? isLegendary = null, Func<int, ItemInfo?>? items = null)
    {
        Match = match;
        Me = me;
        Opponent = opponent;
        TimelineVersion = timeline.V;
        var players = match.Players;
        var myTeam = Valid(me) ? players[me].Team : 100;
        bool Enemy(int p) => Valid(p) && players[p].Team != myTeam;

        // CS, gold and XP at 10 and 15 minutes, if the game got there.
        var snapshots = new List<LaneSnapshot>();
        foreach (var minute in new[] { 10, 15 })
        {
            if (match.Duration < minute * 60 || timeline.Frames.FirstOrDefault(f => Math.Abs(f.T - minute * 60) <= 30) is not { } frame) continue;
            var lane = Valid(opponent);
            snapshots.Add(new LaneSnapshot(minute, frame.Cs(me), frame.Gold(me), frame.Xp(me),
                lane ? frame.Cs(opponent) : null, lane ? frame.Gold(opponent) : null, lane ? frame.Xp(opponent) : null));
        }
        Snapshots = snapshots;
        CsLead = Valid(opponent) ? timeline.Frames.Select(f => (f.T, f.Cs(me) - f.Cs(opponent))).ToList() : [];
        GoldLead = Valid(opponent) ? timeline.Frames.Select(f => (f.T, f.Gold(me) - f.Gold(opponent))).ToList() : [];
        XpLead = Valid(opponent) ? timeline.Frames.Select(f => (f.T, f.Xp(me) - f.Xp(opponent))).ToList() : [];

        MyLevel6 = Level6(timeline, me);
        OpponentLevel6 = Valid(opponent) ? Level6(timeline, opponent) : null;

        // Early deaths: who was in on each, from the killer and the assists.
        var role = Valid(me) ? players[me].Role : null;
        var laneEnemies = new HashSet<int>();
        if (Valid(opponent)) laneEnemies.Add(opponent);
        if (role is Position.Bottom or Position.Support)
            for (var i = 0; i < players.Count; i++)
                if (Enemy(i) && players[i].Role is Position.Bottom or Position.Support) laneEnemies.Add(i);
        var jungler = Enumerable.Range(0, players.Count).FirstOrDefault(i => Enemy(i) && players[i].Role == Position.Jungle, -1);
        var deaths = new List<EarlyDeath>();
        var kills = 0;
        var assists = 0;
        foreach (var e in timeline.Events.Where(e => e.K == "kill" && e.T < EarlySeconds).OrderBy(e => e.T))
        {
            if (e.Victim == me)
            {
                var by = new[] { e.P }.Concat(e.Assists ?? []).Where(Enemy).Distinct().ToList();
                var cause = by.Count == 0 ? EarlyDeathCause.Tower
                    : by.All(laneEnemies.Contains) ? EarlyDeathCause.Lane
                    : role != Position.Jungle && by.Contains(jungler) ? EarlyDeathCause.Jungler
                    : EarlyDeathCause.Roam;
                deaths.Add(new EarlyDeath(e.T, cause, by));
            }
            else if (e.P == me) kills++;
            else if (e.Assists?.Contains(me) == true) assists++;
        }
        EarlyDeaths = deaths;
        EarlyKills = kills;
        EarlyAssists = assists;

        // The game's firsts.
        var firsts = new List<GameFirst>();
        if (timeline.Events.Where(e => e.K == "kill").MinBy(e => e.T) is { } blood)
        {
            // Killed by a tower or minions: first blood goes to the other team.
            var team = Valid(blood.P) ? players[blood.P].Team : Valid(blood.Victim) ? 300 - players[blood.Victim].Team : 0;
            firsts.Add(new GameFirst(FirstKind.Blood, blood.T, team == myTeam, blood.P == me || blood.Victim == me || blood.Assists?.Contains(me) == true));
        }
        foreach (var (kind, monster) in new[] { (FirstKind.Dragon, "DRAGON"), (FirstKind.Herald, "RIFTHERALD"), (FirstKind.Grubs, "HORDE") })
            if (timeline.Events.Where(e => e.K == "monster" && e.Monster == monster).MinBy(e => e.T) is { } m)
                firsts.Add(new GameFirst(kind, m.T, m.Team == myTeam, m.P == me));
        // A building event names the team that lost it.
        if (timeline.Events.Where(e => e.K == "building" && e.Building == "TOWER_BUILDING").MinBy(e => e.T) is { } tower)
            firsts.Add(new GameFirst(FirstKind.Tower, tower.T, tower.Team != myTeam, false));
        Firsts = firsts;
        Epics = JungleReport.EpicTakes(match, timeline, me);
        Moments = KeyMoments.For(match, timeline, me);

        // The bottom lane's own report: the support quest, the pair, vision, roams.
        Support = role is Position.Support or Position.Bottom ? new SupportReport(match, timeline, me, opponent) : null;
        // A jungler's: the jungle CS race, ganks, epic monsters, camps.
        Jungle = role == Position.Jungle ? new JungleReport(match, timeline, me, opponent) : null;
        // Top and mid: the lane duel and the plates; mid: roams and the jungler; the ADC: items, trips, late deaths.
        Duel = role is Position.Top or Position.Middle ? new LaneDuelReport(match, timeline, me, opponent) : null;
        Mid = role == Position.Middle ? new MidReport(match, timeline, me, opponent) : null;
        Adc = role == Position.Bottom ? new AdcReport(match, timeline, me, opponent, isLegendary) : null;
        Purse = items is null || !Valid(me) ? null : GoldOnHand.For(timeline, me, items);
        KilledBy = timeline.Events.Where(e => e.K == "kill" && e.Victim == me).OrderBy(e => e.T).Select(e => e.P).ToList();
        // Where the player died and got takedowns (the death map).
        Marks = new MapMarks(match, timeline, me);
        // Where they spent their time, how much of the farm they took, and where their gold came from; their opponent's too.
        Time = Valid(me) && timeline.V >= 3 ? new MapTime(match, timeline, me) : null;
        OpponentTime = Valid(opponent) && timeline.V >= 3 ? new MapTime(match, timeline, opponent) : null;
        Farm = CsEfficiency.For(match, timeline, me);
        OpponentFarm = Valid(opponent) ? CsEfficiency.For(match, timeline, opponent) : null;
        Gold = GoldSources.For(match, timeline, me);
        OpponentGold = Valid(opponent) ? GoldSources.For(match, timeline, opponent) : null;

        bool Valid(int p) => p >= 0 && p < players.Count;
    }

    public RiotMatch Match { get; }
    public int Me { get; }
    public int Opponent { get; }
    public bool HasOpponent => Opponent >= 0;
    /// <summary>The timeline's version (3 has positions and wards).</summary>
    public int TimelineVersion { get; }
    /// <summary>For the bottom lane (support or ADC): the support report; null otherwise.</summary>
    public SupportReport? Support { get; }
    /// <summary>For a jungler: the jungle report; null otherwise.</summary>
    public JungleReport? Jungle { get; }
    /// <summary>For top and mid: the lane duel and the plates; null otherwise.</summary>
    public LaneDuelReport? Duel { get; }
    /// <summary>For mid: roams and helping the jungler; null otherwise.</summary>
    public MidReport? Mid { get; }
    /// <summary>For the ADC: items, trips to the shop, deaths after laning; null otherwise.</summary>
    public AdcReport? Adc { get; }

    /// <summary>Your gold on hand through the game (timeline version 5, with the game data's items); null otherwise.</summary>
    public GoldOnHand? Purse { get; }

    /// <summary>Who killed you at each death (players 0-9; -1 for a tower or minions), for the Nemesis list.</summary>
    public IReadOnlyList<int> KilledBy { get; }
    /// <summary>Where the player died and got kills and assists.</summary>
    public MapMarks Marks { get; }
    /// <summary>Where the player (and their lane opponent) were at each minute mark (timeline version 3 on); null before.</summary>
    public MapTime? Time { get; }
    public MapTime? OpponentTime { get; }
    /// <summary>How much of the farm the player (and their lane opponent) took by phase; null for supports and before version 4.</summary>
    public CsEfficiency? Farm { get; }
    public CsEfficiency? OpponentFarm { get; }
    /// <summary>Where the player's (and their lane opponent's) gold came from.</summary>
    public GoldSources? Gold { get; }
    public GoldSources? OpponentGold { get; }
    public IReadOnlyList<LaneSnapshot> Snapshots { get; }
    public LaneSnapshot? At(int minute) => Snapshots.FirstOrDefault(s => s.Minute == minute);

    /// <summary>The CS lead over the lane opponent at each frame (seconds, lead); empty without an opponent.</summary>
    public IReadOnlyList<(int T, int Lead)> CsLead { get; }
    /// <summary>The gold and XP leads over the lane opponent at each frame; empty without an opponent.</summary>
    public IReadOnlyList<(int T, int Lead)> GoldLead { get; }
    public IReadOnlyList<(int T, int Lead)> XpLead { get; }

    /// <summary>When the player reached level 6 (seconds), or null if they didn't.</summary>
    public int? MyLevel6 { get; }
    public int? OpponentLevel6 { get; }

    /// <summary>Seconds the player hit 6 before their opponent (negative: after); null unless both did.</summary>
    public int? Level6Lead => MyLevel6 is { } m && OpponentLevel6 is { } o ? o - m : null;

    public IReadOnlyList<EarlyDeath> EarlyDeaths { get; }
    public int EarlyKills { get; }
    public int EarlyAssists { get; }
    public IReadOnlyList<GameFirst> Firsts { get; }
    public GameFirst? First(FirstKind kind) => Firsts.FirstOrDefault(f => f.Kind == kind);
    /// <summary>Every epic monster taken, and the player's part in it (any role: the Objectives card).</summary>
    public IReadOnlyList<EpicTake> Epics { get; }
    /// <summary>The game's turning points (<see cref="KeyMoments"/>).</summary>
    public IReadOnlyList<KeyMoment> Moments { get; }

    /// <summary>The enemy in the player's role (the lane opponent), as a player number; -1 when there's none.</summary>
    public static int OpponentOf(RiotMatch match, int me)
    {
        if (me < 0 || me >= match.Players.Count || match.Players[me] is not { Role: { } role } player) return -1;
        for (var i = 0; i < match.Players.Count; i++)
            if (match.Players[i].Team != player.Team && match.Players[i].Role == role) return i;
        return -1;
    }

    /// <summary>
    /// When a player reached level 6: the level event (timeline version 2); before that, the ultimate's first point
    /// in the minute they got there (players put it in at once), else the end of that minute.
    /// </summary>
    internal static int? Level6(RiotTimeline timeline, int player)
    {
        if (timeline.Events.Where(e => e.K == "level" && e.P == player && e.Level >= 6).MinBy(e => e.T) is { } level) return level.T;
        var frames = timeline.Frames;
        var reached = -1;
        for (var i = 0; i < frames.Count; i++)
            if (frames[i].Level(player) >= 6) { reached = i; break; }
        if (reached < 0) return null;
        var from = reached > 0 ? frames[reached - 1].T : 0;
        var to = frames[reached].T;
        return timeline.Events.Where(e => e.K == "skill" && e.P == player && e.Slot == 4 && e.T > from && e.T <= to).MinBy(e => e.T)?.T ?? to;
    }
}

/// <summary>A champion's lane over several games: games with an opponent, and the average gold lead at 15.</summary>
public sealed record ChampionLane(int Champion, int Games, double GoldLeadAt15, double CsLeadAt10);

/// <summary>
/// The early game over many games (each with its timeline): average leads at 10 and 15, how often ahead at 15, the
/// level 6 race, early deaths by cause, first blood, and each champion's lane. Only games with a lane opponent count for
/// the leads; any game counts for deaths and firsts.
/// </summary>
public sealed class LaneTrends
{
    /// <summary>A champion needs this many games with a lane opponent to be in <see cref="Champions"/>.</summary>
    public const int MinChampionGames = 3;

    public LaneTrends(IReadOnlyList<LaneReport> reports)
    {
        Reports = reports;
        var lane10 = reports.Select(r => r.At(10)).OfType<LaneSnapshot>().Where(s => s.CsLead is not null).ToList();
        var lane15 = reports.Select(r => r.At(15)).OfType<LaneSnapshot>().Where(s => s.GoldLead is not null).ToList();
        LaneGames = reports.Count(r => r.HasOpponent);
        CsLeadAt10 = Average(lane10.Select(s => (double)s.CsLead!.Value));
        XpLeadAt10 = Average(lane10.Select(s => (double)s.XpLead!.Value));
        GoldLeadAt15 = Average(lane15.Select(s => (double)s.GoldLead!.Value));
        AheadAt15 = lane15.Count == 0 ? double.NaN : (double)lane15.Count(s => s.GoldLead > 0) / lane15.Count;
        GamesAt15 = lane15.Count;
        var races = reports.Where(r => r.Level6Lead is not null).ToList();
        Level6Races = races.Count;
        Level6First = races.Count == 0 ? double.NaN : (double)races.Count(r => r.Level6Lead > 0) / races.Count;
        DeathsPerGame = reports.Count == 0 ? double.NaN : (double)reports.Sum(r => r.EarlyDeaths.Count) / reports.Count;
        DeathCauses = Enum.GetValues<EarlyDeathCause>().ToDictionary(c => c, c => reports.Sum(r => r.EarlyDeaths.Count(d => d.Cause == c)));
        var bloods = reports.Select(r => r.First(FirstKind.Blood)).OfType<GameFirst>().ToList();
        FirstBloodOurs = bloods.Count == 0 ? double.NaN : (double)bloods.Count(b => b.Ours) / bloods.Count;
        FirstBloodInvolved = bloods.Count == 0 ? double.NaN : (double)bloods.Count(b => b.Involved) / bloods.Count;
        Champions = reports.Where(r => r.HasOpponent && r.At(15)?.GoldLead is not null)
            .GroupBy(r => r.Match.Players[r.Me].Champion)
            .Where(g => g.Count() >= MinChampionGames)
            .Select(g => new ChampionLane(g.Key, g.Count(), g.Average(r => (double)r.At(15)!.GoldLead!.Value),
                Average(g.Select(r => r.At(10)?.CsLead).OfType<int>().Select(v => (double)v))))
            .OrderByDescending(c => c.GoldLeadAt15).ToList();
    }

    public IReadOnlyList<LaneReport> Reports { get; }
    public int Games => Reports.Count;
    public int LaneGames { get; }
    public double CsLeadAt10 { get; }
    public double XpLeadAt10 { get; }
    public double GoldLeadAt15 { get; }
    /// <summary>The share of games (that got to 15 with an opponent) with a gold lead at 15.</summary>
    public double AheadAt15 { get; }
    public int GamesAt15 { get; }
    public int Level6Races { get; }
    /// <summary>The share of games where both hit 6 and the player got there first.</summary>
    public double Level6First { get; }
    public double DeathsPerGame { get; }
    public IReadOnlyDictionary<EarlyDeathCause, int> DeathCauses { get; }
    public double FirstBloodOurs { get; }
    public double FirstBloodInvolved { get; }
    /// <summary>Champions with at least <see cref="MinChampionGames"/> lane games, best gold lead at 15 first.</summary>
    public IReadOnlyList<ChampionLane> Champions { get; }

    /// <summary>The gold lead at 15 game by game, oldest first (games that got there with an opponent).</summary>
    public IReadOnlyList<(DateTimeOffset At, int Lead)> GoldLeadsAt15() =>
        Reports.Where(r => r.At(15)?.GoldLead is not null).OrderBy(r => r.Match.Start)
            .Select(r => (r.Match.StartedAt, r.At(15)!.GoldLead!.Value)).ToList();

    private static double Average(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? double.NaN : list.Average();
    }
}
