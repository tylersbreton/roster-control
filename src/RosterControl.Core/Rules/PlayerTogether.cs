using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>Your saved games with another player (an opened game's player quick details): beside you and against you.</summary>
public sealed record PlayerTogether(int WithGames, int WithWins, int AgainstGames, int AgainstWins)
{
    /// <summary>Your record in <paramref name="matches"/> with <paramref name="theirPuuid"/>, remakes left out; wins are yours.</summary>
    public static PlayerTogether For(IEnumerable<RiotMatch> matches, string myPuuid, string theirPuuid)
    {
        int withGames = 0, withWins = 0, againstGames = 0, againstWins = 0;
        if (theirPuuid.Length == 0 || theirPuuid == myPuuid) return new(0, 0, 0, 0);
        foreach (var match in matches)
        {
            if (match.Remake) continue;
            RiotPlayer? me = null, them = null;
            foreach (var p in match.Players)
            {
                if (p.Puuid == myPuuid) me = p;
                else if (p.Puuid == theirPuuid) them = p;
            }
            if (me is null || them is null) continue;
            if (me.Team == them.Team) { withGames++; if (me.Win) withWins++; }
            else { againstGames++; if (me.Win) againstWins++; }
        }
        return new(withGames, withWins, againstGames, againstWins);
    }
}
