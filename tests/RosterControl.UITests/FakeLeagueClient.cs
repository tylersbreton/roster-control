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
    public bool Enabled { get; private set; }
    public ChampSelectState? Current { get; private set; }
    public event EventHandler? Changed;

    public void SetEnabled(bool enabled) => Enabled = enabled;

    public void Set(ChampSelectState? state)
    {
        Current = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
