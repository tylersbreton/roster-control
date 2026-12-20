using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Builds affected by patches since they were saved (items changed or removed, runes removed), and the newest patch's
/// champion changes (yours first), kept up to date by the shell; drives the banner on the Rosters page and the Patch
/// review page.
/// </summary>
public sealed partial class PatchReviewState(Action open) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Count), nameof(HasEntries), nameof(ShowBanner), nameof(BannerText))]
    private IReadOnlyList<ReviewEntry> _entries = [];

    /// <summary>"Later" on the banner: hidden until the next start (or the next new patch).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBanner))]
    private bool _hiddenThisSession;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BannerText))]
    private string _patch = "";

    // ── Champion changes ──

    /// <summary>The newest patch's champion changes; null until the Worker has them (a few hours after a patch).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(ChangesHeading), nameof(ChangesCaption), nameof(ShowBanner), nameof(BannerText),
        nameof(ShowNoChampionChanges), nameof(NoChampionChangesText), nameof(OthersCaption), nameof(ShowNoOthers), nameof(NoOthersText), nameof(ShowOthersPending))]
    private PatchChanges? _changes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasYourChampions), nameof(YourCount), nameof(ShowBanner), nameof(BannerText), nameof(ShowNoChampionChanges))]
    private IReadOnlyList<ChampionImpact> _yourChampions = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOtherChampions), nameof(ShowNoChampionChanges))]
    private IReadOnlyList<ChampionImpact> _otherChampions = [];

    // ── Items, runes and summoner spells (A–Z, the same cards as Next patch) ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItems), nameof(ItemsHeading), nameof(ShowNoOthers))]
    private IReadOnlyList<NextEntryRow> _items = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRunes), nameof(RunesHeading), nameof(ShowNoOthers))]
    private IReadOnlyList<NextEntryRow> _runes = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSpells), nameof(SpellsHeading), nameof(ShowNoOthers))]
    private IReadOnlyList<NextEntryRow> _spells = [];

    public bool HasItems => Items.Count > 0;
    public bool HasRunes => Runes.Count > 0;
    public bool HasSpells => Spells.Count > 0;
    public string ItemsHeading => L.F("ITEMS · {0}", Items.Count);
    public string RunesHeading => L.F("RUNES · {0}", Runes.Count);
    public string SpellsHeading => L.F("SUMMONER SPELLS · {0}", Spells.Count);

    public string OthersCaption => Changes is { Others: not null } c
        ? L.F("Items, runes and summoner spells changed since {0}, from the game files: numbers before → after, and the text with removed words struck and new ones highlighted.", c.Previous)
        : "";
    public bool ShowNoOthers => Changes?.Others is not null && Items.Count + Runes.Count + Spells.Count == 0;
    public string NoOthersText => L.F("No item, rune or summoner spell changed in patch {0}.", Changes?.Patch ?? "");
    /// <summary>Champion changes are in, the rest not yet (or couldn't be fetched).</summary>
    public bool ShowOthersPending => Changes is not null && Changes.Others is null;

    /// <summary>What the OP.GG numbers compare (or when they will), under the champion changes.</summary>
    [ObservableProperty]
    private string _metaNote = "";

    /// <summary>Patch review was opened since these changes came in: the banner stops counting your champions.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBanner), nameof(BannerText))]
    private bool _championsSeen;

    public bool HasChanges => Changes is not null;
    public bool HasYourChampions => YourChampions.Count > 0;
    public bool HasOtherChampions => OtherChampions.Count > 0;

    /// <summary>A patch that changed no champion's numbers (it happens with item-only patches).</summary>
    public bool ShowNoChampionChanges => Changes is not null && YourChampions.Count == 0 && OtherChampions.Count == 0;
    public string NoChampionChangesText => L.F("No champion's numbers changed in patch {0}.", Changes?.Patch ?? "");

    /// <summary>Your champions that changed or whose win rate dropped a lot.</summary>
    public int YourCount => YourChampions.Count(c => c.NeedsALook);

    public string ChangesHeading => Changes is { } c ? L.F("CHAMPION CHANGES · PATCH {0}", c.Patch) : L.T("CHAMPION CHANGES");
    public string ChangesCaption => Changes is { } c
        ? L.F("Every champion whose numbers changed since {0}, from the game files: more damage or a shorter cooldown is a buff, a change that goes both ways is adjusted. Your champions come first.", c.Previous)
        : L.T("The newest patch's champion changes are worked out a few hours after it comes out.");

    public int Count => Entries.Count;
    public bool HasEntries => Count > 0;
    private bool CountsChampions => YourCount > 0 && !ChampionsSeen;
    public bool ShowBanner => (Count > 0 || CountsChampions) && !HiddenThisSession;
    public string BannerText => (Count > 0, CountsChampions) switch
    {
        (true, true) => L.F("{0} · {1}", ChampionsText(), L.P("{0} build needs a look", "{0} builds need a look", Count)),
        (false, true) => ChampionsText(),
        _ => L.P("{0} build needs a look after patch changes (now {1})", "{0} builds need a look after patch changes (now {1})", Count, Patch),
    };

    private string ChampionsText() => L.P("{0} of your champions changed in patch {1}", "{0} of your champions changed in patch {1}", YourCount, Changes?.Patch ?? "");

    [RelayCommand]
    private void Open() => open();

    [RelayCommand]
    private void Hide() => HiddenThisSession = true;

    /// <summary>Finds every build with real changes since its patch. Old patches' item data is downloaded if needed.</summary>
    public static async Task<IReadOnlyList<ReviewEntry>> ScanAsync(IShell shell, CancellationToken ct)
    {
        var game = shell.Game;
        var builds = (await shell.Repository.GetAllBuildsAsync(ct))
            .Where(b => !string.IsNullOrEmpty(b.GameVersion) && b.GameVersion != game.Version && game.Champion(b.ChampionId) is not null)
            .ToList();
        var baselines = new Dictionary<string, IReadOnlyDictionary<string, ItemInfo>?>(StringComparer.Ordinal);
        foreach (var version in builds.Select(b => b.GameVersion!).Distinct())
            baselines[version] = await shell.GameData.GetItemsForVersionAsync(version, ct);
        return builds
            .Select(b => (Build: b, Changes: PatchReview.Changes(b, game, baselines[b.GameVersion!])))
            .Where(x => x.Changes.Count > 0)
            .Select(x => new ReviewEntry(game, x.Build, x.Changes, baselines[x.Build.GameVersion!] is not null))
            .OrderBy(e => e.ChampionName, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Build.SortOrder)
            .ToList();
    }
}

