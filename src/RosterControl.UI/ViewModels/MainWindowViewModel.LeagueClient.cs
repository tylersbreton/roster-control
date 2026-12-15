using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.Rules;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// League client integration (Windows), item by item: Draft sync (the Draft page follows a champ select), after a game
/// (new games fetched sooner, the overlays' result at once) and your champion on the overlays. The main switch is off by
/// default and the first launch asks once; the items are on unless turned off. With the main switch off or every item
/// off, the client isn't read at all. Read only: nothing is sent to the client.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string LeagueClientKey = "leagueClient.enabled";
    // One per item; missing (before 1.17, or never changed) means on, so turning the integration on keeps every item.
    private const string LeagueClientDraftKey = "leagueClient.draft";
    private const string LeagueClientAfterGameKey = "leagueClient.afterGame";
    private const string LeagueClientInGameKey = "leagueClient.inGame";
    private readonly ILeagueClient _client;

    /// <summary>The champ select whose "Track it?" was answered (or whose toast was clicked): it isn't offered again.</summary>
    private int _answeredSession;

    /// <summary>The champ select whose toast was shown off the Draft page.</summary>
    private int _toastedSession;

    /// <summary>The champ select the Draft page follows (0: none).</summary>
    private int _trackedSession;

    /// <summary>False on phones and tablets: Settings hides the option.</summary>
    public bool LeagueClientSupported => _client.IsSupported;

    /// <summary>Settings → League client integration: the main switch (off by default). Off, nothing is read.</summary>
    [ObservableProperty]
    private bool _leagueClientEnabled;

    /// <summary>Item: Draft sync (the champ select).</summary>
    [ObservableProperty]
    private bool _leagueClientDraft = true;

    /// <summary>Item: after a game (game ends and the end-of-game screen).</summary>
    [ObservableProperty]
    private bool _leagueClientAfterGame = true;

    /// <summary>Item: your champion on the overlays (the game under way).</summary>
    [ObservableProperty]
    private bool _leagueClientInGame = true;

    /// <summary>What is read from the client now: nothing with the main switch off (always off where it isn't supported).</summary>
    public LeagueClientFeatures LeagueClientFeatures =>
        !LeagueClientEnabled ? LeagueClientFeatures.None
        : (LeagueClientDraft ? LeagueClientFeatures.Draft : 0)
          | (LeagueClientAfterGame ? LeagueClientFeatures.AfterGame : 0)
          | (LeagueClientInGame ? LeagueClientFeatures.InGame : 0);

    /// <summary>Settings: the main switch is on but every item is off, so the client isn't read.</summary>
    public bool LeagueClientReadsNothing => LeagueClientEnabled && !LeagueClientDraft && !LeagueClientAfterGame && !LeagueClientInGame;

    private void InitLeagueClient()
    {
        var enabled = _client.IsSupported && _preferences.Get<bool?>(LeagueClientKey, null) == true;
        // The fields, not the properties: the saved settings aren't written back at startup.
#pragma warning disable MVVMTK0034
        _leagueClientEnabled = enabled;
        _leagueClientDraft = _preferences.Get<bool?>(LeagueClientDraftKey, null) ?? true;
        _leagueClientAfterGame = _preferences.Get<bool?>(LeagueClientAfterGameKey, null) ?? true;
        _leagueClientInGame = _preferences.Get<bool?>(LeagueClientInGameKey, null) ?? true;
#pragma warning restore MVVMTK0034
        _client.Changed += (_, _) => _ = OnLeagueClientChangedAsync();
        _client.GameEnded += (_, _) => OnGameEnded();
        var features = LeagueClientFeatures;
        if (features != LeagueClientFeatures.None) _client.SetFeatures(features);
    }

    partial void OnLeagueClientEnabledChanged(bool value)
    {
        _preferences.Set<bool?>(LeagueClientKey, value);
        ApplyLeagueClient();
    }

    partial void OnLeagueClientDraftChanged(bool value)
    {
        _preferences.Set<bool?>(LeagueClientDraftKey, value);
        ApplyLeagueClient();
    }

    partial void OnLeagueClientAfterGameChanged(bool value)
    {
        _preferences.Set<bool?>(LeagueClientAfterGameKey, value);
        ApplyLeagueClient();
    }

    partial void OnLeagueClientInGameChanged(bool value)
    {
        _preferences.Set<bool?>(LeagueClientInGameKey, value);
        ApplyLeagueClient();
    }

    /// <summary>Tells the client what to read now (None: stop) and updates what depended on an item turned off.</summary>
    private void ApplyLeagueClient()
    {
        var features = LeagueClientFeatures;
        _client.SetFeatures(features);
        if (!features.HasFlag(LeagueClientFeatures.Draft) && Draft is { IsTracking: true } draft) draft.ClientEnded(stopped: true);
        OnPropertyChanged(nameof(LeagueClientFeatures));
        OnPropertyChanged(nameof(LeagueClientReadsNothing));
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
        var on = await ConfirmAsync(L.T("Turn on League client integration?"),
            L.T("Roster Control can read the League client on this PC: the Draft page fills in picks, bans and roles by itself, your new games come in as soon as they end, and the stream overlays show your result and champion. It only reads: it never clicks or changes anything in the client, and nothing it reads goes over the internet. In Settings you can choose which of these it reads, or turn it off."),
            L.T("Turn on"), danger: false, cancelText: L.T("Not now"));
        _preferences.Set<bool?>(LeagueClientKey, on);
        LeagueClientEnabled = on;
    }
}
