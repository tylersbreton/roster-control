using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

public sealed record PriorityLegend(ChampionPriority Priority)
{
    public static IReadOnlyList<PriorityLegend> Items { get; } = PriorityInfo.All.Select(p => new PriorityLegend(p)).ToList();

    public static string IconFor(ChampionPriority p) => p switch
    {
        ChampionPriority.Main => "crown",
        ChampionPriority.Secondary => "shield-half",
        ChampionPriority.Pocket => "crosshair",
        _ => "book-open",
    };

    public string Label => Priority.Label();
    public string Description => $"{Priority}: {Priority.Description()}";
    public string Icon => IconFor(Priority);
    public IBrush Brush => Palette.Hex(Palette.PriorityHex(Priority));
}

public sealed partial class RosterEntryViewModel : ObservableObject
{
    private bool _loading = true;

    public RosterEntryViewModel(RosterGroupViewModel group, RosterEntry model, ChampionInfo champion, string version)
    {
        _group = group;
        Id = model.Id;
        Champion = champion;
        IconUrl = AssetUrls.ChampionSquare(version, champion.ImageFile);
        DragData = new ChampionDragData(champion, IconUrl, this);
        _proficiency = model.Proficiency;
        _priority = model.Priority;
        _loading = false;
    }

    public int Id { get; }
    public ChampionInfo Champion { get; }
    public string ChampionId => Champion.Id;
    public string Name => Champion.Name;
    public string IconUrl { get; }
    public ChampionDragData DragData { get; }
    public static IReadOnlyList<ChampionPriority> PriorityChoices => PriorityInfo.All;

    [ObservableProperty]
    private RosterGroupViewModel _group;

    partial void OnGroupChanged(RosterGroupViewModel value) => NotifyMeta();

    // ── OP.GG win rate in the group's role ─────────────────────────────────────────────────────────

    private MetaStat? MetaStat => Group.Role is { } role ? Group.Owner.MetaIndex?.Stat(ChampionId, role) : null;

    /// <summary>OP.GG's win rate in the group's role; null for groups without a role or champions without numbers.</summary>
    public double? WinRate => MetaStat?.WinRate;

    public bool ShowWinRate => Group.Owner.ShowWinRates && MetaStat is not null;
    public string WinRateText => MetaStat is { } s ? (s.Estimated ? "≈" : "") + MetaFormat.Percent(s.WinRate) : "";
    public IBrush WinRateBrush => MetaFormat.Brush(MetaStat?.WinRate ?? 0.5);

    public string WinRateTip => MetaStat is { } s && Group.Owner.MetaIndex is { } meta
        ? L.F("{0} wins {1} of {2:N0} {3} games ({4})", Name, MetaFormat.Percent(s.WinRate), s.Games, s.Position.DisplayName(), MetaFormat.Source(meta)) +
          (s.Estimated ? L.T(". OP.GG publishes no stats for this role, so this is worked out from its matchups.") : ".") +
          L.T("\nClick for the Meta tab.")
        : "";

    internal void NotifyMeta()
    {
        NotifyPlayerStats();
        OnPropertyChanged(nameof(WinRate));
        OnPropertyChanged(nameof(ShowWinRate));
        OnPropertyChanged(nameof(WinRateText));
        OnPropertyChanged(nameof(WinRateBrush));
        OnPropertyChanged(nameof(WinRateTip));
    }

    // ── Your games (Settings → Riot account), in the group's role ─────────────────────────────────

    private Core.Rules.PlayerChampionStats? PlayerStat => Group.Owner.Shell.PlayerStats is { } p
        ? Group.Role is { } role ? p.Champion(ChampionId, role) : p.Champion(ChampionId)
        : null;

    public bool HasPlayerStat => PlayerStat is not null;
    /// <summary>The number of games (the card is narrow; the win rate is its colour, and the tooltip has the rest).</summary>
    public string PlayerStatText => PlayerStat is { } s ? s.Games.ToString(L.Culture) : "";
    public IBrush PlayerStatBrush => PlayerStatsFormat.Brush(PlayerStat?.WinRate ?? double.NaN);
    public string PlayerStatTip => PlayerStat is not { } s ? ""
        : Group.Role is { } r ? L.F("Your games as {0} in {1}: {2}", Name, r.DisplayName(), PlayerStatsFormat.Line(s))
        : L.F("Your Summoner's Rift games as {0}: {1}", Name, PlayerStatsFormat.Line(s));

    internal void NotifyPlayerStats()
    {
        OnPropertyChanged(nameof(HasPlayerStat));
        OnPropertyChanged(nameof(PlayerStatText));
        OnPropertyChanged(nameof(PlayerStatBrush));
        OnPropertyChanged(nameof(PlayerStatTip));
    }

    [RelayCommand]
    private void OpenMeta()
    {
        if (Group.Role is { } role) Group.Owner.Shell.Preferences.Set("meta.role." + ChampionId, role);
        Group.Owner.Shell.OpenChampion(ChampionId, ChampionTab.Meta, Group.Sequence);
    }

