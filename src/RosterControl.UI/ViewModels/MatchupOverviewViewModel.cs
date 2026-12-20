using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// A lane matchup at a glance, shown on the Lane matchup page and in the quick look's Enemy tab. With one champion: its
/// abilities (cooldown at every rank, cost, range) and base stats at a level. With two (yours and theirs): the same side
/// by side, the higher stat marked. Also each ultimate's ranks (6, 11 and 16) and your matchup notes.
/// </summary>
public sealed partial class MatchupOverviewViewModel : ObservableObject
{
    private readonly IShell _shell;
    private readonly string _levelKey;
    private int _version;
    private Side? _mine;
    private Side? _theirs;

    public MatchupOverviewViewModel(IShell shell, string levelKey)
    {
        _shell = shell;
        _levelKey = levelKey;
        _level = Math.Clamp(shell.Preferences.Get(levelKey, 1), 1, ChampionMath.MaxLevel);
    }

    private GameDataSnapshot Game => _shell.Game;

    /// <summary>One champion's loaded data.</summary>
    private sealed record Side(ChampionInfo Champion, ChampionAbilities? Abilities, AbilityNumbers? Numbers);

    // ── Who's shown ────────────────────────────────────────────────────────────────────────────────

    public ChampionInfo? Mine => _mine?.Champion;
    public ChampionInfo? Theirs => _theirs?.Champion;
    public bool HasAny => _mine is not null || _theirs is not null;
    public bool IsComparing => _mine is not null && _theirs is not null;
    public bool IsSingle => HasAny && !IsComparing;

    /// <summary>The only champion, when one is picked.</summary>
    private ChampionInfo? Only => IsSingle ? (Mine ?? Theirs) : null;

    public string OnlyName => Only?.Name ?? "";
    public string OnlyTitle => Only?.Title ?? "";
    public string? OnlyPortraitUrl => Portrait(Only);
    public string MineName => Mine?.Name ?? "";
    public string TheirsName => Theirs?.Name ?? "";
    public string? MinePortraitUrl => Portrait(Mine);
    public string? TheirsPortraitUrl => Portrait(Theirs);
    public string VersusText => IsComparing ? L.F("{0} vs {1}", MineName, TheirsName) : "";

    private string? Portrait(ChampionInfo? c) => c is null ? null : AssetUrls.ChampionSquare(Game.Version, c.ImageFile);

    /// <summary>Shows <paramref name="mineId"/> against <paramref name="theirsId"/>; either may be null.</summary>
    public async Task ShowAsync(string? mineId, string? theirsId)
    {
        var mine = Game.Champion(mineId);
        var theirs = Game.Champion(theirsId);
        if (mine is not null && theirs is not null && mine.Id == theirs.Id) mine = null;
        var version = ++_version;
        // Keep what's loaded for a champion that stays; the rest fills in as it arrives.
        _mine = mine is null ? null : _mine?.Champion.Id == mine.Id ? _mine : new Side(mine, null, null);
        _theirs = theirs is null ? null : _theirs?.Champion.Id == theirs.Id ? _theirs : new Side(theirs, null, null);
        NotifyChampions();
        Update();
        await LoadNotesAsync(version);

        var loads = new[] { _mine, _theirs }.Where(s => s is not null && (s.Abilities is null || s.Numbers is null))
            .Select(s => LoadAsync(s!.Champion)).ToList();
        if (loads.Count == 0) return;
        var loaded = await Task.WhenAll(loads);
        if (version != _version) return;
        foreach (var side in loaded)
        {
            if (_mine?.Champion.Id == side.Champion.Id) _mine = side;
            if (_theirs?.Champion.Id == side.Champion.Id) _theirs = side;
        }
        Update();
    }

    private async Task<Side> LoadAsync(ChampionInfo champion)
    {
        var abilities = Safe(_shell.GameData.GetAbilitiesAsync(champion.Id, CancellationToken.None));
        var numbers = Safe(_shell.GameData.GetAbilityNumbersAsync(champion.Id, CancellationToken.None));
        return new Side(champion, await abilities, await numbers);
    }

