using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>What a player did for their team in an ARAM game: the most damage, the most taken, the most healing and shielding, the most crowd control.</summary>
public enum AramJob { Carry, Frontline, Enchanter, Playmaker }

/// <summary>A team's damage, by kind: mostly physical, mostly magic, or mixed.</summary>
public enum AramMix { Physical, Mixed, Magic }

/// <summary>A share of the team's total (0-1) and where it ranks among all ten players (1: the most).</summary>
public sealed record AramShare(double Share, int Rank);

/// <summary>
/// A teamfight: kills close together (each within <see cref="AramReport.FightGapSeconds"/> of the one before), from the
/// first to the last; the kills on each side, and the player's part in it.
/// </summary>
public sealed record AramFight(int From, int To, int OurKills, int TheirKills, int MyKills, int MyAssists, bool Died)
{
    public bool Won => OurKills > TheirKills;
    public bool Lost => OurKills < TheirKills;
    public bool InOnIt => MyKills > 0 || MyAssists > 0 || Died;
}

/// <summary>
/// A team's champions by class (Data Dragon's first tag: Tank, Fighter, Mage, Assassin, Marksman, Support), its frontline
/// (tanks, and fighters), and its damage to champions by kind (shares of 0-1; all 0 when the game has no such figures).
/// </summary>
public sealed record TeamComp(int Team, IReadOnlyDictionary<string, int> Classes, int Frontline, double Physical, double Magic, double True)
{
    public AramMix Mix => Physical >= AramReport.MixShare ? AramMix.Physical : Magic >= AramReport.MixShare ? AramMix.Magic : AramMix.Mixed;
}

/// <summary>A building falling: when, whether the player's team took it, and whether it was an inhibitor (else a tower).</summary>
public sealed record BuildingFall(int T, bool Ours, bool Inhibitor);

/// <summary>
/// An ARAM game for one player: their share of the team's damage, damage taken, healing and shielding on allies and
/// crowd control, ranked among the ten, and the jobs that make (<see cref="Jobs"/>); both teams' comps; time dead,
/// snowball hits and poro explosions; and from the timeline (when there is one) the teamfights, towers and
/// inhibitors falling, and when the first two legendary items were finished against everyone else's average.
/// </summary>
public sealed class AramReport
{
    /// <summary>Kills this close (seconds) to the one before are the same fight.</summary>
    public const int FightGapSeconds = 20;
    /// <summary>A share of damage of this much or more makes a team "physical" or "magic".</summary>
    public const double MixShare = 0.65;
    /// <summary>Healing and shielding on allies below this isn't an enchanter's game, even if it's the team's most.</summary>
    public const int EnchanterMin = 3_000;
    /// <summary>Seconds of crowd control on enemies below this isn't a playmaker's game.</summary>
    public const int PlaymakerMin = 30;

    /// <summary>ARAM games (Howling Abyss), remakes aside.</summary>
    public static bool IsAram(RiotMatch match) => match.Map == 12 && !match.Remake;

    /// <summary>The report for a player (by PUUID) with the game data's champion classes and legendary items, or null if they're not in it.</summary>
    public static AramReport? For(GameDataSnapshot game, RiotMatch match, string puuid, RiotTimeline? timeline = null)
    {
        var me = -1;
        for (var i = 0; i < match.Players.Count; i++)
            if (match.Players[i].Puuid == puuid) { me = i; break; }
        return me < 0 ? null : For(game, match, me, timeline);
    }