    /// <summary>Part of the multi-selection (Ctrl/Shift-click).</summary>
    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private int _proficiency;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PriorityLabel), nameof(PriorityBrush), nameof(PrioritySoftBrush), nameof(PriorityTooltip), nameof(PriorityIcon))]
    private ChampionPriority _priority;

    public string PriorityIcon => PriorityLegend.IconFor(Priority);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBuilds))]
    private int _buildCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatchups))]
    private int _matchupCount;

    public bool HasBuilds => BuildCount > 0;
    public bool HasMatchups => MatchupCount > 0;
    public string PriorityLabel => Priority.Label().ToUpperInvariant();
    public string PriorityTooltip => $"{Priority}: {Priority.Description()}";
    public IBrush PriorityBrush => Palette.Hex(Palette.PriorityHex(Priority));
    public IBrush PrioritySoftBrush => Palette.Soft(Palette.PriorityHex(Priority), 0x2A);

    partial void OnProficiencyChanged(int value) => Save();
    partial void OnPriorityChanged(ChampionPriority value) => Save();

    private void Save()
    {
        if (_loading) return;
        var shell = Group.Owner.Shell;
        shell.Saves.Schedule(this, () => shell.Repository.UpdateEntryAsync(Id, Proficiency, Priority));
        shell.MarkDirty();
    }

    [RelayCommand]
    private void SetPriority(ChampionPriority priority) => Priority = priority;

    [RelayCommand]
    private void SetProficiency(int value) => Proficiency = value;

    [RelayCommand]
    private Task RemoveAsync() => Group.RemoveAsync(this);

    [RelayCommand]
    private void Open() => Group.Owner.Shell.OpenChampion(ChampionId, null, Group.Sequence);

    [RelayCommand]
    private void OpenMatchups() => Group.Owner.Shell.OpenChampion(ChampionId, ChampionTab.Matchups, Group.Sequence);

    /// <summary>The always-on-top quick-look window, with this group's default build.</summary>
    [RelayCommand]
    private void QuickLook() => Group.Owner.Shell.OpenQuickLook(ChampionId, Group.Role);

    // ── Hover preview: the build that opens first for this group's role ────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewLoading))]
    private BuildPreview? _preview;

    public bool IsPreviewLoading => Preview is null;
    private bool _previewRequested;

    internal void InvalidatePreview() => _previewRequested = false;

    /// <summary>Loads (or refreshes) the preview; called when the pointer enters the card.</summary>
    public async Task LoadPreviewAsync()
    {
        if (_previewRequested) return;
        _previewRequested = true;
        var shell = Group.Owner.Shell;
        var builds = await shell.Repository.GetBuildsAsync(ChampionId);
        Preview = BuildPreview.Create(shell.Game, Champion, Core.Rules.BuildSelection.PickDefault(builds, Group.Role), builds.Count, Group.Role);
    }
}

/// <summary>A roster in the switcher (with how many champions it holds).</summary>
public sealed record RosterChoice(int Id, string Name, int ChampionCount, bool IsActive)
{
    public string Detail => L.P("{0} champion", "{0} champions", ChampionCount);
}

/// <summary>What a roster card's tooltip shows: the build that opens first for the group's role.</summary>
public sealed record BuildPreview(
    string ChampionName,
    bool HasBuild,
    string BuildName,
    bool IsDefault,
    string DefaultText,
    string? KeystoneUrl,
    string? SecondaryTreeUrl,
    string RuneText,
    IReadOnlyList<CompareIcon> Items,
    IReadOnlyList<CompareIcon> Spells,
    string Footer,
    string CoreText = "")
{
    public bool HasItems => Items.Count > 0;
    public bool HasCoreText => CoreText.Length > 0;
    public bool HasSpells => Spells.Count > 0;

    public static BuildPreview Create(GameDataSnapshot game, ChampionInfo champion, Build? build, int buildCount, Position? role)
    {
        if (build is null)
            return new BuildPreview(champion.Name, false, "", false, "", null, null, L.T("No builds yet"), [], [], L.T("Click to open and add a build"));
        var runes = build.Runes;
        var keystone = game.Rune(runes.PrimaryPerks.ElementAtOrDefault(0));
        var primary = game.Tree(runes.PrimaryStyleId);
        var secondary = game.Tree(runes.SubStyleId);
        var runeText = string.Join(" · ", new[] { keystone?.Name, string.Join(" + ", new[] { primary?.Name, secondary?.Name }.Where(n => n is not null)) }
            .Where(t => !string.IsNullOrEmpty(t)));
        var core = Core.Rules.BuildSelection.CoreBlock(build);
        var items = (core?.Items ?? []).Take(6)
            .Select(id => new CompareIcon(AssetUrls.Item(game.Item(id) is null ? build.GameVersion ?? game.Version : game.Version, id), game.Item(id)?.Name ?? L.T("Removed item")))
            .ToList();
        var spells = build.SummonerSpells.Select(game.Spell).OfType<SummonerSpellInfo>()
            .Select(s => new CompareIcon(AssetUrls.Spell(game.Version, s.ImageFile), s.Name)).ToList();
        var defaultText = build.IsDefault ? L.F("Default for {0}", (build.Role is { } r ? r.DisplayName() : "any role")) : "";
        var footer = buildCount > 1 ? L.F("{0} to open · {1}", Services.DeviceInfo.ClickCap, L.P("{0} build", "{0} builds", buildCount)) : L.F("{0} to open", Services.DeviceInfo.ClickCap);
        return new BuildPreview(champion.Name, true, build.Name, build.IsDefault, defaultText,
            keystone is not null ? AssetUrls.Rune(keystone.IconPath) : primary is not null ? AssetUrls.Rune(primary.IconPath) : null,
            secondary is not null ? AssetUrls.Rune(secondary.IconPath) : null,
            runeText.Length > 0 ? runeText : L.T("No runes chosen"), items, spells, footer, Core.Rules.ItemStats.Core(build, game)?.Summary() ?? "");
    }
}