/// <summary>One build to review, with what changed.</summary>
public sealed class ReviewEntry(GameDataSnapshot game, Build build, IReadOnlyList<BuildChange> changes, bool comparedItems)
{
    private readonly ChampionInfo _champion = game.Champion(build.ChampionId)!;

    public Build Build { get; } = build;
    public string ChampionName => _champion.Name;
    public string PortraitUrl { get; } = AssetUrls.ChampionSquare(game.Version, game.Champion(build.ChampionId)!.ImageFile);
    public string BuildName => Build.Name;
    public string SavedOnText => L.F("Saved on patch {0}", Build.GameVersion) + (comparedItems ? "" : L.T(" · couldn't download that patch's items, so only removals are listed"));
    public IReadOnlyList<ReviewChangeLine> Changes { get; } = changes.Select(c => new ReviewChangeLine(game, build, c)).ToList();
}

public sealed class ReviewChangeLine(GameDataSnapshot game, Build build, BuildChange change)
{
    public string Text => change.Text;
    public bool IsRemoval => change.Kind is BuildChangeKind.ItemRemoved or BuildChangeKind.RuneRemoved;
    public string Icon => change.Kind == BuildChangeKind.ItemChanged ? "triangle-alert" : "circle-x";

    /// <summary>The item's icon (from the build's patch when it no longer exists).</summary>
    public string? ItemIconUrl { get; } = change.ItemId is { } id
        ? AssetUrls.Item(game.Item(id) is null ? build.GameVersion ?? game.Version : game.Version, id)
        : null;

    public bool HasItemIcon => ItemIconUrl is not null;
}

/// <summary>
/// The Patch review page: the newest patch's champion changes (yours first), then every affected build, with Open and
/// Mark reviewed.
/// </summary>
/// <param name="focus">A champion to scroll to (from its page's patch pill); null for the top.</param>
public sealed partial class PatchReviewViewModel(IShell shell, string? focus = null) : ObservableObject, IPage
{
    public string Title => L.T("Patch review");
    public PatchReviewState State => shell.Review;
    public string EmptyText => L.F("Every build is up to date with patch {0}.", shell.Game.Version);

