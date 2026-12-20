using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Next patch page: what the test server (PBE) changes against live, for champions, items, runes and summoner
/// spells, A–Z, with filters; the saved builds that use a changed item, rune or spell; and, for each change, whether
/// Riot changed it again during the test cycle.
/// </summary>
/// <param name="markSeen">Called once the page has shown a preview (the navigation dot goes away).</param>
public sealed partial class NextPatchViewModel(IShell shell, INextPatchService service, Action<NextPatch> markSeen) : ObservableObject, IPage
{
    private NextPatch? _preview;
    private IReadOnlyList<NextEntryRow> _all = [];

    public string Title => L.T("Next patch");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(HasPreview), nameof(Heading), nameof(Caption), nameof(BuildText))]
    private bool _loaded;

    public bool HasPreview => _preview is not null;
    public bool ShowEmpty => Loaded && !IsLoading && _preview is null;

    public string EmptyText => service.IsConfigured
        ? L.T("There's no next patch to preview right now. The test server (PBE) gets the next patch a day or so after one goes live; this page fills in then.")
        : L.T("The next patch preview isn't available in this build.");

    public string Heading => _preview is null ? L.T("NEXT PATCH") : L.F("NEXT PATCH · {0}", _preview.Patch);

    public string Caption => _preview is null ? "" : L.F(
        "What the test server (PBE) has for patch {0}, compared with live {1}, from the game files. Riot can still change it before it goes live.",
        _preview.Patch, _preview.Live);

    public string BuildText => _preview is null ? "" : L.F("Test build checked {0} · last changed {1}", Date(_preview.WrittenAt), Date(_preview.ChangedAt));

    // ---- Filters ----

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _showChampions;
    [ObservableProperty] private bool _showItems;
    [ObservableProperty] private bool _showRunes;
    [ObservableProperty] private bool _showSpells;
    [ObservableProperty] private bool _onlyBuffs;
    [ObservableProperty] private bool _onlyNerfs;
    [ObservableProperty] private bool _onlyLatest;

    partial void OnSearchChanged(string value) => Apply();
    partial void OnShowChampionsChanged(bool value) => Apply();
    partial void OnShowItemsChanged(bool value) => Apply();
    partial void OnShowRunesChanged(bool value) => Apply();
    partial void OnShowSpellsChanged(bool value) => Apply();

    partial void OnOnlyBuffsChanged(bool value)
    {
        if (value) OnlyNerfs = false;
        Apply();
    }

    partial void OnOnlyNerfsChanged(bool value)
    {
        if (value) OnlyBuffs = false;
        Apply();
    }

    partial void OnOnlyLatestChanged(bool value) => Apply();

    public bool HasFilters => Search.Length > 0 || ShowChampions || ShowItems || ShowRunes || ShowSpells || OnlyBuffs || OnlyNerfs || OnlyLatest;

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        ShowChampions = ShowItems = ShowRunes = ShowSpells = OnlyBuffs = OnlyNerfs = OnlyLatest = false;
    }

    // ---- Lists ----

    public ObservableCollection<NextEntryRow> Champions { get; } = [];
    public ObservableCollection<NextEntryRow> Items { get; } = [];
    public ObservableCollection<NextEntryRow> Runes { get; } = [];
    public ObservableCollection<NextEntryRow> Spells { get; } = [];
    public ObservableCollection<AffectedBuildRow> Builds { get; } = [];

    public bool HasChampions => Champions.Count > 0;
    public bool HasItems => Items.Count > 0;
    public bool HasRunes => Runes.Count > 0;
    public bool HasSpells => Spells.Count > 0;
    public bool HasBuilds => Builds.Count > 0;
    public bool NothingMatches => HasPreview && !HasChampions && !HasItems && !HasRunes && !HasSpells;

    public string ChampionsHeading => L.F("CHAMPIONS · {0}", Champions.Count);
    public string ItemsHeading => L.F("ITEMS · {0}", Items.Count);
    public string RunesHeading => L.F("RUNES · {0}", Runes.Count);
    public string SpellsHeading => L.F("SUMMONER SPELLS · {0}", Spells.Count);
    public string BuildsHeading => L.F("YOUR BUILDS AFFECTED · {0}", Builds.Count);

    public async Task OnNavigatedToAsync() => await LoadAsync(force: false);

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(force: true);

    private async Task LoadAsync(bool force)
    {
        IsLoading = true;
        try
        {
            _preview = await service.GetAsync(force, CancellationToken.None);
            var game = shell.Game;
            // A–Z by the name shown (champion names come from the app's game data, in its language).
            _all = _preview?.Entries.Select(e => new NextEntryRow(game, _preview, e, OpenChampionCommand))
                .OrderBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.Create(L.Culture, ignoreCase: true)).ToList() ?? [];
            await ScanBuildsAsync();
            Apply();
            if (_preview is not null) markSeen(_preview);
        }
        finally
        {
            IsLoading = false;
            Loaded = true;
            OnPropertyChanged(nameof(HasPreview));
            OnPropertyChanged(nameof(Heading));
            OnPropertyChanged(nameof(Caption));
            OnPropertyChanged(nameof(BuildText));
            OnPropertyChanged(nameof(ShowEmpty));
        }
    }

    private void Apply()
    {
        var kinds = new HashSet<NextKind>();
        if (ShowChampions) kinds.Add(NextKind.Champion);
        if (ShowItems) kinds.Add(NextKind.Item);
        if (ShowRunes) kinds.Add(NextKind.Rune);
        if (ShowSpells) kinds.Add(NextKind.Spell);
        var search = ChampionInfo.Normalize(Search);
        bool Shown(NextEntryRow r) =>
            (kinds.Count == 0 || kinds.Contains(r.Kind))
            && (search.Length == 0 || r.SearchKey.Contains(search, StringComparison.Ordinal))
            && (!OnlyBuffs || r.IsBuff)
            && (!OnlyNerfs || r.IsNerf)
            && (!OnlyLatest || r.IsLatest);
        Fill(Champions, _all.Where(r => r.Kind == NextKind.Champion && Shown(r)));
        Fill(Items, _all.Where(r => r.Kind == NextKind.Item && Shown(r)));
        Fill(Runes, _all.Where(r => r.Kind == NextKind.Rune && Shown(r)));
        Fill(Spells, _all.Where(r => r.Kind == NextKind.Spell && Shown(r)));
        foreach (var name in new[]
                 {
                     nameof(HasChampions), nameof(HasItems), nameof(HasRunes), nameof(HasSpells), nameof(NothingMatches), nameof(HasFilters),
                     nameof(ChampionsHeading), nameof(ItemsHeading), nameof(RunesHeading), nameof(SpellsHeading),
                 })
            OnPropertyChanged(name);
    }

    private static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> rows)
    {
        target.Clear();
        foreach (var r in rows) target.Add(r);
    }

    /// <summary>Saved builds that use an item, rune or summoner spell the test server changes or removes.</summary>
    private async Task ScanBuildsAsync()
    {
        Builds.Clear();
        if (_preview is null) return;
        var game = shell.Game;
        var changed = _preview.Entries.Where(e => e.Status != NextStatus.New && !NextPatchDiff.IsReverted(e)).ToList();
        if (changed.Count == 0) return;
        foreach (var build in await shell.Repository.GetAllBuildsAsync(CancellationToken.None))
        {
            if (game.Champion(build.ChampionId) is not { } champion) continue;
            var hits = new List<NextEntry>();
            void Find(NextKind kind, string id)
            {
                if (changed.FirstOrDefault(e => e.Kind == kind && e.Id == id) is { } e && !hits.Contains(e)) hits.Add(e);
            }
            foreach (var id in build.Items.Blocks.SelectMany(b => b.Items)) Find(NextKind.Item, id);
            foreach (var id in build.Runes.PrimaryPerks.Concat(build.Runes.SubPerks).Concat(build.Runes.Shards).Where(i => i > 0))
                Find(NextKind.Rune, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var id in build.SummonerSpells.Where(s => s.Length > 0)) Find(NextKind.Spell, id);
            if (hits.Count > 0) Builds.Add(new AffectedBuildRow(game, champion, build, hits));
        }
        var sorted = Builds.OrderBy(b => b.ChampionName, StringComparer.CurrentCultureIgnoreCase).ThenBy(b => b.Build.SortOrder).ToList();
        Fill(Builds, sorted);
        OnPropertyChanged(nameof(HasBuilds));
        OnPropertyChanged(nameof(BuildsHeading));
    }

    [RelayCommand]
    private void OpenChampion(NextEntryRow row)
    {
        if (row.CanOpen) shell.OpenChampion(row.Id, ChampionTab.Abilities);
    }

    [RelayCommand]
    private void OpenBuild(AffectedBuildRow row)
    {
        shell.Preferences.Set("build.editorTab", 1); // the Items tab
        shell.OpenChampion(row.Build.ChampionId, ChampionTab.Builds, buildId: row.Build.Id);
    }

    internal static string Date(DateTimeOffset at) => L.MonthDay(at.ToLocalTime().DateTime);
}