    private static async Task<T?> Safe<T>(Task<T?> task) where T : class
    {
        try { return await task; }
        catch { return null; }
    }

    private void NotifyChampions()
    {
        foreach (var name in new[]
                 {
                     nameof(Mine), nameof(Theirs), nameof(HasAny), nameof(IsComparing), nameof(IsSingle), nameof(OnlyName), nameof(OnlyTitle),
                     nameof(OnlyPortraitUrl), nameof(MineName), nameof(TheirsName), nameof(MinePortraitUrl), nameof(TheirsPortraitUrl),
                     nameof(VersusText), nameof(ShowNotes), nameof(CanEditNotes),
                 })
            OnPropertyChanged(name);
    }

    // ── Level ──────────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelText), nameof(StatsTitle))]
    private int _level;

    public string LevelText => L.F("Level {0}", Level);
    public string StatsTitle => L.F("BASE STATS AT LEVEL {0}", Level);

    partial void OnLevelChanged(int value)
    {
        if (value is < 1 or > ChampionMath.MaxLevel)
        {
            Level = Math.Clamp(value, 1, ChampionMath.MaxLevel);
            return;
        }
        _shell.Preferences.Set(_levelKey, value);
        UpdateStats();
    }

    [RelayCommand]
    private void LevelUp() => Level = Math.Min(ChampionMath.MaxLevel, Level + 1);

    [RelayCommand]
    private void LevelDown() => Level = Math.Max(1, Level - 1);

    // ── What's shown ───────────────────────────────────────────────────────────────────────────────

    /// <summary>One champion's abilities (passive first).</summary>
    [ObservableProperty] private IReadOnlyList<MatchupAbility> _singleAbilities = [];

    /// <summary>Both champions' abilities, slot by slot.</summary>
    [ObservableProperty] private IReadOnlyList<MatchupAbilityPair> _abilityPairs = [];

