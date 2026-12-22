using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Model;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>The build gallery: its page (every champion), publishing a build, and taking one down.</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The Build gallery page.</summary>
    public BuildGalleryViewModel? GalleryPage { get; private set; }

    public bool IsGallerySection => CurrentSection == Section.Gallery;

    /// <summary>The publish dialog, when open.</summary>
    [ObservableProperty]
    private PublishBuildViewModel? _publishBuild;

    /// <summary>Opens the publish (or update) dialog for a build; <paramref name="changed"/> runs once it's published.</summary>
    public async Task OpenPublishAsync(Build build, Action<Build> changed)
    {
        await _saves.FlushAsync();
        var description = _preferences.Get(PublishBuildViewModel.DescriptionKey(build.Id), "");
        if (build.GalleryId is { } id)
        {
            // An update starts from what's published now (a restored device has no description of its own).
            try
            {
                if ((await Gallery.GetAsync([id])).FirstOrDefault() is { } published) description = published.Description;
            }
            catch (GalleryException)
            {
                // Offline: start from the description kept here.
            }
        }
        PublishBuild = new PublishBuildViewModel(this, build, description, () => PublishBuild = null, b =>
        {
            changed(b);
            if (GalleryPage is { } page) _ = page.RefreshAsync();
        });
    }

    // ── Updates to builds copied from the gallery ──

    internal const string CopiesCheckedKey = "gallery.copiesChecked";
    internal const string UpdatesToldKey = "gallery.updatesTold";
    private static readonly TimeSpan CopiesCheckEvery = TimeSpan.FromHours(6);
    private readonly Dictionary<string, GalleryBuild> _galleryUpdates = new(StringComparer.Ordinal);
    private bool _checkingCopies;

    /// <summary>A newer version of the gallery build this build was copied from, when its author updated it.</summary>
    public GalleryBuild? GalleryUpdateFor(Build build) =>
        build.CopiedFromId is { } id && _galleryUpdates.TryGetValue(id, out var update) && update.UpdatedAt > (build.CopiedVersion ?? DateTimeOffset.MinValue).AddSeconds(1) ? update : null;

    /// <summary>
    /// Asks the gallery whether the builds copied from it were updated by their authors (at most every 6 hours unless
    /// forced), and says so once per new version. Builds taken down from the gallery don't count.
    /// </summary>
    public async Task CheckGalleryCopiesAsync(bool force = false)
    {
        if (_checkingCopies) return;
        var last = _preferences.Get(CopiesCheckedKey, DateTimeOffset.MinValue);
        if (!force && DateTimeOffset.UtcNow - last < CopiesCheckEvery) return;
        _checkingCopies = true;
        try
        {
            var copies = (await _repository.GetAllBuildsAsync()).Where(b => b.CopiedFromId is not null).ToList();
            if (copies.Count == 0) return;
            var found = new List<GalleryBuild>();
            foreach (var chunk in copies.Select(b => b.CopiedFromId!).Distinct().Chunk(100))
                found.AddRange(await Gallery.GetAsync(chunk));
            _preferences.Set(CopiesCheckedKey, DateTimeOffset.UtcNow);
            _galleryUpdates.Clear();
            foreach (var g in found.Where(g => !g.Hidden)) _galleryUpdates[g.Id] = g;
            var updated = copies.Where(b => GalleryUpdateFor(b) is not null).ToList();
            if (CurrentPage is ChampionDetailViewModel page) page.NotifyGalleryUpdates();
            // Told once per version of each build.
            var told = _preferences.Get(UpdatesToldKey, new List<string>());
            var fresh = updated.Where(b => !told.Contains(TellKey(b))).ToList();
            if (fresh.Count == 0) return;
            _preferences.Set(UpdatesToldKey, told.Concat(fresh.Select(TellKey)).TakeLast(200).ToList());
            var first = fresh[0];
            var text = fresh.Count == 1
                ? L.F("\"{0}\" was updated by its author in the build gallery.", first.Name)
                : L.P("{0} build you copied was updated by its author in the build gallery.", "{0} builds you copied were updated by their authors in the build gallery.", fresh.Count);
            ShowToast(text, ToastKind.Info, L.T("Show"), () =>
            {
                OpenChampion(first.ChampionId, ChampionTab.Builds, buildId: first.Id);
                return Task.CompletedTask;
            });
        }
        catch (GalleryException ex)
        {
            _logger.LogInformation("Gallery copies check: {Failure}", ex.Failure);
        }
        finally
        {
            _checkingCopies = false;
        }
    }

    private string TellKey(Build b) => $"{b.CopiedFromId}@{GalleryUpdateFor(b)?.UpdatedAt.ToUnixTimeSeconds()}";

    /// <summary>
    /// Takes the author's update into a copied build. A copy not changed here just updates; one changed here asks:
    /// replace it, add the update as a separate build (which then follows the gallery build), or keep it as it is.
    /// </summary>
    public async Task ApplyGalleryUpdateAsync(Build build, Action<Build> changed, Action<Build>? added = null)
    {
        if (GalleryUpdateFor(build) is not { } update) return;
        await _saves.FlushAsync();
        var taken = GalleryBuildContent.FromJson(build.CopiedContent);
        var edited = taken is null || !GalleryBuildContent.Of(build).SameAs(taken);
        var summary = GalleryChangesText(GalleryChanges.Between(taken, update.Build));
        var choice = DialogChoice.Confirm;
        if (edited)
        {
            choice = await ChooseAsync(L.T("Updated by its author"),
                L.F("\"{0}\" changed in the build gallery: {1}\n\nYou changed your copy too. Replace your copy with the update, or add the update as a separate build and keep yours as it is?", update.Name, summary),
                L.T("Replace mine"), L.T("Add as a new build"), cancelText: L.T("Not now"));
            if (choice == DialogChoice.Cancel) return;
        }
        if (choice == DialogChoice.Confirm)
        {
            update.Build.ApplyTo(build);
            build.GameVersion = Game.Version;
            build.UpdatedAt = DateTimeOffset.UtcNow;
            await _repository.SaveBuildAsync(build);
            await _repository.SetBuildCopiedAsync(build.Id, update.Id, update.UpdatedAt, update.Build.ToJson());
            (build.CopiedVersion, build.CopiedContent) = (update.UpdatedAt, update.Build.ToJson());
            MarkDirty();
            changed(build);
            ShowToast(L.F("Updated \"{0}\": {1}", build.Name, summary), ToastKind.Success);
            return;
        }
        // A separate build follows the gallery build from now on; yours stays as it is and no longer follows it.
        var fresh = new Build
        {
            ChampionId = build.ChampionId,
            Name = update.Name,
            Role = update.Role,
            GameVersion = Game.Version,
            Notes = update.Description,
            CopiedFromId = update.Id,
            CopiedVersion = update.UpdatedAt,
            CopiedContent = update.Build.ToJson(),
        };
        update.Build.ApplyTo(fresh);
        fresh.Id = await _repository.SaveBuildAsync(fresh);
        await _repository.SetBuildCopiedAsync(build.Id, null, null, null);
        (build.CopiedFromId, build.CopiedVersion, build.CopiedContent) = (null, null, null);
        MarkDirty();
        changed(build);
        added?.Invoke(fresh);
        ShowToast(L.F("Added the update as \"{0}\". Your copy stays as it is.", fresh.Name), ToastKind.Success);
    }

    /// <summary>"Runes: Electrocute → Arcane Comet · Items: + Shadowflame, − Rabadon's Deathcap · Summoner spells · Skill order".</summary>
    internal string GalleryChangesText(GalleryChanges c)
    {
        var parts = new List<string>();
        if (c.Runes)
        {
            var from = Game.Rune(c.OldKeystone)?.Name;
            var to = Game.Rune(c.NewKeystone)?.Name;
            parts.Add(from is not null && to is not null && from != to ? L.F("Runes: {0} → {1}", from, to) : L.T("Runes"));
        }
        var items = c.AddedItems.Select(i => "+ " + (Game.Item(i)?.Name ?? i)).Concat(c.RemovedItems.Select(i => "− " + (Game.Item(i)?.Name ?? i))).ToList();
        if (items.Count > 0) parts.Add(L.F("Items: {0}", string.Join(", ", items.Take(6)) + (items.Count > 6 ? "…" : "")));
        else if (c.ItemOrder) parts.Add(L.T("Item order"));
        if (c.Spells) parts.Add(L.F("Summoner spells: {0}", string.Join(" + ", c.NewSpells.Where(s => s != "").Select(s => Game.Spell(s)?.Name ?? s))));
        if (c.Skills) parts.Add(L.T("Skill order"));
        return parts.Count > 0 ? string.Join(" · ", parts) : L.T("its name or description");
    }

    /// <summary>Takes a published build down from the gallery, after asking. The build itself stays.</summary>
    public async Task UnpublishAsync(Build build, Action<Build> changed)
    {
        if (build.GalleryId is not { } id || build.GalleryKey is not { } key) return;
        if (!await ConfirmAsync(L.T("Take down from the gallery?"),
                L.F("\"{0}\" won't be in the build gallery anymore. Copies people already made stay theirs; your build stays here.", build.Name),
                L.T("Take down"))) return;
        try
        {
            await Gallery.UnpublishAsync(id, key);
        }
        catch (GalleryException ex) when (ex.Failure != GalleryFailure.NotOwner)
        {
            ShowToast(GalleryText.Failure(ex), ToastKind.Error);
            return;
        }
        // Not this device's key anymore (or gone): either way it isn't this build's to manage.
        await _repository.SetBuildGalleryAsync(build.Id, null, null, null);
        (build.GalleryId, build.GalleryKey, build.GalleryPublishedAt) = (null, null, null);
        changed(build);
        if (GalleryPage is { } page) _ = page.RefreshAsync();
        ShowToast(L.F("Took \"{0}\" down from the build gallery.", build.Name), ToastKind.Success);
    }
}
