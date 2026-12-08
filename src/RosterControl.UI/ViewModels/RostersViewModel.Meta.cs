using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>OP.GG's numbers on the roster board: win-rate badges, sorting a group by them, the pool check.</summary>
public sealed partial class RostersViewModel
{
    private const string ShowWinRatesKey = "rosters.showWinRates";

    /// <summary>The newest day of OP.GG stats; null until loaded (or when there are none).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMeta))]
    private MetaIndex? _metaIndex;

    public bool HasMeta => MetaIndex is not null;

    /// <summary>Win-rate badges on the cards of groups with a role (toolbar toggle; on by default).</summary>
    [ObservableProperty]
    private bool _showWinRates;

    partial void OnMetaIndexChanged(MetaIndex? value) => NotifyMeta();

    partial void OnShowWinRatesChanged(bool value)
    {
        _shell.Preferences.Set(ShowWinRatesKey, value);
        NotifyMeta();
    }

    private void NotifyMeta()
    {
        foreach (var g in Groups) g.NotifyMeta();
    }

    /// <summary>The player's own games changed (Settings → Riot account): the cards' "your games" badges follow.</summary>
    internal void OnPlayerStatsChanged()
    {
        foreach (var g in Groups)
            foreach (var e in g.Entries) e.NotifyPlayerStats();
        RefreshSuggestions();
    }

    /// <summary>Loads the newest OP.GG day (downloaded the first time); the badges appear when it arrives.</summary>
    internal async Task LoadMetaAsync()
    {
        var meta = await _shell.GetMetaIndexAsync();
        if (!ReferenceEquals(meta, MetaIndex)) MetaIndex = meta;
    }

    // ── Pool check ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The pool check dialog for one group; null when closed.</summary>
    [ObservableProperty]
    private PoolCheckViewModel? _poolCheck;

    internal async Task OpenPoolCheckAsync(RosterGroupViewModel group)
    {
        if (group.Role is not { } role) return;
        await LoadMetaAsync();
        if (MetaIndex is not { } meta)
        {
            _shell.ShowToast(L.T("The OP.GG stats aren't available yet. Check your internet connection, then try again."), ToastKind.Warning);
            return;
        }
        var matchups = await _shell.Repository.GetMatchupsAsync();
        PoolCheck = new PoolCheckViewModel(this, group, role, meta, matchups);
    }

    [RelayCommand]
    private void ClosePoolCheck() => PoolCheck = null;
}