    [ObservableProperty] private IReadOnlyList<MatchupStatRow> _stats = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSpikes))]
    private IReadOnlyList<MatchupSpike> _spikes = [];

    public bool HasSpikes => Spikes.Count > 0;

    public bool IsLoadingAbilities => HasAny && SingleAbilities.Count == 0 && AbilityPairs.Count == 0;

    private void Update()
    {
        UpdateAbilities();
        UpdateStats();
        Spikes = new[] { _mine, _theirs }.Where(s => s is not null).Select(s => MatchupSpike.For(s!.Champion, s.Abilities, s.Numbers, Game.Version))
            .OfType<MatchupSpike>().ToList();
        OnUpdated();
    }

    /// <summary>After the champions or their data changed (riot-match-history: your games against them).</summary>
    partial void OnUpdated();

    private void UpdateAbilities()
    {
        if (IsComparing)
        {
            SingleAbilities = [];
            AbilityPairs = "PQWER".Select(slot => new MatchupAbilityPair(Ability(_mine, slot), Ability(_theirs, slot)))
                .Where(p => p.Mine is not null || p.Theirs is not null).ToList();
        }
        else
        {
            AbilityPairs = [];
            var only = _mine ?? _theirs;
            SingleAbilities = "PQWER".Select(slot => Ability(only, slot)).OfType<MatchupAbility>().ToList();
        }
        OnPropertyChanged(nameof(IsLoadingAbilities));
    }

    private static MatchupAbility? Ability(Side? side, char slot) => side?.Abilities?[slot] is { } a ? new MatchupAbility(a) : null;

    private void UpdateStats()
    {
        var level = Level;
        var mine = StatsOf(_mine, level);
        var theirs = StatsOf(_theirs, level);
        var rows = new List<MatchupStatRow>();
        if (mine is not null || theirs is not null)
        {
            void Add(string label, Func<StatsAt, double> value, Func<ChampionStats, double>? growth, int digits = 0, bool percentGrowth = false) =>
                rows.Add(MatchupStatRow.Of(label, mine is null ? null : value(mine), theirs is null ? null : value(theirs), digits,
                    growth is null ? null : (mine ?? theirs)!.Base is { } b ? growth(b) : null, percentGrowth));

            Add(L.T("Health"), s => s.Block.Health, b => b.HealthPerLevel);
            AddResource(rows, mine, theirs);
            Add(L.T("Attack damage"), s => s.Block.AttackDamage, b => b.AttackDamagePerLevel);
            Add(L.T("Attack speed"), s => s.Block.AttackSpeed, b => b.AttackSpeedPerLevel, digits: 3, percentGrowth: true);
            Add(L.T("Armor"), s => s.Block.Armor, b => b.ArmorPerLevel);
            Add(L.T("Magic resist"), s => s.Block.MagicResist, b => b.MagicResistPerLevel);
            Add(L.T("Move speed"), s => s.Block.MoveSpeed, null);
            Add(L.T("Attack range"), s => s.Block.AttackRange, null);
        }
        Stats = rows;
    }

    /// <summary>Mana, energy and the like: compared only when both use the same one.</summary>
    private static void AddResource(List<MatchupStatRow> rows, StatsAt? mine, StatsAt? theirs)
    {
        static bool Has(StatsAt? s) => s is not null && s.Block.Mana > 0;
        if (!Has(mine) && !Has(theirs)) return;
        var mineName = Has(mine) ? ResourceName(mine!.Base) : "";
        var theirsName = Has(theirs) ? ResourceName(theirs!.Base) : "";
        if (mine is null || theirs is null || mineName == theirsName)
        {
            var only = (Has(mine) ? mine : theirs)!;
            rows.Add(MatchupStatRow.Of(Has(mine) ? mineName : theirsName, Has(mine) ? mine!.Block.Mana : null, Has(theirs) ? theirs!.Block.Mana : null, 0,
                only.Base.ManaPerLevel > 0 ? only.Base.ManaPerLevel : null, false, keepMissing: mine is not null && theirs is not null));
            return;
        }
        rows.Add(MatchupStatRow.Texts(L.T("Resource"),
            Has(mine) ? $"{ChampionMath.Number(mine!.Block.Mana, 0)} {mineName}" : L.T("None"),
            Has(theirs) ? $"{ChampionMath.Number(theirs!.Block.Mana, 0)} {theirsName}" : L.T("None")));
    }

    private static string ResourceName(ChampionStats stats) => string.IsNullOrWhiteSpace(stats.Resource) ? L.T("Mana") : stats.Resource.Trim();

    private sealed record StatsAt(ChampionStats Base, ChampionStatBlock Block);

    private static StatsAt? StatsOf(Side? side, int level)
    {
        if (side?.Champion.Stats is not { } stats) return null;
        // Data Dragon reports 0 AD per level; the game file's value replaces it when known.
        if (side.Numbers?.AttackDamagePerLevel is { } growth && Math.Abs(growth - stats.AttackDamagePerLevel) > 1e-9)
            stats = stats with { AttackDamagePerLevel = growth, AttackDamageGrowthUnknown = false };
        return new StatsAt(stats, ChampionMath.Compute(stats, level, []));
    }

    // ── Notes ──────────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    private IReadOnlyList<MatchupNoteRow> _notes = [];

    public bool HasNotes => Notes.Count > 0;

    /// <summary>Notes need an opponent: yours against them, or (theirs alone) any of your champions against them.</summary>
    public bool ShowNotes => _theirs is not null;

    public bool CanEditNotes => IsComparing;

    public string NoNotesText => IsComparing ? L.F("No matchup notes for {0} against {1} yet.", MineName, TheirsName)
        : Theirs is { } t ? L.F("No matchup notes against {0} yet.", t.Name) : "";

    private async Task LoadNotesAsync(int version)
    {
        IReadOnlyList<MatchupNoteRow> notes = [];
        if (Theirs is { } theirs)
        {
            var mine = Mine;
            var all = await _shell.Repository.GetMatchupsAsync(mine?.Id);
            if (version != _version) return;
            notes = all.Where(m => string.Equals(m.OpponentId, theirs.Id, StringComparison.OrdinalIgnoreCase))
                .OrderBy(m => m.ChampionId == mine?.Id ? 0 : 1).ThenBy(m => Game.Champion(m.ChampionId)?.Name).ThenBy(m => m.Role is null ? 0 : 1).ThenBy(m => m.Role)
                .Select(m => new MatchupNoteRow(m.Kind, m.Role, m.Note, mine is null ? Game.Champion(m.ChampionId)?.Name : null))
                .ToList();
        }
        Notes = notes;
        OnPropertyChanged(nameof(NoNotesText));
    }

    /// <summary>Opens your champion's Matchups tab to add or change notes.</summary>
    [RelayCommand]
    private void EditNotes()
    {
        if (Mine is { } mine) _shell.OpenChampion(mine.Id, ChampionTab.Matchups);
    }

    /// <summary>Reloads the notes (after they may have changed elsewhere).</summary>
    public Task RefreshNotesAsync() => LoadNotesAsync(_version);
}

