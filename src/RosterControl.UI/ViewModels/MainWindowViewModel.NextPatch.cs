using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using RosterControl.Core.GameData;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Next patch page: the test server's (PBE) changes against live, and the navigation dot shown when a test build
/// changed something since the page was last opened.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The <see cref="NextPatch.ChangedAt"/> of the preview last shown on the page (ISO 8601).</summary>
    internal const string NextPatchSeenKey = "nextPatch.seen";

    private readonly INextPatchService _nextPatch;
    private DispatcherTimer? _nextPatchTimer;

    public NextPatchViewModel? NextPatchPage { get; private set; }

    /// <summary>A test build changed something since the Next patch page was last opened.</summary>
    [ObservableProperty]
    private bool _hasUnseenNextPatch;

    public bool IsNextPatchSection => CurrentSection == Section.NextPatch;

    /// <summary>Looks for a new preview at startup and every 3 hours (the Worker checks the test server as often).</summary>
    private void StartNextPatchChecks()
    {
        if (!_nextPatch.IsConfigured) return;
        DispatcherTimer.RunOnce(() => _ = RefreshNextPatchAsync(), TimeSpan.FromSeconds(4));
        _nextPatchTimer ??= new DispatcherTimer(TimeSpan.FromHours(3), DispatcherPriority.Background, (_, _) => _ = RefreshNextPatchAsync());
        _nextPatchTimer.Start();
    }

    internal async Task RefreshNextPatchAsync()
    {
        try
        {
            var preview = await _nextPatch.GetAsync(false, CancellationToken.None);
            HasUnseenNextPatch = preview is not null && preview.ChangedAt > NextPatchSeen() && !IsNextPatchSection;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't check the next patch preview");
        }
    }

    private DateTimeOffset NextPatchSeen() =>
        DateTimeOffset.TryParse(_preferences.Get(NextPatchSeenKey, ""), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            ? at
            : DateTimeOffset.MinValue;

    /// <summary>The page showed <paramref name="preview"/>: the dot goes until a later test build changes something.</summary>
    internal void MarkNextPatchSeen(NextPatch preview)
    {
        if (preview.ChangedAt > NextPatchSeen()) _preferences.Set(NextPatchSeenKey, preview.ChangedAt.ToString("O", CultureInfo.InvariantCulture));
        HasUnseenNextPatch = false;
    }
}
