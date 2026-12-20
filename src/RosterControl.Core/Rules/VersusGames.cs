using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>Your record in some games: wins and your kills, deaths and assists.</summary>
public sealed record VersusRecord(int Games, int Wins, int Kills, int Deaths, int Assists)
{
    public static readonly VersusRecord None = new(0, 0, 0, 0, 0);

    public int Losses => Games - Wins;
    public double WinRate => Games > 0 ? (double)Wins / Games : double.NaN;

    /// <summary>(kills + assists) / deaths, with no deaths counting as one (as the client shows it).</summary>
    public double Kda => (double)(Kills + Assists) / Math.Max(1, Deaths);

    internal VersusRecord Add(RiotPlayer me) =>
        new(Games + 1, Wins + (me.Win ? 1 : 0), Kills + me.Kills, Deaths + me.Deaths, Assists + me.Assists);
}

/// <summary>One of your games against the champion.</summary>
/// <param name="InLane">On Summoner's Rift in the same role as you (your lane opponent).</param>
public sealed record VersusGame(RiotMatch Match, RiotPlayer Me, RiotPlayer Them, bool InLane);

/// <summary>
/// Your games against one champion from your match history: <see cref="Lane"/> when they were your lane opponent
/// (Summoner's Rift, same role, other team) and <see cref="All"/> whenever they were on the enemy team (any role, ARAM
/// too). With your champion given, only the games you played it.
/// </summary>
public sealed record VersusGames(VersusRecord Lane, VersusRecord All, IReadOnlyList<VersusGame> Recent)
{
    public static VersusGames Find(RiotHistory history, int theirsKey, int? mineKey = null, int recent = 5)
    {
        if (history.Account?.Puuid is not { } puuid) return new VersusGames(VersusRecord.None, VersusRecord.None, []);
        var lane = VersusRecord.None;
        var all = VersusRecord.None;
        var games = new List<VersusGame>();
        foreach (var match in history.Matches.OrderByDescending(m => m.Start))
        {
            if (match.Remake || RiotQueues.ModeOf(match.Queue) is not { } mode || match.Player(puuid) is not { } me) continue;
            if (mineKey is { } mine && me.Champion != mine) continue;
            if (match.Players.FirstOrDefault(p => p.Team != me.Team && p.Champion == theirsKey) is not { } them) continue;
            var inLane = mode == RiotGameMode.Rift && me.Role is { } role && them.Role == role;
            all = all.Add(me);
            if (inLane) lane = lane.Add(me);
            if (games.Count < recent) games.Add(new VersusGame(match, me, them, inLane));
        }
        return new VersusGames(lane, all, games);
    }
}
