using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Lane matchup page: pick your lane opponent, and optionally your own champion, for a quick overview of the matchup
/// (abilities, cooldowns and base stats; side by side when both are picked). Remembers the last pair.
/// </summary>
public sealed partial class MatchupViewModel : ObservableObject, IPage
{
    private const string MineKey = "matchup.mine";
    private const string TheirsKey = "matchup.theirs";
    private readonly IShell _shell;
    private bool _restored;

    public MatchupViewModel(IShell shell)
    {
        _shell = shell;
        Overview = new MatchupOverviewViewModel(shell, "matchup.level");
        MinePicker = new MatchupPicker(shell, this, mine: true);
        TheirsPicker = new MatchupPicker(shell, this, mine: false);
    }

    public string Title => L.T("Lane matchup");

    public MatchupOverviewViewModel Overview { get; }

    /// <summary>Your champion (optional).</summary>
    public MatchupPicker MinePicker { get; }

    /// <summary>Your lane opponent.</summary>
    public MatchupPicker TheirsPicker { get; }

    public async Task OnNavigatedToAsync()
    {
        if (!_restored)
        {
            _restored = true;
            MinePicker.Set(_shell.Game.Champion(_shell.Preferences.Get(MineKey, "")));
            TheirsPicker.Set(_shell.Game.Champion(_shell.Preferences.Get(TheirsKey, "")));
            await ShowAsync();
        }
        else await Overview.RefreshNotesAsync();
        OnShown();
    }

    /// <summary>Each time the page is opened (riot-match-history: the games against the opponent may have changed).</summary>
    partial void OnShown();

    /// <summary>Opens the page on a pair (either may be null to keep that side empty).</summary>
    public Task ShowAsync(string? mineId, string? theirsId)
    {
        _restored = true;
        MinePicker.Set(_shell.Game.Champion(mineId));
        TheirsPicker.Set(_shell.Game.Champion(theirsId));
        return Changed();
    }

    [RelayCommand]
    private Task SwapAsync()
    {
        var mine = MinePicker.Champion;
        MinePicker.Set(TheirsPicker.Champion);
        TheirsPicker.Set(mine);
        return Changed();
    }

    public bool CanSwap => MinePicker.HasChampion || TheirsPicker.HasChampion;

    internal Task Changed()
    {
        _shell.Preferences.Set(MineKey, MinePicker.Champion?.Id ?? "");
        _shell.Preferences.Set(TheirsKey, TheirsPicker.Champion?.Id ?? "");
        OnPropertyChanged(nameof(CanSwap));
        return ShowAsync();
    }

    private Task ShowAsync() => Overview.ShowAsync(MinePicker.Champion?.Id, TheirsPicker.Champion?.Id);
}

/// <summary>One side's champion search on the Lane matchup page.</summary>
public sealed partial class MatchupPicker : ObservableObject
{
    private const int MaxResults = 8;
    private readonly IShell _shell;
    private readonly MatchupViewModel _owner;

    public MatchupPicker(IShell shell, MatchupViewModel owner, bool mine)
    {
        _shell = shell;
        _owner = owner;
        IsMine = mine;
    }

    public bool IsMine { get; }
    public string Overline => IsMine ? L.T("YOUR CHAMPION") : L.T("LANE OPPONENT");
    public string Placeholder => IsMine ? L.T("Your champion (optional)…") : L.T("Their champion…");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChampion), nameof(Name), nameof(PortraitUrl), nameof(ShowSearch))]
    private ChampionInfo? _champion;

    public bool HasChampion => Champion is not null;
    public bool ShowSearch => Champion is null;
    public string Name => Champion?.Name ?? "";
    public string? PortraitUrl => Champion is { } c ? AssetUrls.ChampionSquare(_shell.Game.Version, c.ImageFile) : null;

    internal void Set(ChampionInfo? champion)
    {
        Query = "";
        Champion = champion;
    }

    [ObservableProperty] private string _query = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults))]
    private IReadOnlyList<QuickLookResult> _results = [];

    public bool HasResults => Results.Count > 0;

    partial void OnQueryChanged(string value)
    {
        var query = value.Trim();
        if (query.Length == 0)
        {
            Results = [];
            return;
        }
        var other = (IsMine ? _owner.TheirsPicker : _owner.MinePicker).Champion?.Id;
        var normalized = ChampionInfo.Normalize(query);
        Results = _shell.Game.Champions.Where(c => c.Matches(query) && c.Id != other)
            .OrderBy(c => ChampionInfo.Normalize(c.Name).StartsWith(normalized, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxResults)
            .Select(c => new QuickLookResult(c.Id, c.Name, AssetUrls.ChampionSquare(_shell.Game.Version, c.ImageFile)))
            .ToList();
    }

    [RelayCommand]
    private Task PickFirstAsync() => Results.Count > 0 ? PickAsync(Results[0]) : Task.CompletedTask;

    [RelayCommand]
    private Task PickAsync(QuickLookResult result)
    {
        Set(_shell.Game.Champion(result.Id));
        return _owner.Changed();
    }

    [RelayCommand]
    private Task ClearAsync()
    {
        Set(null);
        return _owner.Changed();
    }

    /// <summary>Opens the champion's page.</summary>
    [RelayCommand]
    private void Open()
    {
        if (Champion is { } c) _shell.OpenChampion(c.Id);
    }
}