    /// <summary>The champion the view scrolls to once the changes are shown.</summary>
    public string? Focus { get; } = focus;

    // Chips at the top pick what's listed; none picked lists everything.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChampionSection), nameof(ShowItemSection), nameof(ShowRuneSection), nameof(ShowSpellSection), nameof(ShowOthersSection))]
    private bool _showChampions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChampionSection), nameof(ShowItemSection), nameof(ShowRuneSection), nameof(ShowSpellSection), nameof(ShowOthersSection))]
    private bool _showItems;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChampionSection), nameof(ShowItemSection), nameof(ShowRuneSection), nameof(ShowSpellSection), nameof(ShowOthersSection))]
    private bool _showRunes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChampionSection), nameof(ShowItemSection), nameof(ShowRuneSection), nameof(ShowSpellSection), nameof(ShowOthersSection))]
    private bool _showSpells;

    private bool NoneChosen => !ShowChampions && !ShowItems && !ShowRunes && !ShowSpells;
    public bool ShowChampionSection => NoneChosen || ShowChampions;
    public bool ShowItemSection => NoneChosen || ShowItems;
    public bool ShowRuneSection => NoneChosen || ShowRunes;
    public bool ShowSpellSection => NoneChosen || ShowSpells;
    public bool ShowOthersSection => ShowItemSection || ShowRuneSection || ShowSpellSection;

    [ObservableProperty]
    private bool _isScanning;

    public async Task OnNavigatedToAsync()
    {
        IsScanning = true;
        try
        {
            await shell.RefreshPatchReviewAsync();
        }
        finally
        {
            IsScanning = false;
        }
        // Looked at: the Rosters banner stops counting this patch's champion changes.
        if (State.Changes is { } changes)
        {
            shell.Preferences.Set(MainWindowViewModel.ChampionsSeenKey, changes.Patch);
            State.ChampionsSeen = true;
        }
        FocusRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised once the page is filled in: the view scrolls to <see cref="Focus"/>.</summary>
    public event EventHandler? FocusRequested;

    [RelayCommand]
    private void OpenChampion(ChampionImpact impact) => shell.OpenChampion(impact.ChampionId, ChampionTab.Abilities);

    [RelayCommand]
    private Task FindAlternativesAsync(ChampionImpact impact) =>
        impact.Drop is { } drop ? shell.OpenBestInRoleAsync(drop.Position) : Task.CompletedTask;

    [RelayCommand]
    private void OpenBuild(ReviewEntry entry)
    {
        shell.Preferences.Set("build.editorTab", 1); // the Items tab, where changes are marked
        shell.OpenChampion(entry.Build.ChampionId, ChampionTab.Builds, buildId: entry.Build.Id);
    }

    [RelayCommand]
    private Task MarkReviewedAsync(ReviewEntry entry) => MarkAsync([entry]);

    [RelayCommand]
    private Task MarkAllReviewedAsync() => MarkAsync(State.Entries.ToList());

    private async Task MarkAsync(IReadOnlyList<ReviewEntry> entries)
    {
        if (entries.Count == 0) return;
        var previous = entries.ToDictionary(e => e.Build.Id, e => e.Build.GameVersion);
        await shell.Repository.SetBuildPatchesAsync(entries.ToDictionary(e => e.Build.Id, _ => (string?)shell.Game.Version));
        // By id: a rescan may have replaced the entry objects since this one was shown.
        State.Entries = State.Entries.Where(e => !previous.ContainsKey(e.Build.Id)).ToList();
        shell.MarkDirty();
        shell.ShowToast(entries.Count == 1 ? L.F("Marked \"{0}\" as reviewed", entries[0].BuildName) : L.P("Marked {0} build as reviewed", "Marked {0} builds as reviewed", entries.Count),
            ToastKind.Success, "Undo", async () =>
            {
                await shell.Repository.SetBuildPatchesAsync(previous);
                await shell.RefreshPatchReviewAsync();
                shell.MarkDirty();
            });
    }
}