/// <summary>A champion, item, rune or summoner spell the test server changes.</summary>
public sealed class NextEntryRow
{
    private readonly NextEntry _entry;

    public NextEntryRow(GameDataSnapshot game, NextPatch preview, NextEntry entry, System.Windows.Input.ICommand? open = null)
    {
        _entry = entry;
        OpenCommand = open;
        var champion = entry.Kind == NextKind.Champion ? game.Champion(entry.Id) : null;
        Name = champion?.Name ?? entry.Name;
        IconUrl = champion is not null ? AssetUrls.ChampionSquare(game.Version, champion.ImageFile)
            : entry.Icon ?? (entry.Kind == NextKind.Item ? AssetUrls.Item(game.Version, entry.Id) : "");
        CanOpen = champion is not null && open is not null;
        SearchKey = ChampionInfo.Normalize(Name);
        Lines = entry.Lines.Select(l => new NextLineRow(l, champion)).ToList();
        IsReverted = NextPatchDiff.IsReverted(entry);
        var latest = preview.ChangedAt.AddMinutes(-1);
        IsLatest = entry.Lines.Any(l => l.Updated >= latest) || entry.Text?.Updated >= latest;

        if (entry.Text is { } text)
        {
            var reverted = !text.Changed;
            TextParts = entry.Status == NextStatus.Changed && !reverted
                ? TextDiff.Words(text.Before, text.After)
                : [new WordPart(entry.Status == NextStatus.Removed ? text.Before ?? "" : text.After ?? "", WordChange.Same)];
            TextHistory = text.Updated is not { } at ? ""
                : reverted ? L.F("Text back to live on {0}", NextPatchViewModel.Date(at))
                : L.F("Text changed on {0}", NextPatchViewModel.Date(at));
        }
    }

