using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Sync;
using RosterControl.Data;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Sync between devices (1.18): off until turned on in Settings. Once on, it syncs at startup, a few seconds after each
/// change, when the app comes back to the screen or its window is focused, and every half hour while open (<see cref="SyncEngine"/>).
/// Another device joins with a code (share code kind <see cref="Core.Rules.ShareCode.SyncKind"/>, the space's secret).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private static readonly TimeSpan SyncAfterChange = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan SyncEvery = TimeSpan.FromMinutes(30);

    private SyncEngine? _sync;
    private DispatcherTimer? _syncDebounce;
    private DispatcherTimer? _syncPoll;
    private DispatcherTimer? _syncClock;
    private bool _syncAgain;
    private bool _syncRefreshPending;

    /// <summary>Whether this device syncs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SyncStatus), nameof(IsSyncOff))]
    private bool _isSyncOn;

    public bool IsSyncOff => !IsSyncOn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SyncStatus), nameof(CanSyncNow))]
    private bool _isSyncing;

    /// <summary>Why the last sync didn't finish (null when it did).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SyncStatus), nameof(HasSyncProblem))]
    private string? _syncProblem;

    public bool HasSyncProblem => SyncProblem is not null;

    /// <summary>A turn-on, join or stop is under way (Settings buttons wait).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSyncNow))]
    private bool _isSyncBusy;

    public bool CanSyncNow => !IsSyncing && !IsSyncBusy;

    /// <summary>Settings → Sync: when it last synced, or what's wrong.</summary>
    public string SyncStatus
    {
        get
        {
            if (!IsSyncOn) return L.T("Off. Your data stays on this device.");
            if (IsSyncing) return L.T("Syncing…");
            if (SyncProblem is { } problem) return problem;
            return _sync?.LastSync is { } last ? L.F("Synced {0}", Ago(last)) : L.T("Not synced yet");
        }
    }

    internal static string Ago(DateTimeOffset when)
    {
        var span = DateTimeOffset.UtcNow - when;
        if (span < TimeSpan.FromMinutes(1)) return L.T("just now");
        if (span < TimeSpan.FromHours(1)) return L.P("{0} minute ago", "{0} minutes ago", (int)span.TotalMinutes);
        if (span < TimeSpan.FromDays(1)) return L.P("{0} hour ago", "{0} hours ago", (int)span.TotalHours);
        return when.ToLocalTime().ToString("g");
    }

    /// <summary>Startup: syncs now and then on changes, resume and every few minutes, if this device syncs.</summary>
    private void InitSync()
    {
        _sync = _syncEngine;
        _sync.DeviceKind = ThisDeviceKind();
        IsSyncOn = _sync.IsOn;
        RefreshSyncDevices();
        _repository.Written += (_, _) => Dispatcher.UIThread.Post(ScheduleSync);
        if (IsSyncOn) _ = SyncNowAsync(quiet: true);
        _syncPoll = new DispatcherTimer(SyncEvery, DispatcherPriority.Background, (_, _) => { if (IsSyncOn) _ = SyncNowAsync(quiet: true); });
        _syncPoll.Start();
        // Keeps "Synced 3 minutes ago" current while Settings is open.
        _syncClock = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) => { if (IsSyncOn) OnPropertyChanged(nameof(SyncStatus)); });
        _syncClock.Start();
    }

    /// <summary>A change reached the database: sync a few seconds later (several changes in a row sync once).</summary>
    private void ScheduleSync()
    {
        if (!IsSyncOn) return;
        _syncDebounce ??= new DispatcherTimer(SyncAfterChange, DispatcherPriority.Background, (_, _) =>
        {
            _syncDebounce?.Stop();
            _ = SyncNowAsync(quiet: true);
        });
        _syncDebounce.Stop();
        _syncDebounce.Start();
    }

    /// <summary>The app came back to the screen (phones and tablets) or its window was focused again.</summary>
    public void OnAppResumed()
    {
        if (IsSyncOn && !IsLoading && (_sync?.LastSync is not { } last || DateTimeOffset.UtcNow - last > TimeSpan.FromSeconds(30)))
            _ = SyncNowAsync(quiet: true);
        if (!IsLoading) _ = CheckGalleryCopiesAsync();
        if (!IsLoading) _ = CheckFeedbackAsync();
        if (!IsLoading) _ = CheckGalleryPicksAsync();
    }

    /// <summary>The app is going to the background (phones and tablets): send what changed while it can.</summary>
    public async Task OnAppBackgroundAsync()
    {
        if (!IsSyncOn) return;
        _syncDebounce?.Stop();
        await SyncNowAsync(quiet: true);
    }

    [RelayCommand]
    private Task SyncNow() => SyncNowAsync(quiet: false);

    /// <summary>
    /// One sync; <paramref name="quiet"/> keeps problems to the status line (a network blip isn't worth a toast). During
    /// a sync, asks for another round after it and waits for both.
    /// </summary>
    public Task SyncNowAsync(bool quiet)
    {
        if (_sync is null || !IsSyncOn || _game is null) return Task.CompletedTask;
        if (_syncRun is { IsCompleted: false } running)
        {
            _syncAgain = true;
            return running;
        }
        return _syncRun = RunSyncAsync(quiet);
    }

    private Task? _syncRun;

    private async Task RunSyncAsync(bool quiet)
    {
        IsSyncing = true;
        try
        {
            do
            {
                _syncAgain = false;
                if (_syncRefreshPending) await RefreshIfSyncedAsync();
                await _saves.FlushAsync();
                var outcome = await Task.Run(() => _sync!.SyncAsync());
                SyncProblem = null;
                if (outcome.Removed)
                {
                    IsSyncOn = false;
                    ShowToast(L.T("This device was removed from sync on another device. It keeps its data."), ToastKind.Info);
                }
                else if (outcome.Stopped)
                {
                    IsSyncOn = false;
                    ShowToast(L.T("Sync was stopped on another device. This device keeps its data."), ToastKind.Info);
                }
                foreach (var name in outcome.Joined ?? [])
                    ShowToast(L.F("{0} joined sync.", KindText(name)), ToastKind.Info);
                RefreshSyncDevices();
                if (outcome.Received > 0) await RefreshAfterSyncAsync();
            } while (_syncAgain && IsSyncOn);
        }
        catch (Exception ex) when (ex is SyncServerException or SyncFormatException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            SyncProblem = Describe(ex);
            _logger.LogWarning(ex, "Sync failed");
            if (!quiet) ShowToast(SyncProblem, ToastKind.Warning);
        }
        catch (Exception ex)
        {
            SyncProblem = L.T("Couldn't sync. It tries again in a few minutes.");
            _logger.LogError(ex, "Sync failed");
            if (!quiet) ShowToast(SyncProblem, ToastKind.Error);
        }
        finally
        {
            IsSyncing = false;
            OnPropertyChanged(nameof(SyncStatus));
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        SyncServerException { Failure: SyncFailure.Network } => L.T("Offline. Changes sync when you're back online."),
        SyncServerException { Failure: SyncFailure.TooLarge } => L.T("There's too much to sync. Remove some builds or notes, or move data with a backup instead."),
        SyncServerException { Failure: SyncFailure.TooMany } => L.T("Too many syncs from this network. It tries again later."),
        SyncServerException { Failure: SyncFailure.Unauthorized } => L.T("This device can't open the synced copy anymore. Stop syncing, then join again with a new code."),
        SyncFormatException or InvalidDataException => L.T("Another device has a newer version of Roster Control. Update this one to keep syncing."),
        _ => L.T("Couldn't sync. It tries again in a few minutes."),
    };

    /// <summary>Changes from the other devices are in the database: rebuild the pages and come back to the same place.</summary>
    private async Task RefreshAfterSyncAsync()
    {
        // Not under an open dialog: it would lose what's being typed there. The next sync or page change does it.
        if (Dialog is not null || ShareCode is not null || IsLoading)
        {
            _syncRefreshPending = true;
            return;
        }
        _syncRefreshPending = false;
        var section = CurrentSection;
        var champion = CurrentPage as ChampionDetailViewModel;
        CreatePages();
        if (champion is not null && _game?.Champion(champion.Champion.Id) is not null)
        {
            await NavigateAsync(Section.Rosters);
            await OpenChampionAsync(champion.Champion.Id, (ChampionTab)champion.SelectedTab, null, replace: false);
        }
        else await NavigateAsync(IsTransient(section) ? Section.Rosters : section);
    }

    /// <summary>A refresh that waited for a dialog to close (when it closes, or at the next sync).</summary>
    private async Task RefreshIfSyncedAsync()
    {
        if (_syncRefreshPending && Dialog is null && ShareCode is null) await RefreshAfterSyncAsync();
    }

    // ── Settings → Sync ────────────────────────────────────────────────────────────────────────────

    /// <summary>The first device: makes a new sync and sends everything here.</summary>
    [RelayCommand]
    private async Task TurnOnSyncAsync()
    {
        if (_sync is null || IsSyncOn) return;
        IsSyncBusy = true;
        try
        {
            await _saves.FlushAsync();
            await Task.Run(() => _sync.StartAsync());
            IsSyncOn = true;
            SyncProblem = null;
            RefreshSyncDevices();
            ShowToast(L.T("Sync is on. Add your other devices with a code."), ToastKind.Success);
        }
        catch (Exception ex) when (ex is SyncServerException or IOException or UnauthorizedAccessException)
        {
            // Not on the server yet: nothing to undo there, and this device shouldn't think it syncs.
            try { await _sync.StopAsync(deleteServerCopy: false); } catch (IOException) { }
            IsSyncOn = false;
            _logger.LogWarning(ex, "Turning sync on failed");
            ShowToast(L.T("Couldn't turn sync on: ") + Describe(ex), ToastKind.Error);
        }
        finally
        {
            IsSyncBusy = false;
            OnPropertyChanged(nameof(SyncStatus));
        }
    }

    /// <summary>Shows the code (and QR code) another device enters to join.</summary>
    [RelayCommand]
    private async Task AddSyncDeviceAsync()
    {
        if (_sync?.Secret is not { } secret) return;
        await ShareByCodeAsync(Core.Rules.ShareCode.SyncKind, L.T("this device's sync"), () => Task.FromResult(secret));
    }

    /// <summary>Joining from Settings: the code from the other device (the usual share code dialog).</summary>
    [RelayCommand]
    private Task JoinSyncAsync() => EnterShareCodeAsync();

    /// <summary>A sync code arrived: join, keeping this device's data (merged in) when it has any.</summary>
    internal async Task JoinSyncAsync(string secret)
    {
        if (_sync is null) return;
        if (!SyncSpace.IsSecret(secret))
        {
            ShowToast(L.T("That code isn't a sync code."), ToastKind.Warning);
            return;
        }
        if (IsSyncOn)
        {
            if (_sync.Secret == secret)
            {
                ShowToast(L.T("This device already syncs with that one."), ToastKind.Info);
                return;
            }
            if (!await ConfirmAsync(L.T("Switch syncs?"), L.T("This device already syncs with other devices. It stops syncing with them and joins the new ones instead."), L.T("Switch"), danger: false))
                return;
        }
        await _saves.FlushAsync();
        var how = SyncJoin.Replace;
        if (await _repository.HasOwnDataAsync())
        {
            var choice = await ChooseAsync(L.T("Sync this device's data too?"),
                L.T("This device has its own rosters, builds or notes. Merge adds them to the synced data, so every device gets them: rosters with the same name become one, and where both have notes for the same champion, the synced ones are kept. Replace swaps what's here for the synced data.\n\nA backup of this device's data is saved first."),
                L.T("Join and merge"), L.T("Replace this device's data"), danger: false);
            if (choice == DialogChoice.Cancel) return;
            how = choice == DialogChoice.Alt ? SyncJoin.Replace : SyncJoin.Merge;
        }
        IsSyncBusy = true;
        try
        {
            // Whatever happens next, what's here now can be restored (Settings → Import).
            var backup = Path.Combine(_paths.BackupDirectory, $"before-sync-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            await _backups.ExportToFileAsync(backup, _game?.Version);
            if (IsSyncOn) await _sync.StopAsync(deleteServerCopy: false);
            IsSyncOn = false;
            var outcome = await Task.Run(() => _sync.JoinAsync(secret, how));
            IsSyncOn = true;
            SyncProblem = null;
            RefreshSyncDevices();
            CreatePages();
            await NavigateAsync(Section.Settings);
            ShowToast(outcome.Received > 0 || how == SyncJoin.Replace ? L.T("Sync is on: this device has the synced data.") : L.T("Sync is on."), ToastKind.Success);
        }
        catch (Exception ex) when (ex is SyncServerException or SyncFormatException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Joining a sync failed");
            IsSyncOn = _sync.IsOn;
            ShowToast(ex is SyncServerException { Failure: SyncFailure.Unauthorized }
                ? L.T("That sync isn't on the server anymore. Ask the other device for a new code.")
                : L.T("Couldn't join: ") + Describe(ex), ToastKind.Error);
        }
        finally
        {
            IsSyncBusy = false;
            OnPropertyChanged(nameof(SyncStatus));
        }
    }

    /// <summary>Stops syncing here; the others go on.</summary>
    [RelayCommand]
    private Task StopSyncAsync() => StopSyncAsync(everywhere: false);

    /// <summary>Stops syncing everywhere and deletes the synced copy from the server.</summary>
    [RelayCommand]
    private Task StopSyncEverywhereAsync() => StopSyncAsync(everywhere: true);

    private async Task StopSyncAsync(bool everywhere)
    {
        if (_sync is null || !IsSyncOn) return;
        var ok = everywhere
            ? await ConfirmAsync(L.T("Stop syncing on every device?"),
                L.T("The synced copy is deleted from the server, and your other devices stop syncing the next time they try. Every device keeps the data it has."),
                L.T("Stop and delete"))
            : await ConfirmAsync(L.T("Stop syncing on this device?"),
                L.T("This device keeps its data, but changes no longer go to or come from your other devices. They go on syncing with each other."),
                L.T("Stop syncing"), danger: false);
        if (!ok) return;
        IsSyncBusy = true;
        try
        {
            _syncDebounce?.Stop();
            await _sync.StopAsync(everywhere);
            IsSyncOn = false;
            SyncProblem = null;
            RefreshSyncDevices();
            ShowToast(everywhere ? L.T("Sync stopped, and the synced copy is deleted.") : L.T("Sync stopped on this device."), ToastKind.Success);
        }
        catch (Exception ex) when (ex is SyncServerException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Stopping sync failed");
            ShowToast(L.T("Couldn't delete the synced copy: ") + Describe(ex), ToastKind.Error);
        }
        finally
        {
            IsSyncBusy = false;
            OnPropertyChanged(nameof(SyncStatus));
        }
    }
}
