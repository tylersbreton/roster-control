using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The quick look's Enemy tab: pick your lane opponent to see their cooldowns at a level (ranks follow a typical skill
/// order for the ability they max first), their ranges and stats next to yours, and your matchup notes against them.
/// Everything is entered by you; nothing is read from the League client.
/// </summary>
public sealed partial class QuickLookViewModel
{
    private const string EnemiesKey = "quicklook.enemies";
    private const string TabKey = "quicklook.tab";
    private int _enemyVersion;
    private ChampionAbilities? _enemyAbilities;
    private ChampionAbilities? _ownAbilities;

    /// <summary>Build tab (false) or Enemy tab (true).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBuildTab), nameof(ShowEnemyContent), nameof(ShowEnemyPicker))]
    private bool _showEnemyTab;

    public bool ShowBuildTab => !ShowEnemyTab;
    public bool ShowEnemyContent => ShowEnemyTab && HasChampion && HasEnemy;
    public bool ShowEnemyPicker => ShowEnemyTab && HasChampion;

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
        if (Champion is { } c) RememberEnemy(c.Id, null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEnemy), nameof(EnemyName), nameof(EnemyTitle), nameof(EnemyPortraitUrl), nameof(ShowEnemyContent), nameof(VersusText))]
    private ChampionInfo? _enemy;

    public bool HasEnemy => Enemy is not null;
    public string EnemyName => Enemy?.Name ?? "";
    public string EnemyTitle => Enemy?.Title ?? "";
    public string? EnemyPortraitUrl => Enemy is { } c ? AssetUrls.ChampionSquare(Game.Version, c.ImageFile) : null;
    public string VersusText => Enemy is { } e && Champion is { } c ? L.F("{0} vs {1}", c.Name, e.Name) : "";

    /// <summary>Shows <paramref name="enemyId"/> as the opponent of the current champion.</summary>
    public async Task ShowEnemyAsync(string enemyId, bool remember)
    {
        if (Game.Champion(enemyId) is not { } enemy || Champion is not { } own) return;
        var version = ++_enemyVersion;
        var isNew = !ReferenceEquals(Enemy, enemy);
        Enemy = enemy;
        if (remember) RememberEnemy(own.Id, enemy.Id);
        if (isNew)
        {
            // Their max order: from your own build of that champion, if you have one; otherwise Q first.
            var builds = await _shell.Repository.GetBuildsAsync(enemy.Id);
            if (version != _enemyVersion) return;
            var max = SkillOrderRules.MaxOrder(BuildSelection.PickDefault(builds, null, b => b)?.SkillOrder);
            _maxFirst = max.Count > 0 ? max[0] : 'Q';
            NotifyMaxFirst();
        }
        _enemyAbilities = await _shell.GameData.GetAbilitiesAsync(enemy.Id, CancellationToken.None);
        if (version != _enemyVersion) return;
        _ownAbilities = await _shell.GameData.GetAbilitiesAsync(own.Id, CancellationToken.None);
        if (version != _enemyVersion) return;
        var matchups = await _shell.Repository.GetMatchupsAsync(own.Id);
        if (version != _enemyVersion) return;
        MatchupNotes = matchups.Where(m => string.Equals(m.OpponentId, enemy.Id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.Role is null ? 0 : 1).ThenBy(m => m.Role)
            .Select(m => new QuickLookMatchupNote(m.Kind, m.Role, m.Note))
            .ToList();
        UpdateEnemy();
    }

    /// <summary>The champion changed: show the opponent picked for it last time.</summary>
    private Task RestoreEnemyAsync(string championId)
    {
        var saved = _shell.Preferences.Get(EnemiesKey, new Dictionary<string, string>());
        if (saved.TryGetValue(championId, out var enemyId) && Game.Champion(enemyId) is not null) return ShowEnemyAsync(enemyId, remember: false);
        _enemyVersion++;
        Enemy = null;
        return Task.CompletedTask;
    }

    private void RememberEnemy(string championId, string? enemyId)
    {
        var saved = _shell.Preferences.Get(EnemiesKey, new Dictionary<string, string>());
        if (enemyId is null) saved.Remove(championId);
        else saved[championId] = enemyId;
        // Keep the most recent ones only (dictionary order is insertion order).
        if (saved.Count > 60) saved = saved.Skip(saved.Count - 60).ToDictionary();
        _shell.Preferences.Set(EnemiesKey, saved);
    }

    // ── Level and ranks ────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelText), nameof(StatsTitle))]
    private int _enemyLevel = 6;

    public string LevelText => L.F("Level {0}", EnemyLevel);
    public string StatsTitle => L.F("BASE STATS AT LEVEL {0}", EnemyLevel);

    partial void OnEnemyLevelChanged(int value)
    {
        if (value is < 1 or > SkillOrderRules.MaxLevel)
        {
            EnemyLevel = Math.Clamp(value, 1, SkillOrderRules.MaxLevel);
            return;
        }
        UpdateEnemy();
    }

    [RelayCommand]
    private void LevelUp() => EnemyLevel = Math.Min(SkillOrderRules.MaxLevel, EnemyLevel + 1);

    [RelayCommand]
    private void LevelDown() => EnemyLevel = Math.Max(1, EnemyLevel - 1);

    private char _maxFirst = 'Q';

    /// <summary>The basic ability the enemy maxes first (Q, W or E); the other two follow in Q, E, W order.</summary>
    public char MaxFirst => _maxFirst;

    public string MaxFirstText => string.Join(" › ", MaxOrderFor(_maxFirst));

    [RelayCommand]
    private void SetMaxFirst(string slot)
    {
        if (slot is not { Length: 1 } || slot[0] is not ('Q' or 'W' or 'E')) return;
        _maxFirst = slot[0];
        NotifyMaxFirst();
        UpdateEnemy();
    }

    public bool IsMaxQ => _maxFirst == 'Q';
    public bool IsMaxW => _maxFirst == 'W';
    public bool IsMaxE => _maxFirst == 'E';

    private void NotifyMaxFirst()
    {
        OnPropertyChanged(nameof(MaxFirst));
        OnPropertyChanged(nameof(MaxFirstText));
        OnPropertyChanged(nameof(IsMaxQ));
        OnPropertyChanged(nameof(IsMaxW));
        OnPropertyChanged(nameof(IsMaxE));
    }

    private static List<char> MaxOrderFor(char first) => new[] { first, 'Q', 'E', 'W' }.Distinct().ToList();

    // ── What's shown ───────────────────────────────────────────────────────────────────────────────

    [ObservableProperty] private IReadOnlyList<EnemyAbilityRow> _enemyAbilityRows = [];
    [ObservableProperty] private IReadOnlyList<EnemyStatRow> _enemyStats = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatchupNotes), nameof(NoMatchupNotesText))]
    private IReadOnlyList<QuickLookMatchupNote> _matchupNotes = [];

    public bool HasMatchupNotes => MatchupNotes.Count > 0;
    public string NoMatchupNotesText => Enemy is { } e && Champion is { } c ? L.F("No matchup notes for {0} against {1} yet.", c.Name, e.Name) : "";

    [ObservableProperty]
    private string _ranksText = "";

    private void UpdateEnemy()
    {
        if (Enemy is not { } enemy || Champion is not { } own)
        {
            EnemyAbilityRows = [];
            EnemyStats = [];
            return;
        }
        var level = EnemyLevel;
        var order = SkillOrderRules.Standard(MaxOrderFor(_maxFirst));
        var rows = new List<EnemyAbilityRow>();
        foreach (var ability in _enemyAbilities?.Abilities.Where(a => a.Slot != 'P') ?? [])
        {
            var rank = Math.Min(ability.MaxRank, SkillOrderRules.RankAt(order, ability.Slot, level));
            var series = ChampionMath.ParseSeries(ability.CooldownText);
            var cooldown = rank <= 0 ? L.T("Not learned") : series.Count == 0 ? L.T("No cooldown") : ChampionMath.Number(series[Math.Min(rank, series.Count) - 1], 1) + "s";
            var yours = _ownAbilities?[ability.Slot]?.RangeText ?? "";
            rows.Add(new EnemyAbilityRow(ability.Slot, ability.Name, ability.ImageUrl, rank, ability.MaxRank, cooldown, ability.CooldownText,
                ability.RangeText, yours, rank > 0 && series.Count > 0));
        }
        EnemyAbilityRows = rows;
        RanksText = L.F("Ranks at level {0} with {1} (R at 6, 11 and 16). Cooldowns before ability haste.", level, MaxFirstText);

        var stats = new List<EnemyStatRow>();
        if (enemy.Stats is { } theirs && own.Stats is { } mine)
        {
            var a = ChampionMath.Compute(theirs, level, []);
            var b = ChampionMath.Compute(mine, level, []);
            stats.Add(EnemyStatRow.Of(L.T("Attack range"), a.AttackRange, b.AttackRange));
            stats.Add(EnemyStatRow.Of(L.T("Move speed"), a.MoveSpeed, b.MoveSpeed));
            stats.Add(EnemyStatRow.Of(L.T("Health"), a.Health, b.Health));
            stats.Add(EnemyStatRow.Of(L.T("Armor"), a.Armor, b.Armor));
            stats.Add(EnemyStatRow.Of(L.T("Magic resist"), a.MagicResist, b.MagicResist));
        }
        EnemyStats = stats;
    }
}