    public static AramReport For(GameDataSnapshot game, RiotMatch match, int me, RiotTimeline? timeline = null)
    {
        var tags = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Tags);
        return new AramReport(match, me, key => tags.GetValueOrDefault(key) ?? [],
            id => game.Item(id.ToString(System.Globalization.CultureInfo.InvariantCulture))?.Tier == ItemTier.Legendary, timeline);
    }

    private static readonly string[] ClassOrder = ["Tank", "Fighter", "Mage", "Assassin", "Marksman", "Support"];

    /// <param name="tagsOf">A champion's Data Dragon tags by Riot's numeric key (empty if unknown).</param>
    /// <param name="isLegendary">Whether an item (by id) is a finished legendary item.</param>
    public AramReport(RiotMatch match, int me, Func<int, IReadOnlyList<string>> tagsOf, Func<int, bool> isLegendary, RiotTimeline? timeline = null)
    {
        Match = match;
        Me = me;
        HasTimeline = timeline is not null;
        Marks = timeline is null ? null : new MapMarks(match, timeline, me);
        TimelineVersion = timeline?.V ?? 0;
        var players = match.Players;
        var mine = players[me];
        var myTeam = mine.Team;
        IEnumerable<int> Team(int team) => Enumerable.Range(0, players.Count).Where(i => players[i].Team == team);
        int Heal(RiotPlayer p) => (p.Stats?.HealOnTeammates ?? 0) + (p.Stats?.Shield ?? 0);

        AramShare Share(Func<RiotPlayer, double> value)
        {
            var total = Team(myTeam).Sum(i => value(players[i]));
            var mineValue = value(mine);
            var rank = 1 + players.Count(p => p != mine && value(p) > mineValue);
            return new AramShare(total > 0 ? mineValue / total : 0, rank);
        }
        Damage = Share(p => p.Damage);
        Taken = Share(p => p.Taken);
        Healing = Share(p => Heal(p));
        CrowdControl = Share(p => p.Stats?.Cc ?? 0);
        HealShield = Heal(mine);
        CcSeconds = mine.Stats?.Cc ?? 0;

        // Jobs: the team's most of something (healing and crowd control only past a floor).
        bool Most(Func<RiotPlayer, double> value) => Team(myTeam).All(i => players[i] == mine || value(players[i]) < value(mine)) && value(mine) > 0;
        var jobs = new List<AramJob>();
        if (Most(p => p.Damage)) jobs.Add(AramJob.Carry);
        if (Most(p => p.Taken)) jobs.Add(AramJob.Frontline);
        if (HealShield >= EnchanterMin && Most(p => Heal(p))) jobs.Add(AramJob.Enchanter);
        if (CcSeconds >= PlaymakerMin && Most(p => p.Stats?.Cc ?? 0)) jobs.Add(AramJob.Playmaker);
        Jobs = jobs;

        TeamComp Comp(int team)
        {
            var members = Team(team).Select(i => players[i]).ToList();
            var classes = ClassOrder.ToDictionary(c => c, _ => 0);
            var frontline = 0;
            foreach (var p in members)
            {
                var tags = tagsOf(p.Champion);
                if (tags.Count > 0 && classes.ContainsKey(tags[0])) classes[tags[0]]++;
                if (tags.Contains("Tank") || (tags.Count > 0 && tags[0] == "Fighter")) frontline++;
            }
            double physical = members.Sum(p => p.Stats?.Physical ?? 0), magic = members.Sum(p => p.Stats?.Magic ?? 0), trueDamage = members.Sum(p => p.Stats?.TrueDamage ?? 0);
            var all = physical + magic + trueDamage;
            return new TeamComp(team, classes, frontline, all > 0 ? physical / all : 0, all > 0 ? magic / all : 0, all > 0 ? trueDamage / all : 0);
        }
        MyComp = Comp(myTeam);
        TheirComp = Comp(players.Where(p => p.Team != myTeam).Select(p => p.Team).FirstOrDefault(300 - myTeam));

        TimeDead = mine.Stats?.TimeDead ?? 0;
        TimeDeadShare = match.Duration > 0 ? Math.Min(1, (double)TimeDead / match.Duration) : 0;
        HasAramStats = match.V >= 4;
        Snowballs = mine.Stats?.Snowballs ?? 0;
        Poros = mine.Stats?.Poros ?? 0;

        if (timeline is null)
        {
            Fights = [];
            Buildings = [];
            MyItems = (null, null);
            OthersItems = (null, null);
            return;
        }

        // Teamfights: kills in runs, two kills or more.
        bool Enemy(int p) => p >= 0 && p < players.Count && players[p].Team != myTeam;
        var fights = new List<AramFight>();
        var run = new List<RiotTimelineEvent>();
        void Close()
        {
            if (run.Count >= 2)
                fights.Add(new AramFight(run[0].T, run[^1].T, run.Count(k => Enemy(k.Victim)), run.Count(k => k.Victim >= 0 && !Enemy(k.Victim)),
                    run.Count(k => k.P == me && Enemy(k.Victim)), run.Count(k => k.Assists?.Contains(me) == true), run.Any(k => k.Victim == me)));
            run.Clear();
        }
        foreach (var kill in timeline.Events.Where(e => e.K == "kill").OrderBy(e => e.T))
        {
            if (run.Count > 0 && kill.T - run[^1].T > FightGapSeconds) Close();
            run.Add(kill);
        }
        Close();
        Fights = fights;

        // Towers and inhibitors (a building event names the team that lost it).
        Buildings = timeline.Events.Where(e => e.K == "building" && e.Building is "TOWER_BUILDING" or "INHIBITOR_BUILDING").OrderBy(e => e.T)
            .Select(e => new BuildingFall(e.T, e.Team != myTeam, e.Building == "INHIBITOR_BUILDING")).ToList();

        // The first two legendary items, an undo taking back the buy it undid.
        (int? First, int? Second) Items(int player)
        {
            var bought = new List<RiotTimelineEvent>();
            foreach (var e in timeline.Events.Where(e => e.P == player).OrderBy(e => e.T))
            {
                if (e.K == "buy" && isLegendary(e.Item)) bought.Add(e);
                else if (e.K == "undo" && bought.FindLastIndex(b => b.Item == e.Item) is var i and >= 0) bought.RemoveAt(i);
            }
            return (bought.Count > 0 ? bought[0].T : null, bought.Count > 1 ? bought[1].T : null);
        }
        MyItems = Items(me);
        var others = Enumerable.Range(0, players.Count).Where(i => i != me).Select(Items).ToList();
        double? Mean(IEnumerable<int?> values) => values.OfType<int>().ToList() is { Count: > 0 } list ? list.Average() : null;
        OthersItems = (Mean(others.Select(o => o.First)), Mean(others.Select(o => o.Second)));
    }

    public RiotMatch Match { get; }
    public int Me { get; }
    /// <summary>Built with the game's timeline (the fights, buildings and items need it); the timeline isn't kept.</summary>
    public bool HasTimeline { get; }
    public int TimelineVersion { get; }
    /// <summary>Where the player died and got takedowns (with a timeline).</summary>
    public MapMarks? Marks { get; }
    public AramShare Damage { get; }
    public AramShare Taken { get; }
    public AramShare Healing { get; }
    public AramShare CrowdControl { get; }
    public int HealShield { get; }
    public int CcSeconds { get; }
    public IReadOnlyList<AramJob> Jobs { get; }
    public TeamComp MyComp { get; }
    public TeamComp TheirComp { get; }
    public int TimeDead { get; }
    public double TimeDeadShare { get; }
    /// <summary>The game has snowball and poro figures (format 4).</summary>
    public bool HasAramStats { get; }
    public int Snowballs { get; }
    public int Poros { get; }
    public IReadOnlyList<AramFight> Fights { get; }
    public int FightsWon => Fights.Count(f => f.Won);
    public int FightsLost => Fights.Count(f => f.Lost);
    public int FightsIn => Fights.Count(f => f.InOnIt);
    public IReadOnlyList<BuildingFall> Buildings { get; }
    public int TowersTaken => Buildings.Count(b => b.Ours && !b.Inhibitor);
    public int TowersLost => Buildings.Count(b => !b.Ours && !b.Inhibitor);
    public int InhibitorsTaken => Buildings.Count(b => b.Ours && b.Inhibitor);
    public int InhibitorsLost => Buildings.Count(b => !b.Ours && b.Inhibitor);
    /// <summary>When the player finished their first and second legendary items (seconds).</summary>
    public (int? First, int? Second) MyItems { get; }
    /// <summary>Everyone else's average for their first and second (seconds).</summary>
    public (double? First, double? Second) OthersItems { get; }
}

