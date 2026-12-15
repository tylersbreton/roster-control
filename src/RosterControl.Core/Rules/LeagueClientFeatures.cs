namespace RosterControl.Core.Rules;

/// <summary>
/// What League client integration (Windows) may read, item by item (Settings → League client integration). Each item
/// reads only its own part of the client; <see cref="None"/> (the main switch off, or every item off) means the client
/// isn't looked for at all: no process, no lockfile, no connection.
/// </summary>
[Flags]
public enum LeagueClientFeatures
{
    None = 0,

    /// <summary>Draft sync: the champ select session (and its game's map and mode).</summary>
    Draft = 1,

    /// <summary>After a game: the game flow phase, and at the end of a game its end-of-game screen (result, line).</summary>
    AfterGame = 2,

    /// <summary>Your champion on the overlays: the game flow phase, and while a game is on, its session and your PUUID.</summary>
    InGame = 4,

    All = Draft | AfterGame | InGame,
}