/// <summary>One enemy ability at the chosen level: its cooldown at that rank, and its range next to yours.</summary>
public sealed record EnemyAbilityRow(char Slot, string Name, string IconUrl, int Rank, int MaxRank, string CooldownText, string AllRanksText,
    string RangeText, string YourRangeText, bool HasCooldown)
{
    public string Key => Slot.ToString();
    public string RankText => Rank <= 0 ? L.T("Not learned") : L.F("Rank {0}/{1}", Rank, MaxRank);
    public string RangeLine => RangeText.Length == 0 && YourRangeText.Length == 0 ? ""
        : L.F("Range {0} · your {1} {2}", (RangeText.Length > 0 ? RangeText : "—"), Slot, (YourRangeText.Length > 0 ? YourRangeText : "—"));
    public bool HasRangeLine => RangeLine.Length > 0;
    public string Tip => AllRanksText.Length > 0 ? L.F("{0}\nCooldown by rank: {1}", Name, AllRanksText) : Name;
    public IBrush Accent => Palette.Hex(Slot switch { 'Q' => "#6FA8F5", 'W' => "#6FCB74", 'E' => "#E5C35C", _ => "#EE5A6F" });
}

/// <summary>A base stat at the chosen level: theirs, yours and the difference.</summary>
public sealed record EnemyStatRow(string Label, string Theirs, string Yours, string Difference, IBrush DifferenceBrush)
{
    public static EnemyStatRow Of(string label, double theirs, double yours)
    {
        var diff = theirs - yours;
        var same = Math.Abs(diff) < 0.5;
        var text = same ? L.T("same") : (diff > 0 ? "+" : "−") + ChampionMath.Number(Math.Abs(diff), 0);
        // Red when they have more, green when you do.
        var brush = Palette.Hex(same ? "#A09B8C" : diff > 0 ? Palette.Bad : Palette.Good);
        return new EnemyStatRow(label, ChampionMath.Number(theirs, 0), ChampionMath.Number(yours, 0), text, brush);
    }
}

/// <summary>One of your matchup notes against the enemy.</summary>
public sealed record QuickLookMatchupNote(MatchupKind Kind, Position? Role, string Note)
{
    public string KindText => Kind == MatchupKind.GoodAgainst ? L.T("GOOD AGAINST") : L.T("WEAK AGAINST");
    public string RoleText => Role is { } r ? r.DisplayName() : L.T("All roles");
    public IBrush Accent => Palette.Hex(Kind == MatchupKind.GoodAgainst ? Palette.Good : Palette.Bad);
    public IBrush AccentSoft => Palette.Soft(Kind == MatchupKind.GoodAgainst ? Palette.Good : Palette.Bad, 0x22);
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    public string NoteText => HasNote ? Note.Trim() : L.T("No note.");
}
