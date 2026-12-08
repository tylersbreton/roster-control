using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>The player's own record on one champion in one mode (Summoner's Rift or ARAM, never mixed).</summary>
public sealed record PlayerChampionStats(int Games, int Wins, int Kills, int Deaths, int Assists, DateTimeOffset LastPlayed)
{
    public int Losses => Games - Wins;
    public double WinRate => Games > 0 ? (double)Wins / Games : double.NaN;

    /// <summary>(kills + assists) / deaths, with no deaths counting as one (as the client shows it).</summary>
    public double Kda => (double)(Kills + Assists) / Math.Max(1, Deaths);
}

/// <summary>The player's record with a champion against one lane opponent (same role, other team) on Summoner's Rift.</summary>
public sealed record PlayerVersus(string Opponent, Position Role, int Games, int Wins)
{
    public int Losses => Games - Wins;
}

/// <summary>
/// The player's own games (Settings → Riot account), indexed by champion: per-champion records for Summoner's Rift
/// (ranked and normal draft) and ARAM kept apart, lane matchups on the Rift, and mastery. Remakes don't count.
/// Champions are Data Dragon ids (compared without case); Riot's numeric keys are mapped with <c>championIdByKey</c>.
/// </summary>
public sealed class PlayerStatsIndex
{
    private readonly Dictionary<(string, RiotGameMode), PlayerChampionStats> _champions = new(KeyComparer.Instance);
    private readonly Dictionary<(string, RiotGameMode, Position), PlayerChampionStats> _roles = new(RoleKeyComparer.Instance);
    private readonly Dictionary<string, List<PlayerVersus>> _versus = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RiotMastery> _mastery = new(StringComparer.OrdinalIgnoreCase);

    public PlayerStatsIndex(RiotHistory history, Func<int, string?> championIdByKey)
    {
        History = history;
        var puuid = history.Account?.Puuid;
        if (puuid is null) return;
        var versus = new Dictionary<(string, string, Position), (int Games, int Wins)>(VersusComparer.Instance);
        foreach (var match in history.Matches)
        {
            if (match.Remake || RiotQueues.ModeOf(match.Queue) is not { } mode || match.Player(puuid) is not { } me) continue;
            if (championIdByKey(me.Champion) is not { } champion) continue;
            Add(_champions, (champion, mode), me, match);
            if (mode == RiotGameMode.Rift && me.Role is { } role)
            {
                Add(_roles, (champion, mode, role), me, match);
                var opponent = match.Players.FirstOrDefault(p => p.Team != me.Team && p.Role == role);
                if (opponent is not null && championIdByKey(opponent.Champion) is { } enemy)
                {
                    var key = (champion, enemy, role);
                    var (games, wins) = versus.GetValueOrDefault(key);
                    versus[key] = (games + 1, wins + (me.Win ? 1 : 0));
                }
            }
            if (mode == RiotGameMode.Rift) RiftGames++;
            else AramGames++;
        }
        foreach (var ((champion, enemy, role), (games, wins)) in versus)
        {
            if (!_versus.TryGetValue(champion, out var list)) _versus[champion] = list = [];
            list.Add(new PlayerVersus(enemy, role, games, wins));
        }
        foreach (var list in _versus.Values) list.Sort((a, b) => b.Games != a.Games ? b.Games.CompareTo(a.Games) : string.Compare(a.Opponent, b.Opponent, StringComparison.OrdinalIgnoreCase));
        foreach (var m in history.Mastery)
            if (championIdByKey(m.Champion) is { } id) _mastery[id] = m;
    }

    public RiotHistory History { get; }
    public int RiftGames { get; }
    public int AramGames { get; }

    /// <summary>The player's record on <paramref name="championId"/> in <paramref name="mode"/>, or null with no games.</summary>
    public PlayerChampionStats? Champion(string championId, RiotGameMode mode = RiotGameMode.Rift) => _champions.GetValueOrDefault((championId, mode));

    /// <summary>The player's Summoner's Rift record on <paramref name="championId"/> in one role, or null.</summary>
    public PlayerChampionStats? Champion(string championId, Position role) => _roles.GetValueOrDefault((championId, RiotGameMode.Rift, role));

