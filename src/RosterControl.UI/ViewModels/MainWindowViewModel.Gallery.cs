using CommunityToolkit.Mvvm.ComponentModel;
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
