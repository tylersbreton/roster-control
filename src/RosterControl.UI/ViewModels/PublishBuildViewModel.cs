using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Model;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Publishing a build to the gallery (or updating the published one): a short description and an optional nickname.
/// The build's notes stay on the device.
/// </summary>
public sealed partial class PublishBuildViewModel : ObservableObject
{
    internal const string NicknameKey = "gallery.nickname";
    private readonly IShell _shell;
    private readonly Action _close;
    private readonly Action<Build> _published;

    public PublishBuildViewModel(IShell shell, Build build, string description, Action close, Action<Build> published)
    {
        _shell = shell;
        _close = close;
        _published = published;
        Build = build;
        _description = description;
        _nickname = shell.Preferences.Get(NicknameKey, "");
    }

    public Build Build { get; }
    public bool IsUpdate => Build.GalleryId is not null;
    public string TitleText => IsUpdate ? L.T("Update in the build gallery") : L.T("Publish to the build gallery");
    public string ButtonText => IsUpdate ? L.T("Update") : L.T("Publish");
    public string BusyText => IsUpdate ? L.T("Updating…") : L.T("Publishing…");
    public string BuildName => Build.Name;
    public string ChampionName => _shell.Game.Champion(Build.ChampionId)?.Name ?? Build.ChampionId;

    public string WhatText => L.F(
        "Anyone with Roster Control can see and copy \"{0}\" for {1}: its runes, items, summoner spells and skill order, with the description and nickname below. Your notes aren't shared. You can update it or take it down from this device.",
        Build.Name, ChampionName);

    public int DescriptionLength => GalleryRules.DescriptionLength;
    public int NicknameLength => GalleryRules.NicknameLength;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DescriptionCount), nameof(CanPublish))]
    private string _description;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPublish))]
    private string _nickname;

    // A problem said before sending goes once the text changes.
    partial void OnDescriptionChanged(string value) => Error = null;
    partial void OnNicknameChanged(string value) => Error = null;

    public string DescriptionCount => $"{Description.Length} / {GalleryRules.DescriptionLength}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPublish))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error is not null;
    public bool CanPublish => !IsBusy && Build.Name.Trim().Length > 0;

    /// <summary>What the gallery would turn down, said before sending (null when it's fine).</summary>
    private string? Check()
    {
        if (Build.Name.Trim().Length > GalleryRules.NameLength) return L.F("Shorten the build's name to {0} characters or fewer first.", GalleryRules.NameLength);
        if (GalleryRules.HasLink(Build.Name) || GalleryRules.HasLink(Description) || GalleryRules.HasLink(Nickname)) return L.T("Links aren't allowed in the gallery.");
        if (Description.Trim().Length > GalleryRules.DescriptionLength || Nickname.Trim().Length > GalleryRules.NicknameLength) return L.T("That's too long.");
        if (Build.Items.Blocks.Any(b => b.Name.Trim().Length > GalleryRules.NameLength || GalleryRules.HasLink(b.Name))) return L.T("An item block's name is too long or has a link.");
        return null;
    }

    [RelayCommand]
    private async Task PublishAsync()
    {
        if (!CanPublish) return;
        if (Check() is { } problem)
        {
            Error = problem;
            return;
        }
        Error = null;
        IsBusy = true;
        var updating = IsUpdate;
        try
        {
            await _shell.Saves.FlushAsync();
            var current = (await _shell.Repository.GetBuildsAsync(Build.ChampionId)).FirstOrDefault(b => b.Id == Build.Id) ?? Build;
            var upload = new GalleryUpload(current.ChampionId, current.Role, GalleryRules.PatchOf(current.GameVersion ?? _shell.Game.Version) ?? GalleryRules.PatchOf(_shell.Game.Version)!,
                current.Name.Trim(), Description.Trim(), Nickname.Trim(), GalleryBuildContent.Of(current));
            var now = DateTimeOffset.UtcNow;
            if (current.GalleryId is { } id && current.GalleryKey is { } key)
            {
                await _shell.Gallery.UpdateAsync(id, key, upload);
                await _shell.Repository.SetBuildGalleryAsync(current.Id, id, key, now);
            }
            else
            {
                var newKey = GalleryRules.NewKey();
                var newId = await _shell.Gallery.PublishAsync(upload, newKey);
                (current.GalleryId, current.GalleryKey) = (newId, newKey);
                await _shell.Repository.SetBuildGalleryAsync(current.Id, newId, newKey, now);
            }
            current.GalleryPublishedAt = now;
            (Build.GalleryId, Build.GalleryKey, Build.GalleryPublishedAt) = (current.GalleryId, current.GalleryKey, now);
            _shell.Preferences.Set(NicknameKey, Nickname.Trim());
            _shell.Preferences.Set(DescriptionKey(current.Id), Description.Trim());
            _close();
            _published(current);
            _shell.ShowToast(updating ? L.F("Updated \"{0}\" in the build gallery.", current.Name) : L.F("Published \"{0}\" to the build gallery.", current.Name), ToastKind.Success);
        }
        catch (GalleryException ex) when (ex.Failure is GalleryFailure.NotFound or GalleryFailure.NotOwner && IsUpdate)
        {
            // Taken down from the dashboard, or the key isn't this device's: publish it as a new build next time.
            await _shell.Repository.SetBuildGalleryAsync(Build.Id, null, null, null);
            (Build.GalleryId, Build.GalleryKey, Build.GalleryPublishedAt) = (null, null, null);
            Error = L.T("This build isn't in the gallery anymore. Publish it again to share it.");
            OnPropertyChanged(nameof(IsUpdate));
            OnPropertyChanged(nameof(TitleText));
            OnPropertyChanged(nameof(ButtonText));
            _published(Build);
        }
        catch (GalleryException ex)
        {
            Error = GalleryText.Failure(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Close() => _close();

    /// <summary>The description last published with a build, so an update starts from it.</summary>
    internal static string DescriptionKey(int buildId) => $"gallery.description.{buildId}";
}