    /// <summary>Lane opponents the player has faced with <paramref name="championId"/> on the Rift, most games first.</summary>
    public IReadOnlyList<PlayerVersus> Versus(string championId) => _versus.TryGetValue(championId, out var list) ? list : [];

    /// <summary>The record with <paramref name="championId"/> against <paramref name="opponentId"/> (in <paramref name="role"/>, or any).</summary>
    public PlayerVersus? Versus(string championId, string opponentId, Position? role = null)
    {
        var games = 0; var wins = 0; Position? seen = null;
        foreach (var v in Versus(championId))
        {
            if (!string.Equals(v.Opponent, opponentId, StringComparison.OrdinalIgnoreCase) || (role is { } r && v.Role != r)) continue;
            games += v.Games; wins += v.Wins; seen ??= v.Role;
        }
        return games == 0 ? null : new PlayerVersus(opponentId, role ?? seen!.Value, games, wins);
    }

    /// <summary>The role the player has played <paramref name="championId"/> in most on the Rift (ties: the latest), or null.</summary>
    public Position? MainRole(string championId) => _roles
        .Where(p => string.Equals(p.Key.Item1, championId, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(p => p.Value.Games).ThenByDescending(p => p.Value.LastPlayed)
        .Select(p => (Position?)p.Key.Item3).FirstOrDefault();

    public RiotMastery? Mastery(string championId) => _mastery.GetValueOrDefault(championId);

    /// <summary>Champions by mastery points, highest first.</summary>
    public IEnumerable<(string ChampionId, RiotMastery Mastery)> MasteryRanking() =>
        _mastery.OrderByDescending(p => p.Value.Points).Select(p => (p.Key, p.Value));

    /// <summary>Champions the player has played in <paramref name="mode"/>, most games first.</summary>
    public IEnumerable<(string ChampionId, PlayerChampionStats Stats)> Played(RiotGameMode mode) =>
        _champions.Where(p => p.Key.Item2 == mode).OrderByDescending(p => p.Value.Games).ThenByDescending(p => p.Value.LastPlayed).Select(p => (p.Key.Item1, p.Value));

    private static void Add<TKey>(Dictionary<TKey, PlayerChampionStats> map, TKey key, RiotPlayer me, RiotMatch match) where TKey : notnull
    {
        var s = map.GetValueOrDefault(key);
        map[key] = s is null
            ? new PlayerChampionStats(1, me.Win ? 1 : 0, me.Kills, me.Deaths, me.Assists, match.StartedAt)
            : new PlayerChampionStats(s.Games + 1, s.Wins + (me.Win ? 1 : 0), s.Kills + me.Kills, s.Deaths + me.Deaths, s.Assists + me.Assists,
                match.StartedAt > s.LastPlayed ? match.StartedAt : s.LastPlayed);
    }

    private sealed class KeyComparer : IEqualityComparer<(string, RiotGameMode)>
    {
        public static readonly KeyComparer Instance = new();
        public bool Equals((string, RiotGameMode) x, (string, RiotGameMode) y) => x.Item2 == y.Item2 && string.Equals(x.Item1, y.Item1, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string, RiotGameMode) k) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1), k.Item2);
    }

    private sealed class RoleKeyComparer : IEqualityComparer<(string, RiotGameMode, Position)>
    {
        public static readonly RoleKeyComparer Instance = new();
        public bool Equals((string, RiotGameMode, Position) x, (string, RiotGameMode, Position) y) =>
            x.Item2 == y.Item2 && x.Item3 == y.Item3 && string.Equals(x.Item1, y.Item1, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string, RiotGameMode, Position) k) => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1), k.Item2, k.Item3);
    }

    private sealed class VersusComparer : IEqualityComparer<(string, string, Position)>
    {
        public static readonly VersusComparer Instance = new();
        public bool Equals((string, string, Position) x, (string, string, Position) y) =>
            x.Item3 == y.Item3 && string.Equals(x.Item1, y.Item1, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Item2, y.Item2, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string, string, Position) k) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item1), StringComparer.OrdinalIgnoreCase.GetHashCode(k.Item2), k.Item3);
    }
}