    public NextKind Kind => _entry.Kind;
    public string Id => _entry.Id;
    public string Name { get; }
    public string IconUrl { get; }
    public bool IsChampion => Kind == NextKind.Champion;

    /// <summary>A champion the app knows (new ones aren't in the live game data yet).</summary>
    public bool CanOpen { get; }

    /// <summary>Opens the champion (Next patch); null where the card has nothing to open.</summary>
    public System.Windows.Input.ICommand? OpenCommand { get; }

    public string SearchKey { get; }
    public IReadOnlyList<NextLineRow> Lines { get; }
    public bool HasLines => Lines.Count > 0;

    public bool IsReverted { get; }
    public bool IsNew => _entry.Status == NextStatus.New;
    public bool IsRemoved => _entry.Status == NextStatus.Removed;
    public bool IsBuff => !IsReverted && _entry.Status == NextStatus.Changed && _entry.Overall == ChangeDirection.Buff;
    public bool IsNerf => !IsReverted && _entry.Status == NextStatus.Changed && _entry.Overall == ChangeDirection.Nerf;

    /// <summary>Changed by the newest test build that changed anything.</summary>
    public bool IsLatest { get; }

    public string StatusText => IsReverted ? L.T("Back to live")
        : IsNew ? Kind == NextKind.Champion ? L.T("New champion") : L.T("New")
        : IsRemoved ? L.T("Removed")
        : ChampionImpact.OverallName(_entry.Overall);

    public string StatusIcon => IsReverted ? "rotate-ccw" : IsNew ? "sparkles" : IsRemoved ? "circle-x" : ChampionImpact.DirectionIcon(_entry.Overall);

    /// <summary>The text, word by word: removed words struck, new ones highlighted (plain for something new or removed).</summary>
    public IReadOnlyList<WordPart> TextParts { get; } = [];
    public bool HasText => TextParts.Count > 0 && TextParts.Any(p => p.Text.Trim().Length > 0);
    public string TextHistory { get; } = "";
    public bool HasTextHistory => TextHistory.Length > 0;
}

/// <summary>One changed number, and what happened to it during the test cycle.</summary>
public sealed class NextLineRow(NextLine line, ChampionInfo? champion)
{
    private readonly PatchChangeLine _line = line.Line;

