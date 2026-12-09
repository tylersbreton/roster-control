using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Rules;
using RosterControl.LeagueClient;
using RosterControl.UI.Services;

namespace RosterControl.Desktop.Services;

/// <summary>The League client on this PC, read by <see cref="LeagueClientWatcher"/>; changes are passed on on the UI thread.</summary>
public sealed class DesktopLeagueClient : ILeagueClient, IDisposable
{
    private readonly LeagueClientWatcher _watcher;

    public DesktopLeagueClient(ILogger<LeagueClientWatcher> logger)
    {
        _watcher = new LeagueClientWatcher(logger);
        _watcher.Changed += state => Dispatcher.UIThread.Post(() =>
        {
            Current = state;
            Changed?.Invoke(this, EventArgs.Empty);
        });
        _watcher.GameEnded += () => Dispatcher.UIThread.Post(() => GameEnded?.Invoke(this, EventArgs.Empty));
        _watcher.GameFinished += result => Dispatcher.UIThread.Post(() => GameFinished?.Invoke(this, result));
        _watcher.InGameChanged += champion => Dispatcher.UIThread.Post(() =>
        {
            InGame = champion;
            InGameChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    public bool IsSupported => true;
    public ChampSelectState? Current { get; private set; }
    public event EventHandler? Changed;
    public event EventHandler? GameEnded;
    public event EventHandler<ClientGameResult>? GameFinished;
    public InGameChampion? InGame { get; private set; }
    public event EventHandler? InGameChanged;

    public void SetEnabled(bool enabled)
    {
        if (enabled) _watcher.Start();
        else _watcher.Stop();
    }

    public void Dispose() => _watcher.Dispose();
}
