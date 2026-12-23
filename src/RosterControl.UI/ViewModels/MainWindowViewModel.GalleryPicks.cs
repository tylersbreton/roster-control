using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Rules;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Gallery picks for your rosters: once a week (the first time the app runs from Monday on), the most-copied new
/// gallery builds for champions in your rosters, said in a toast and shown at the top of the Build gallery page.
/// Worked out here from the week's list everyone gets, so nothing about your rosters is sent (<see cref="GalleryPicks"/>).
/// </summary>
public sealed partial class MainWindowViewModel
{
    internal const string GalleryPicksOnKey = "gallery.picksOn";
    private bool _checkingPicks;

    /// <summary>Settings: the weekly gallery picks (on by default).</summary>
    [ObservableProperty]
    private bool _galleryPicksOn;

    partial void OnGalleryPicksOnChanged(bool value)
    {
        _preferences.Set(GalleryPicksOnKey, value);
        GalleryPage?.RefreshPicks();
        if (value && !IsLoading) _ = CheckGalleryPicksAsync();
    }

    /// <summary>
    /// Works out this week's picks if they aren't yet (and the switch is on), and says so when there are any. A failed
    /// check leaves the week open, so the next start or return to the app tries again.
    /// </summary>
    public async Task CheckGalleryPicksAsync()
    {
        if (_checkingPicks || !GalleryPicksOn) return;
        var week = GalleryPicks.WeekOf(DateTime.Now);
        if (_preferences.Get(GalleryPicksState.Key, new GalleryPicksState()).Week == week) return;
        _checkingPicks = true;
        try
        {
            var spots = new List<GalleryPicks.Spot>();
            foreach (var roster in await _repository.GetRostersAsync())
                spots.AddRange(GalleryPicks.SpotsOf(await _repository.GetGroupsAsync(roster.Id)));
            if (spots.Count == 0) return;
            var builds = await _repository.GetAllBuildsAsync();
            var skip = builds.SelectMany(b => new[] { b.GalleryId, b.CopiedFromId }).OfType<string>().ToHashSet(StringComparer.Ordinal);
            var picks = GalleryPicks.Choose(await Gallery.WeekAsync(), spots, skip);
            _preferences.Set(GalleryPicksState.Key, new GalleryPicksState { Week = week, Builds = [.. picks] });
            GalleryPage?.RefreshPicks();
            if (picks.Count == 0) return;
            var text = L.P("{0} new build in the gallery for your rosters this week.", "{0} new builds in the gallery for your rosters this week.", picks.Count);
            ShowToast(text, ToastKind.Info, L.T("Show"), () => NavigateAsync(Section.Gallery));
            Notify(NotificationKind.Gallery, L.T("Build gallery"), text, toast: false);
        }
        catch (GalleryException ex)
        {
            _logger.LogInformation("Gallery picks: {Failure}", ex.Failure);
        }
        finally
        {
            _checkingPicks = false;
        }
    }
}

/// <summary>This week's gallery picks, kept until next week's are worked out.</summary>
public sealed class GalleryPicksState
{
    internal const string Key = "gallery.picks";

    /// <summary>The week they're for (<see cref="GalleryPicks.WeekOf"/>); empty before the first.</summary>
    public string Week { get; set; } = "";
    public List<GalleryBuild> Builds { get; set; } = [];
    /// <summary>Hidden from the gallery page until next week's picks.</summary>
    public bool Hidden { get; set; }
}