/// <summary>One ability: cooldown at every rank, cost and range; the full text when expanded.</summary>
public sealed partial class MatchupAbility(AbilityInfo info) : ObservableObject
{
    public AbilityInfo Info { get; } = info;
    public char Slot => Info.Slot;
    public string Key => Info.Slot.ToString();
    public bool IsPassive => Info.Slot == 'P';
    public string Name => Info.Name;
    public string IconUrl => Info.ImageUrl;
    public string Description => Info.Description;
    public IBrush Accent => Palette.Hex(Slot switch { 'P' => "#A09B8C", 'Q' => "#6FA8F5", 'W' => "#6FCB74", 'E' => "#E5C35C", _ => "#EE5A6F" });

    public string CooldownText => Cooldown(Info.CooldownText) is { Length: > 0 } cd ? L.F("Cooldown {0}", cd) : "";
    public bool HasCooldown => CooldownText.Length > 0;
    /// <summary>"Cost 50 Mana"; texts without a number ("No cost") as they are.</summary>
    public string CostText => Info.CostText.Trim() is { Length: > 0 } cost ? char.IsDigit(cost[0]) ? L.F("Cost {0}", Collapse(cost)) : cost : "";
    public bool HasCost => CostText.Length > 0;
    public string RangeText => Info.RangeText.Trim() is { Length: > 0 } range ? L.F("Range {0}", Collapse(range)) : "";
    public bool HasRange => RangeText.Length > 0;

    [ObservableProperty] private bool _isExpanded;

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    /// <summary>"10/9/8/7/6" → "10/9/8/7/6s"; "8/8/8" → "8s"; "0" → none.</summary>
    internal static string Cooldown(string text)
    {
        var series = ChampionMath.ParseSeries(text);
        if (series.Count == 0 || series.All(v => v <= 0)) return "";
        return Collapse(string.Join("/", series.Select(v => ChampionMath.Number(v, 2)))) + "s";
    }

    /// <summary>A rank series whose ranks are all the same shows once: "50/50/50 Mana" → "50 Mana".</summary>
    internal static string Collapse(string text)
    {
        var space = text.IndexOf(' ');
        var head = space < 0 ? text : text[..space];
        var parts = head.Split('/');
        return parts.Length > 1 && parts.All(p => p == parts[0]) ? parts[0] + (space < 0 ? "" : text[space..]) : text;
    }
}

/// <summary>The same slot of both champions (either may be missing while loading).</summary>
public sealed record MatchupAbilityPair(MatchupAbility? Mine, MatchupAbility? Theirs);

