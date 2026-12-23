using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>Games and wins in one group (a weekday, a role, a champion…).</summary>
public sealed record Bucket<TKey>(TKey Key, int Games, int Wins)
{
    public int Losses => Games - Wins;
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
}

/// <summary>A champion's games: record, KDA and CS per minute.</summary>
public sealed record ChampionPerformance(int Champion, int Games, int Wins, double Kda, double CsPerMinute)
{
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
}

/// <summary>
/// A player who was on the player's team in several games (or, for <see cref="PlayerInsights.Rivals"/>, on the other
/// team): their Riot ID as of the newest of them, the games and the player's wins, when last, and the champions they
/// played most (Riot keys); and their own numbers in those games: KDA, share of their team's damage, the role they
/// played most.
/// </summary>
public sealed record Teammate(string Puuid, string Name, string Tag, int Games, int Wins, DateTimeOffset LastPlayed, IReadOnlyList<int> Champions)
{
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
    public string RiotId => Tag.Length == 0 ? Name : $"{Name}#{Tag}";
    /// <summary>(Kills + assists) / deaths over these games (deaths at least 1).</summary>
    public double Kda { get; init; } = double.NaN;
    /// <summary>Their share of their team's damage to champions, on average; NaN without damage.</summary>
    public double DamageShare { get; init; } = double.NaN;
    /// <summary>The role they played most (null in ARAM).</summary>
    public Position? Role { get; init; }
}

/// <summary>
/// An enemy champion (any role) across the player's games: games against it and the player's wins, its KDA and share of
/// its team's damage, the role it was played in most, and (from the games with a timeline) how often it killed the player.
/// </summary>
public sealed record Nemesis(int Champion, int Games, int Wins, double Kda, double DamageShare, Position? Role, double KillsOnYou, int TimelineGames)
{
    public int Losses => Games - Wins;
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
}

/// <summary>The win rate over the last few games, at one game.</summary>
public sealed record FormPoint(DateTimeOffset At, double WinRate, int Window);

/// <summary>
/// Patterns in the player's own games, for the Insights page and the calendar: form over time, champions, when they
/// play (weekday, time of day, game number in a sitting), roles and lane opponents. Works over however many games are
/// stored (the newest 50 a mode at first; the whole season once that's fetched). Remakes are left out; times are local.
/// </summary>
public sealed class PlayerInsights
{
    /// <summary>A break longer than this between games starts a new sitting.</summary>
    public static readonly TimeSpan SessionGap = TimeSpan.FromHours(1);

    private readonly string _puuid;
    private readonly TimeZoneInfo _zone;

    /// <param name="filter">Which games count (a queue, or Summoner's Rift, or ARAM).</param>
    public PlayerInsights(RiotHistory history, Func<RiotMatch, bool> filter, TimeZoneInfo? zone = null)
    {
        _puuid = history.Account?.Puuid ?? "";
        _zone = zone ?? TimeZoneInfo.Local;
        Games = history.Matches
            .Where(m => !m.Remake && filter(m) && m.Player(_puuid) is not null)
            .OrderBy(m => m.Start)
            .Select(m => (m, m.Player(_puuid)!))
            .ToList();
    }

    /// <summary>The games that count, oldest first.</summary>
    public IReadOnlyList<(RiotMatch Match, RiotPlayer Me)> Games { get; }

    public int Wins => Games.Count(g => g.Me.Win);

    private DateTime Local(RiotMatch m) => TimeZoneInfo.ConvertTime(m.StartedAt, _zone).DateTime;

    /// <summary>The win rate over the last <paramref name="window"/> games, at each game (from the fifth, while there are fewer).</summary>
    public IReadOnlyList<FormPoint> Form(int window = 20)
    {
        var points = new List<FormPoint>();
        for (var i = 4; i < Games.Count; i++)
        {
            var from = Math.Max(0, i - window + 1);
            var span = i - from + 1;
            var wins = 0;
            for (var j = from; j <= i; j++) if (Games[j].Me.Win) wins++;
            points.Add(new FormPoint(Games[i].Match.StartedAt, (double)wins / span, span));
        }
        return points;
    }

