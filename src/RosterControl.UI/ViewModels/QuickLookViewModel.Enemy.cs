using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The quick look's Enemy tab: pick your lane opponent for the matchup overview (<see cref="MatchupOverviewViewModel"/>):
/// their abilities, cooldowns and base stats, side by side with the champion picked above when there is one, and your
/// matchup notes. Everything is entered by you; nothing is read from the League client.
/// </summary>
public sealed partial class QuickLookViewModel
{
    private const string EnemiesKey = "quicklook.enemies";
    private const string TabKey = "quicklook.tab";
    private int _enemyVersion;
    private MatchupOverviewViewModel? _matchup;

    /// <summary>The overview shown under the opponent.</summary>
    public MatchupOverviewViewModel Matchup => _matchup ??= new MatchupOverviewViewModel(_shell, "quicklook.matchupLevel");

    /// <summary>Build tab (false) or Enemy tab (true).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBuildTab), nameof(ShowEnemyContent), nameof(ShowEnemyPicker), nameof(ShowIntro))]
    private bool _showEnemyTab;

    public bool ShowBuildTab => !ShowEnemyTab;
    public bool ShowEnemyContent => ShowEnemyTab && HasEnemy;
    public bool ShowEnemyPicker => ShowEnemyTab;

    partial void OnShowEnemyTabChanged(bool value) => _shell.Preferences.Set(TabKey, value);

    [RelayCommand]
    private void ShowBuild() => ShowEnemyTab = false;

    [RelayCommand]
    private void ShowEnemy() => ShowEnemyTab = true;

    // ── Picking the enemy ──────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    private string _enemySearch = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEnemyResults))]
    private IReadOnlyList<QuickLookResult> _enemyResults = [];

    public bool HasEnemyResults => EnemyResults.Count > 0;

    partial void OnEnemySearchChanged(string value)
    {
        var query = value.Trim();
        if (query.Length == 0)
        {
            EnemyResults = [];
            return;
        }
        var normalized = ChampionInfo.Normalize(query);
        EnemyResults = Game.Champions.Where(c => c.Matches(query) && c.Id != Champion?.Id)
            .OrderBy(c => ChampionInfo.Normalize(c.Name).StartsWith(normalized, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxResults)
            .Select(c => new QuickLookResult(c.Id, c.Name, AssetUrls.ChampionSquare(Game.Version, c.ImageFile)))
            .ToList();
    }

    [RelayCommand]
    private Task PickFirstEnemyAsync() => EnemyResults.Count > 0 ? PickEnemyAsync(EnemyResults[0]) : Task.CompletedTask;

    [RelayCommand]
    private Task PickEnemyAsync(QuickLookResult result)
    {
        EnemySearch = "";
        return ShowEnemyAsync(result.Id, remember: true);
    }

    [RelayCommand]
    private void ClearEnemy()
    {
        _enemyVersion++;
        Enemy = null;
        RememberEnemy(Champion?.Id, null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEnemy), nameof(EnemyName), nameof(EnemyTitle), nameof(EnemyPortraitUrl), nameof(ShowEnemyContent), nameof(VersusText))]
    private ChampionInfo? _enemy;

    public bool HasEnemy => Enemy is not null;
    public string EnemyName => Enemy?.Name ?? "";
    public string EnemyTitle => Enemy?.Title ?? "";
    public string? EnemyPortraitUrl => Enemy is { } c ? AssetUrls.ChampionSquare(Game.Version, c.ImageFile) : null;
    public string VersusText => Enemy is { } e ? Champion is { } c ? L.F("{0} vs {1}", c.Name, e.Name) : e.Title : "";

    /// <summary>Shows <paramref name="enemyId"/> as the opponent (of the current champion, when one is picked).</summary>
    public async Task ShowEnemyAsync(string enemyId, bool remember)
    {
        if (Game.Champion(enemyId) is not { } enemy) return;
        _enemyVersion++;
        Enemy = enemy;
        if (remember) RememberEnemy(Champion?.Id, enemy.Id);
        await Matchup.ShowAsync(Champion?.Id, enemy.Id);
    }

    /// <summary>The champion changed: show the opponent picked for it last time.</summary>
    private Task RestoreEnemyAsync(string championId)
    {
        var saved = _shell.Preferences.Get(EnemiesKey, new Dictionary<string, string>());
        if (saved.TryGetValue(championId, out var enemyId) && Game.Champion(enemyId) is not null && enemyId != championId)
            return ShowEnemyAsync(enemyId, remember: false);
        // None saved for this champion: an opponent picked with no champion stays, now against this one.
        if (Enemy is { } current && current.Id != championId && saved.GetValueOrDefault("") == current.Id)
            return ShowEnemyAsync(current.Id, remember: true);
        _enemyVersion++;
        Enemy = null;
        return Task.CompletedTask;
    }

    /// <summary>Remembers the opponent per champion ("" for no champion).</summary>
    private void RememberEnemy(string? championId, string? enemyId)
    {
        var key = championId ?? "";
        var saved = _shell.Preferences.Get(EnemiesKey, new Dictionary<string, string>());
        saved.Remove(key);
        if (enemyId is not null) saved[key] = enemyId;
        // Keep the most recent ones only (dictionary order is insertion order).
        if (saved.Count > 60) saved = saved.Skip(saved.Count - 60).ToDictionary();
        _shell.Preferences.Set(EnemiesKey, saved);
    }
}