/// <summary>A champion's ARAM games: how many, how many won.</summary>
public sealed record AramChampion(int Champion, int Games, int Wins)
{
    public double WinRate => Games == 0 ? 0 : (double)Wins / Games;
}

/// <summary>Games and wins in a bucket (a comp kind).</summary>
public sealed record AramBucket(string Key, int Games, int Wins)
{
    public double WinRate => Games == 0 ? 0 : (double)Wins / Games;
}

/// <summary>
/// ARAM over many games: average damage and damage-taken shares, deaths and time dead, the jobs, snowballs and poros
/// (from the games that have them), the teamfights (from the games with timelines), the win rate by your team's
/// frontline and damage mix, the champions you did best and worst on, and your damage share game by game.
/// </summary>
public sealed class AramTrends
{
    /// <summary>A champion needs this many games to be among the best or worst.</summary>
    public const int MinChampionGames = 2;

    public AramTrends(IReadOnlyList<AramReport> reports)
    {
        Games = reports.Count;
        Wins = reports.Count(r => r.Match.Players[r.Me].Win);
        DamageShare = Average(reports.Select(r => r.Damage.Share));
        TakenShare = Average(reports.Select(r => r.Taken.Share));
        DeathsPerGame = Average(reports.Select(r => (double)r.Match.Players[r.Me].Deaths));
        TimeDeadShare = Average(reports.Select(r => r.TimeDeadShare));
        JobCounts = Enum.GetValues<AramJob>().ToDictionary(j => j, j => reports.Count(r => r.Jobs.Contains(j)));
        var aram = reports.Where(r => r.HasAramStats).ToList();
        StatGames = aram.Count;
        SnowballsPerGame = Average(aram.Select(r => (double)r.Snowballs));
        PorosPerGame = Average(aram.Select(r => (double)r.Poros));
        var timed = reports.Where(r => r.HasTimeline).ToList();
        TimelineGames = timed.Count;
        var fights = timed.SelectMany(r => r.Fights).ToList();
        Fights = fights.Count;
        FightsWon = fights.Count == 0 ? double.NaN : (double)fights.Count(f => f.Won) / fights.Count;
        FightsIn = fights.Count == 0 ? double.NaN : (double)fights.Count(f => f.InOnIt) / fights.Count;
        FirstItemLead = Average(timed.Where(r => r.MyItems.First is not null && r.OthersItems.First is not null)
            .Select(r => r.OthersItems.First!.Value - r.MyItems.First!.Value));

        static string FrontlineKey(int n) => n >= 3 ? "3+" : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ByFrontline = new[] { "0", "1", "2", "3+" }.Select(k =>
        {
            var games = reports.Where(r => FrontlineKey(r.MyComp.Frontline) == k).ToList();
            return new AramBucket(k, games.Count, games.Count(r => r.Match.Players[r.Me].Win));
        }).ToList();
        var mixed = reports.Where(r => r.MyComp.Physical + r.MyComp.Magic > 0).ToList();
        ByMix = Enum.GetValues<AramMix>().Select(m =>
        {
            var games = mixed.Where(r => r.MyComp.Mix == m).ToList();
            return new AramBucket(m.ToString(), games.Count, games.Count(r => r.Match.Players[r.Me].Win));
        }).ToList();

        var champions = reports.GroupBy(r => r.Match.Players[r.Me].Champion)
            .Select(g => new AramChampion(g.Key, g.Count(), g.Count(r => r.Match.Players[r.Me].Win)))
            .Where(c => c.Games >= MinChampionGames).ToList();
        Best = champions.Where(c => c.WinRate > 0.5).OrderByDescending(c => c.WinRate).ThenByDescending(c => c.Games).Take(3).ToList();
        Worst = champions.Where(c => c.WinRate < 0.5).OrderBy(c => c.WinRate).ThenByDescending(c => c.Games).Take(3).ToList();
        DamageShares = reports.OrderBy(r => r.Match.Start).Select(r => (r.Match.StartedAt, r.Damage.Share)).ToList();
    }

