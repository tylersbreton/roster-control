using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// League client integration (Windows): the Draft page follows a champ select in the League client on this PC. Off by
/// default; the first launch with it asks once. Read only: nothing is sent to the client.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string LeagueClientKey = "leagueClient.enabled";
    private readonly ILeagueClient _client;

    /// <summary>The champ select whose "Track it?" was answered (or whose toast was clicked): it isn't offered again.</summary>
    private int _answeredSession;

    /// <summary>The champ select whose toast was shown off the Draft page.</summary>
    private int _toastedSession;

    /// <summary>The champ select the Draft page follows (0: none).</summary>
    private int _trackedSession;

    /// <summary>False on phones and tablets: Settings hides the option.</summary>
    public bool LeagueClientSupported => _client.IsSupported;

    /// <summary>Settings → League client integration (off by default).</summary>
    [ObservableProperty]
    private bool _leagueClientEnabled;

    private void InitLeagueClient()
    {
        var enabled = _client.IsSupported && _preferences.Get<bool?>(LeagueClientKey, null) == true;
        // The field, not the property: the saved setting isn't written back at startup.
#pragma warning disable MVVMTK0034
        _leagueClientEnabled = enabled;
#pragma warning restore MVVMTK0034
        _client.Changed += (_, _) => _ = OnLeagueClientChangedAsync();
        _client.GameEnded += (_, _) => OnGameEnded();
        if (enabled) _client.SetEnabled(true);
    }

    partial void OnLeagueClientEnabledChanged(bool value)
    {
        _preferences.Set<bool?>(LeagueClientKey, value);
        _client.SetEnabled(value);
        if (!value && Draft is { IsTracking: true } draft) draft.ClientEnded(stopped: true);
        // The overlays page says whether your champion can show.
        Overlays?.OnOverlayDataChanged();
    }

    private async Task OnLeagueClientChangedAsync()
    {
        if (Draft is not { } draft) return;
        var state = _client.Current;
        if (state is null)
        {
            if (draft.IsTracking) draft.ClientEnded(stopped: false);
            _trackedSession = 0;
            return;
        }
        if (_trackedSession == state.Session)
        {
            if (draft.IsTracking) draft.ApplyClient(state);
            return;
        }
        if (_answeredSession == state.Session) return;
        if (CurrentSection == Section.Draft)
        {
            await OfferLeagueClientDraftAsync();
        }
        else if (_toastedSession != state.Session)
        {
            _toastedSession = state.Session;
            var session = state.Session;
            ShowToast(L.T("Champ select started in the League client."), ToastKind.Info, L.T("Open Draft"), async () =>
            {
                _answeredSession = session;
                await NavigateAsync(Section.Draft);
                TrackLeagueClient(session);
            });
        }
    }

    /// <summary>On the Draft page: asks whether to follow the champ select under way (once per champ select).</summary>
    private async Task OfferLeagueClientDraftAsync()
    {
        if (_client.Current is not { } state || Draft is not { } draft) return;
        if (_trackedSession == state.Session || _answeredSession == state.Session || Dialog is not null) return;
        _answeredSession = state.Session;
        var track = await ConfirmAsync(L.T("Draft detected"),
            L.T("A champ select started in the League client. Track it here? Picks, bans and roles fill in as they happen, replacing the draft on this page."),
            L.T("Track it"), danger: false, cancelText: L.T("Not now"));
        if (track) TrackLeagueClient(state.Session);
    }

    private void TrackLeagueClient(int session)
    {
        if (Draft is not { } draft) return;
        if (_client.Current is not { } state || state.Session != session)
        {
            ShowToast(L.T("That champ select has ended."));
            return;
        }
        _trackedSession = session;
        draft.TrackClient(state);
    }

    /// <summary>After the pages are rebuilt (new patch, language): the new Draft page keeps following the champ select.</summary>
    private void HookDraftToLeagueClient()
    {
        if (Draft is not { } draft) return;
        draft.ClientTrackingStopped += (_, _) => _trackedSession = 0;
        if (_trackedSession != 0 && _client.Current is { } state && state.Session == _trackedSession) draft.TrackClient(state);
    }

    /// <summary>The first launch with this setting (Windows): asks whether to turn it on, after What's new.</summary>
    private void AskAboutLeagueClientOnce()
    {
        if (!_client.IsSupported || _preferences.Get<bool?>(LeagueClientKey, null) is not null) return;
        DispatcherTimer.RunOnce(() => _ = AskAboutLeagueClientAsync(), TimeSpan.FromSeconds(1));
    }

    private async Task AskAboutLeagueClientAsync()
    {
        if (_preferences.Get<bool?>(LeagueClientKey, null) is not null) return;
        if (WhatsNew is not null || Dialog is not null || IsLoading)
        {
            DispatcherTimer.RunOnce(() => _ = AskAboutLeagueClientAsync(), TimeSpan.FromSeconds(1));
            return;
        }
        var on = await ConfirmAsync(L.T("Sync drafts from the League client?"),
            L.T("Roster Control can read your champ select from the League client on this PC, so the Draft page fills in picks, bans and roles by itself. It only reads: it never clicks or changes anything in the client, and nothing leaves this PC. You can change this any time in Settings."),
            L.T("Turn on"), danger: false, cancelText: L.T("Not now"));
        _preferences.Set<bool?>(LeagueClientKey, on);
        LeagueClientEnabled = on;
    }
}