    public string SlotText => _line.Kind is NextLineKinds.ItemStat or NextLineKinds.Gold || champion is null && _line.Slot.Length == 0 ? "" : _line.Slot switch
    {
        "" => L.T("Stats"),
        "P" => L.T("Passive"),
        var s => s,
    };

    public bool HasSlot => SlotText.Length > 0;

    public string Label => _line.Kind switch
    {
        PatchChangeKinds.Stat when champion is not null => ChangeLineRow.StatLabel(_line.Label, champion),
        PatchChangeKinds.Cooldown => L.T("Cooldown"),
        PatchChangeKinds.Cost => L.T("Cost"),
        NextLineKinds.ItemStat => L.T(_line.Label),
        NextLineKinds.Gold => L.T("Gold"),
        _ => _line.Label,
    };

    public string BeforeText => Text(_line.Before, _line.From);
    public string AfterText => Text(_line.After, _line.To);
    private bool IsAdded => _line.Before is null && _line.From is null;
    private bool IsGone => _line.After is null && _line.To is null;

    public string ChangeText => line.Reverted ? AfterText
        : IsAdded ? (_line.Direction == ChangeDirection.Adjusted && _line.Kind is NextLineKinds.ItemStat or NextLineKinds.Gold ? AfterText : L.F("new: {0}", AfterText))
        : IsGone ? L.F("removed (was {0})", BeforeText)
        : $"{BeforeText} → {AfterText}";

    public bool IsReverted => line.Reverted;
    public bool IsBuff => !line.Reverted && _line.Direction == ChangeDirection.Buff;
    public bool IsNerf => !line.Reverted && _line.Direction == ChangeDirection.Nerf;
    public string Icon => line.Reverted ? "rotate-ccw" : ChampionImpact.DirectionIcon(_line.Direction);
    public string DirectionText => line.Reverted ? L.T("Back to live") : ChampionImpact.OverallName(_line.Direction);

    /// <summary>"Changed Dec 18 · was 65" / "Added Dec 18" / "Back to live Dec 18 (the test server had 65)"; empty without history.</summary>
    public string HistoryText
    {
        get
        {
            if (line.Updated is not { } at) return "";
            var date = NextPatchViewModel.Date(at);
            var was = Text(line.Was, line.WasTo);
            if (line.Reverted) return was.Length > 0 ? L.F("Back to live on {0} (the test server had {1})", date, was) : L.F("Back to live on {0}", date);
            return line.Was is null && line.WasTo is null ? L.F("Added on {0}", date) : L.F("Changed on {0} · was {1}", date, was);
        }
    }

    public bool HasHistory => HistoryText.Length > 0;

    private string Text(string? text, IReadOnlyList<double>? numbers)
    {
        if (text is not null && _line.Kind is not (PatchChangeKinds.Stat or PatchChangeKinds.Cooldown or PatchChangeKinds.Cost or NextLineKinds.Gold)) return text;
        if (numbers is not { Count: > 0 }) return text ?? "";
        return _line.Kind switch
        {
            PatchChangeKinds.Stat => string.Join("/", numbers.Select(n => Math.Round(n, 3).ToString("0.###", L.Culture))) + (_line.Label == "attackSpeedPerLevel" ? "%" : ""),
            NextLineKinds.Gold => numbers[0].ToString("N0", L.Culture),
            _ => PatchDiff.Series(numbers, L.Culture),
        };
    }
}

/// <summary>A saved build that uses something the test server changes.</summary>
public sealed class AffectedBuildRow(GameDataSnapshot game, ChampionInfo champion, Build build, IReadOnlyList<NextEntry> changes)
{
    public Build Build { get; } = build;
    public string ChampionName { get; } = champion.Name;
    public string PortraitUrl { get; } = AssetUrls.ChampionSquare(game.Version, champion.ImageFile);
    public string BuildName => Build.Name;

    public IReadOnlyList<AffectedChange> Changes { get; } = changes.Select(c => new AffectedChange(
        c.Icon ?? (c.Kind == NextKind.Item ? AssetUrls.Item(game.Version, c.Id) : ""), c.Name,
        c.Status == NextStatus.Removed ? L.T("removed") : ChampionImpact.OverallName(c.Overall).ToLower(L.Culture),
        c.Status == NextStatus.Removed)).ToList();
}

public sealed record AffectedChange(string IconUrl, string Name, string StatusText, bool IsRemoved)
{
    public bool HasIcon => IconUrl.Length > 0;
}