/// <summary>A base stat at the chosen level: one champion's value, or both with the higher one marked.</summary>
/// <param name="MineValue">Your number for the mirrored bar (NaN: a text row, no bar).</param>
public sealed record MatchupStatRow(string Label, string MineText, string TheirsText, string GrowthText, bool MineAhead, bool TheirsAhead, string DifferenceText,
    double MineValue = double.NaN, double TheirsValue = double.NaN)
{
    public bool HasBar => double.IsFinite(MineValue) && double.IsFinite(TheirsValue);
    public string ValueText => MineText.Length > 0 ? MineText : TheirsText;
    public bool HasGrowth => GrowthText.Length > 0;
    public IBrush MineBrush => MineAhead ? Palette.Hex(Palette.Good) : Neutral;
    public IBrush TheirsBrush => TheirsAhead ? Palette.Hex(Palette.Bad) : Neutral;
    public Avalonia.Media.FontWeight MineWeight => MineAhead ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal;
    public Avalonia.Media.FontWeight TheirsWeight => TheirsAhead ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal;
    public string MineDifference => MineAhead ? DifferenceText : "";
    public string TheirsDifference => TheirsAhead ? DifferenceText : "";

    private static IBrush Neutral => Palette.Hex("#C8C3B4");

    public static MatchupStatRow Of(string label, double? mine, double? theirs, int digits, double? growth, bool percentGrowth, bool keepMissing = false)
    {
        string Text(double? v) => v is { } x ? ChampionMath.Number(x, digits) : keepMissing ? "—" : "";
        var growthText = mine is null || theirs is null
            ? growth is { } g && g > 0 ? L.F("+{0} per level", percentGrowth ? ChampionMath.Number(g, 1) + "%" : ChampionMath.Number(g, g < 10 ? 2 : 0)) : ""
            : "";
        if (mine is not { } a || theirs is not { } b) return new MatchupStatRow(label, Text(mine), Text(theirs), growthText, false, false, "");
        var diff = a - b;
        var same = Math.Abs(diff) < (digits > 0 ? Math.Pow(10, -digits) / 2 : 0.5);
        var diffText = same ? "" : "+" + ChampionMath.Number(Math.Abs(diff), digits);
        // Level when the numbers read the same, so the bar never picks a side the text doesn't.
        return new MatchupStatRow(label, Text(a), Text(b), "", !same && diff > 0, !same && diff < 0, diffText, a, same ? a : b);
    }

    public static MatchupStatRow Texts(string label, string mine, string theirs) => new(label, mine, theirs, "", false, false, "");
}

/// <summary>One champion's ultimate: its ranks (at 6, 11 and 16 for most) with the cooldown and main numbers per rank.</summary>
public sealed record MatchupSpike(string ChampionName, string AbilityName, string IconUrl, string RanksText, IReadOnlyList<string> Lines)
{
    private const int MaxNumbers = 2;

    public static MatchupSpike? For(ChampionInfo champion, ChampionAbilities? abilities, AbilityNumbers? numbers, string version)
    {
        if (abilities?['R'] is not { } r) return null;
        var ranks = r.MaxRank switch
        {
            3 => L.T("Ranks at levels 6, 11 and 16"),
            4 => L.T("Ranks at levels 1, 6, 11 and 16"),
            > 0 => L.F("{0} ranks", r.MaxRank),
            _ => "",
        };
        var lines = new List<string>();
        if (MatchupAbility.Cooldown(r.CooldownText) is { Length: > 0 } cd) lines.Add(L.F("Cooldown {0}", cd));
        foreach (var value in numbers?['R'].Where(v => v.Text.Contains('/')).Take(MaxNumbers) ?? [])
            lines.Add($"{value.Label}: {value.Text}");
        return new MatchupSpike(champion.Name, r.Name, r.ImageUrl, ranks, lines);
    }

    public string Title => $"{ChampionName} · {AbilityName}";
}

/// <summary>One of your matchup notes; <paramref name="From"/> names your champion when several can appear.</summary>
public sealed record MatchupNoteRow(MatchupKind Kind, Position? Role, string Note, string? From = null)
{
    public string KindText => Kind == MatchupKind.GoodAgainst ? L.T("GOOD AGAINST") : L.T("WEAK AGAINST");
    public string RoleText => (From is { Length: > 0 } f ? f + " · " : "") + (Role is { } r ? r.DisplayName() : L.T("All roles"));
    public IBrush Accent => Palette.Hex(Kind == MatchupKind.GoodAgainst ? Palette.Good : Palette.Bad);
    public IBrush AccentSoft => Palette.Soft(Kind == MatchupKind.GoodAgainst ? Palette.Good : Palette.Bad, 0x22);
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    public string NoteText => HasNote ? Note.Trim() : L.T("No note.");
}