    public int Games { get; }
    public int Wins { get; }
    public double DamageShare { get; }
    public double TakenShare { get; }
    public double DeathsPerGame { get; }
    public double TimeDeadShare { get; }
    public IReadOnlyDictionary<AramJob, int> JobCounts { get; }
    /// <summary>Games with snowball and poro figures (format 4).</summary>
    public int StatGames { get; }
    public double SnowballsPerGame { get; }
    public double PorosPerGame { get; }
    public int TimelineGames { get; }
    public int Fights { get; }
    public double FightsWon { get; }
    public double FightsIn { get; }
    /// <summary>Seconds sooner than everyone else's average that the first legendary was finished, on average.</summary>
    public double FirstItemLead { get; }
    /// <summary>Win rate by your team's frontline (0, 1, 2, 3+).</summary>
    public IReadOnlyList<AramBucket> ByFrontline { get; }
    /// <summary>Win rate by your team's damage mix (Physical, Mixed, Magic), from games with damage figures.</summary>
    public IReadOnlyList<AramBucket> ByMix { get; }
    public IReadOnlyList<AramChampion> Best { get; }
    public IReadOnlyList<AramChampion> Worst { get; }
    /// <summary>Your share of your team's damage game by game, oldest first.</summary>
    public IReadOnlyList<(DateTimeOffset At, double Share)> DamageShares { get; }

    private static double Average(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? double.NaN : list.Average();
    }
}
