using System.Text;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>
/// The champion you're playing in the game under way, as the League client says (Windows only, read only): its numeric
/// key (Data Dragon "key") and the skin's number (0: the base skin; a chroma's number has no art of its own).
/// </summary>
public sealed record InGameChampion(int ChampionKey, int SkinNum);

/// <summary>A player on your team in a synced champ select, at their place in the team's pick order.</summary>
/// <param name="Slot">Their pick in your team's order, 0–4 (B1…B5 or R1…R5).</param>
/// <param name="ChampionKey">The locked-in champion's numeric key (Data Dragon "key"), or 0.</param>
/// <param name="HoverKey">The champion they're showing before locking in, or 0.</param>
/// <param name="Role">The role the client assigned them, when the queue has roles.</param>
/// <param name="IsYou">This is the player at this computer.</param>
public sealed record ChampSelectAlly(int Slot, int ChampionKey, int HoverKey, Position? Role, bool IsYou);

public enum ChampSelectTurnKind
{
    Ban,
    Pick,
}

/// <summary>Whose turn it is: a ban or a pick, by side and that side's ban or pick number (0–4).</summary>
public sealed record ChampSelectTurn(ChampSelectTurnKind Kind, DraftSide Side, int Index);

/// <summary>
/// A champ select as the League client shows it to you (Windows only, read only: RosterControl.LeagueClient). Only
/// what the player can see is here: champions, bans and your team's roles, never names.
/// </summary>
/// <param name="Session">Counts champ selects since the app started, so a new one (after a dodge, say) is told apart.</param>
/// <param name="EnemyPicks">The enemy's locked-in champions by their pick order (0 = not yet).</param>
/// <param name="AllyBans">Your team's bans in order (0 = none yet, or hidden until the bans are shown).</param>
/// <param name="Finalizing">Every pick is in; trades and swaps can still happen until the game starts.</param>
public sealed record ChampSelectState(
    int Session,
    DraftSide Side,
    IReadOnlyList<ChampSelectAlly> Allies,
    IReadOnlyList<int> EnemyPicks,
    IReadOnlyList<int> AllyBans,
    IReadOnlyList<int> EnemyBans,
    ChampSelectTurn? Turn,
    bool Finalizing)
{
    public ChampSelectAlly? You => Allies.FirstOrDefault(a => a.IsYou);

    /// <summary>Everything that's shown, as text: two states with the same signature look the same on the Draft page.</summary>
    public string Signature
    {
        get
        {
            var sb = new StringBuilder();
            sb.Append(Session).Append('|').Append(Side).Append('|').Append(Finalizing).Append('|').Append(Turn).Append('|');
            foreach (var a in Allies) sb.Append(a.Slot).Append(':').Append(a.ChampionKey).Append(':').Append(a.HoverKey).Append(':').Append(a.Role).Append(':').Append(a.IsYou).Append(',');
            sb.Append('|').AppendJoin(',', EnemyPicks).Append('|').AppendJoin(',', AllyBans).Append('|').AppendJoin(',', EnemyBans);
            return sb.ToString();
        }
    }
}