    /// <summary>Games and wins a week (weeks start on Monday), oldest first, including weeks without games between.</summary>
    public IReadOnlyList<Bucket<DateOnly>> Weeks()
    {
        if (Games.Count == 0) return [];
        static DateOnly Monday(DateTime d) => DateOnly.FromDateTime(d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)));
        var byWeek = Games.GroupBy(g => Monday(Local(g.Match))).ToDictionary(g => g.Key, g => (g.Count(), g.Count(x => x.Me.Win)));
        var weeks = new List<Bucket<DateOnly>>();
        for (var w = byWeek.Keys.Min(); w <= byWeek.Keys.Max(); w = w.AddDays(7))
        {
            var (games, wins) = byWeek.GetValueOrDefault(w);
            weeks.Add(new Bucket<DateOnly>(w, games, wins));
        }
        return weeks;
    }

    /// <summary>Games and wins on each day that had games (the calendar).</summary>
    public IReadOnlyDictionary<DateOnly, Bucket<DateOnly>> Days() =>
        Games.GroupBy(g => DateOnly.FromDateTime(Local(g.Match)))
            .ToDictionary(g => g.Key, g => new Bucket<DateOnly>(g.Key, g.Count(), g.Count(x => x.Me.Win)));

    /// <summary>Monday to Sunday.</summary>
    public IReadOnlyList<Bucket<DayOfWeek>> Weekdays()
    {
        DayOfWeek[] order = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];
        return order.Select(d => Count(d, g => Local(g.Match).DayOfWeek == d)).ToList();
    }

    /// <summary>Six four-hour stretches of the day, by when the game started: 0 (midnight–4) to 5 (8 PM–midnight).</summary>
    public IReadOnlyList<Bucket<int>> TimesOfDay() => Enumerable.Range(0, 6).Select(b => Count(b, g => Local(g.Match).Hour / 4 == b)).ToList();

    /// <summary>
    /// Game number in a sitting (games less than <see cref="SessionGap"/> apart): 1, 2, 3, 4, and 5 for the fifth and later.
    /// </summary>
    public IReadOnlyList<Bucket<int>> SessionGames()
    {
        var games = new int[6];
        var wins = new int[6];
        foreach (var session in Sessions())
            for (var i = 0; i < session.Count; i++)
            {
                var n = Math.Min(5, i + 1);
                games[n]++;
                if (session[i].Me.Win) wins[n]++;
            }
        return Enumerable.Range(1, 5).Select(n => new Bucket<int>(n, games[n], wins[n])).ToList();
    }

    /// <summary>The sittings: each one's games (oldest first). The last is the current one if it's still going.</summary>
    public IReadOnlyList<IReadOnlyList<(RiotMatch Match, RiotPlayer Me)>> Sessions()
    {
        var sessions = new List<List<(RiotMatch, RiotPlayer)>>();
        foreach (var g in Games)
        {
            var last = sessions.LastOrDefault()?.Last().Item1;
            if (last is null || g.Match.StartedAt - last.StartedAt.AddSeconds(last.Duration) > SessionGap) sessions.Add([]);
            sessions[^1].Add(g);
        }
        return sessions;
    }

    /// <summary>Summoner's Rift roles, in role order (roles without games left out).</summary>
    public IReadOnlyList<Bucket<Position>> Roles() =>
        PositionInfo.All.Select(r => Count(r, g => g.Me.Role == r)).Where(b => b.Games > 0).ToList();

    /// <summary>Each champion played, most games first.</summary>
    public IReadOnlyList<ChampionPerformance> Champions() =>
        Games.GroupBy(g => g.Me.Champion).Select(g =>
        {
            var kills = g.Sum(x => x.Me.Kills + x.Me.Assists);
            var deaths = g.Sum(x => x.Me.Deaths);
            var minutes = g.Sum(x => x.Match.Duration) / 60.0;
            return new ChampionPerformance(g.Key, g.Count(), g.Count(x => x.Me.Win), (double)kills / Math.Max(1, deaths),
                minutes > 0 ? g.Sum(x => x.Me.Cs) / minutes : 0);
        }).OrderByDescending(c => c.Games).ThenByDescending(c => c.Wins).ToList();

    /// <summary>Lane opponents by champion (Summoner's Rift), most games first.</summary>
    public IReadOnlyList<Bucket<int>> Opponents() =>
        Games.Select(g => (g.Me, Opponent: GameRecaps.Opponent(g.Match, g.Me))).Where(x => x.Opponent is not null)
            .GroupBy(x => x.Opponent!.Champion)
            .Select(g => new Bucket<int>(g.Key, g.Count(), g.Count(x => x.Me.Win)))
            .OrderByDescending(b => b.Games).ThenByDescending(b => b.Wins).ToList();

    /// <summary>
    /// Players on the player's team in at least <paramref name="atLeast"/> of these games, most games first. Players who
    /// had their Riot ID removed (shown as "Removed by user") are left out: they can't be told apart.
    /// </summary>
    public IReadOnlyList<Teammate> Teammates(int atLeast = 2) =>
        Games.SelectMany(g => g.Match.Players
                .Where(p => p.Team == g.Me.Team && p.Puuid.Length > 0 && p.Puuid != _puuid && !p.Removed)
                .Select(p => (g.Match, g.Me, Mate: p)))
            .GroupBy(x => x.Mate.Puuid)
            .Where(g => g.Count() >= atLeast)
            .Select(g => Person(g.Key, g.Select(x => (x.Match, x.Me, x.Mate)).ToList()))
            .OrderByDescending(t => t.Games).ThenByDescending(t => t.Wins).ThenByDescending(t => t.LastPlayed)
            .ToList();

    /// <summary>
    /// Players on the other team in at least <paramref name="atLeast"/> of these games, most games first; the wins are
    /// the player's. Removed players are left out, as in <see cref="Teammates"/>.
    /// </summary>
    public IReadOnlyList<Teammate> Rivals(int atLeast = 2) =>
        Games.SelectMany(g => g.Match.Players
                .Where(p => p.Team != g.Me.Team && p.Puuid.Length > 0 && p.Puuid != _puuid && !p.Removed)
                .Select(p => (g.Match, g.Me, Mate: p)))
            .GroupBy(x => x.Mate.Puuid)
            .Where(g => g.Count() >= atLeast)
            .Select(g => Person(g.Key, g.Select(x => (x.Match, x.Me, x.Mate)).ToList()))
            .OrderByDescending(t => t.Games).ThenBy(t => t.Wins).ThenByDescending(t => t.LastPlayed)
            .ToList();

    private static Teammate Person(string puuid, IReadOnlyList<(RiotMatch Match, RiotPlayer Me, RiotPlayer Mate)> games)
    {
        var newest = games.MaxBy(x => x.Match.Start);
        return new Teammate(puuid, newest.Mate.Name, newest.Mate.Tag, games.Count, games.Count(x => x.Me.Win), newest.Match.StartedAt,
            games.GroupBy(x => x.Mate.Champion).OrderByDescending(c => c.Count()).Select(c => c.Key).Take(3).ToList())
        {
            Kda = (double)games.Sum(x => x.Mate.Kills + x.Mate.Assists) / Math.Max(1, games.Sum(x => x.Mate.Deaths)),
            DamageShare = Average(games.Select(x => Share(x.Match, x.Mate))),
            Role = games.Where(x => x.Mate.Role is not null).GroupBy(x => x.Mate.Role).OrderByDescending(r => r.Count()).Select(r => r.Key).FirstOrDefault(),
        };
    }

    /// <summary>A player's share of their team's damage to champions; NaN when the team did none.</summary>
    private static double Share(RiotMatch match, RiotPlayer player)
    {
        var team = match.Players.Where(p => p.Team == player.Team).Sum(p => (double)p.Damage);
        return team > 0 ? player.Damage / team : double.NaN;
    }

    private static double Average(IEnumerable<double> values)
    {
        var finite = values.Where(double.IsFinite).ToList();
        return finite.Count == 0 ? double.NaN : finite.Average();
    }

    /// <summary>
    /// Enemy champions in any role faced in at least <paramref name="atLeast"/> games, the ones the player loses to most
    /// first (lowest win rate, then most games). <paramref name="killers"/>: for a game with a timeline, the players
    /// (0-9) who killed the player at each death, for how often the champion did.
    /// </summary>
    public IReadOnlyList<Nemesis> Nemeses(Func<string, IReadOnlyList<int>?>? killers = null, int atLeast = 2) =>
        Games.SelectMany(g => g.Match.Players.Select((p, i) => (g.Match, g.Me, Enemy: p, Index: i)).Where(x => x.Enemy.Team != g.Me.Team))
            .GroupBy(x => x.Enemy.Champion)
            .Where(g => g.Count() >= atLeast)
            .Select(g =>
            {
                var list = g.ToList();
                var timed = list.Select(x => (x, Killers: killers?.Invoke(x.Match.Id))).Where(x => x.Killers is not null).ToList();
                return new Nemesis(g.Key, list.Count, list.Count(x => x.Me.Win),
                    (double)list.Sum(x => x.Enemy.Kills + x.Enemy.Assists) / Math.Max(1, list.Sum(x => x.Enemy.Deaths)),
                    Average(list.Select(x => Share(x.Match, x.Enemy))),
                    list.Where(x => x.Enemy.Role is not null).GroupBy(x => x.Enemy.Role).OrderByDescending(r => r.Count()).Select(r => r.Key).FirstOrDefault(),
                    timed.Count == 0 ? double.NaN : (double)timed.Sum(t => t.Killers!.Count(k => k == t.x.Index)) / timed.Count,
                    timed.Count);
            })
            .OrderBy(n => n.WinRate).ThenByDescending(n => n.Games).ThenBy(n => n.Champion)
            .ToList();

    /// <summary>The role a duo partner plays beside yours: the support for the ADC and back, the jungler for top and mid, mid for the jungler.</summary>
    public static Position? PartnerRole(Position? mine) => mine switch
    {
        Position.Bottom => Position.Support,
        Position.Support => Position.Bottom,
        Position.Top or Position.Middle => Position.Jungle,
        Position.Jungle => Position.Middle,
        _ => null,
    };

    /// <summary>
    /// The champions your teammate played in <paramref name="role"/> (games where you weren't in it), with your record
    /// beside each, most games first.
    /// </summary>
    public IReadOnlyList<Bucket<int>> Partners(Position role) =>
        Games.Where(g => g.Me.Role != role)
            .Select(g => (g.Me, Partner: g.Match.Players.FirstOrDefault(p => p.Team == g.Me.Team && p.Puuid != _puuid && p.Role == role)))
            .Where(x => x.Partner is not null)
            .GroupBy(x => x.Partner!.Champion)
            .Select(g => new Bucket<int>(g.Key, g.Count(), g.Count(x => x.Me.Win)))
            .OrderByDescending(b => b.Games).ThenByDescending(b => b.Wins).ToList();

    private Bucket<T> Count<T>(T key, Func<(RiotMatch Match, RiotPlayer Me), bool> where)
    {
        var games = 0;
        var wins = 0;
        foreach (var g in Games)
        {
            if (!where(g)) continue;
            games++;
            if (g.Me.Win) wins++;
        }
        return new Bucket<T>(key, games, wins);
    }
}
