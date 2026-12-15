using RosterControl.Core.Rules;
using RosterControl.UI.Services;

namespace RosterControl.UITests;

/// <summary>
/// A League client the tests drive: <see cref="Set"/> plays a champ select. Not "supported" by default, so the first-run
/// question about League client integration doesn't open over the other tests.
/// </summary>
public sealed class FakeLeagueClient : ILeagueClient
{
    public bool IsSupported { get; set; }
    public bool Enabled => Features != LeagueClientFeatures.None;
    public LeagueClientFeatures Features { get; private set; }
    public ChampSelectState? Current { get; private set; }
    public event EventHandler? Changed;
    public event EventHandler? GameEnded;

    /// <summary>Plays the end of a game (the client's end-of-game screen).</summary>
    public void EndGame() => GameEnded?.Invoke(this, EventArgs.Empty);

    public event EventHandler<ClientGameResult>? GameFinished;

    /// <summary>A game ends with the end-of-game screen showing its result.</summary>
    public void FinishGame(ClientGameResult result)
    {
        GameEnded?.Invoke(this, EventArgs.Empty);
        GameFinished?.Invoke(this, result);
    }

    public InGameChampion? InGame { get; private set; }
    public event EventHandler? InGameChanged;

    /// <summary>A game starts with <paramref name="champion"/> (null: it ended).</summary>
    public void SetInGame(InGameChampion? champion)
    {
        InGame = champion;
        InGameChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetFeatures(LeagueClientFeatures features) => Features = features;

    public void Set(ChampSelectState? state)
    {
        Current = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
