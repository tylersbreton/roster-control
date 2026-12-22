using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Sync;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Settings → Sync → the devices that sync: named after their kind until renamed (from any device), and removable from
/// another device, which moves the rest to a new key (<see cref="Data.SyncEngine.RemoveDeviceAsync"/>).
/// </summary>
public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSyncDevices))]
    private IReadOnlyList<SyncDeviceRowViewModel> _syncDevices = [];

    public bool HasSyncDevices => SyncDevices.Count > 0;

    /// <summary>What this device is, in English (stored in the synced data, shown translated).</summary>
    internal static string ThisDeviceKind() =>
        OperatingSystem.IsIOS() ? (Services.DeviceInfo.IsPhone ? "iPhone" : "iPad")
        : OperatingSystem.IsAndroid() ? (Services.DeviceInfo.IsPhone ? "Android phone" : "Android tablet")
        : OperatingSystem.IsMacOS() ? "Mac"
        : OperatingSystem.IsWindows() ? "Windows PC"
        : "Linux PC";

    /// <summary>A device kind as shown (the stored kinds are English).</summary>
    internal static string KindText(string kind) => kind switch
    {
        "iPhone" => L.T("iPhone"),
        "iPad" => L.T("iPad"),
        "Android phone" => L.T("Android phone"),
        "Android tablet" => L.T("Android tablet"),
        "Mac" => L.T("Mac"),
        "Windows PC" => L.T("Windows PC"),
        "Linux PC" => L.T("Linux PC"),
        _ => kind,
    };

    internal void RefreshSyncDevices() =>
        SyncDevices = _sync is { IsOn: true } sync ? sync.Devices.Select(d => new SyncDeviceRowViewModel(this, d)).ToList() : [];

    internal async Task RenameSyncDeviceAsync(SyncDevice device, string name)
    {
        if (_sync is null || name.Trim().Length == 0 || name.Trim() == device.Name) return;
        try
        {
            await Task.Run(() => _sync.RenameDeviceAsync(device.Id, name));
        }
        catch (Exception ex) when (ex is SyncServerException or SyncFormatException or InvalidDataException or IOException)
        {
            // Renamed here; it reaches the others with the next sync.
            _logger.LogInformation("Renaming a device synced later: {Message}", ex.Message);
        }
        RefreshSyncDevices();
    }

    internal async Task RemoveSyncDeviceAsync(SyncDevice device)
    {
        if (_sync is null || device.IsThis) return;
        var name = device.Name == device.Kind ? KindText(device.Kind) : device.Name;
        if (!await ConfirmAsync(L.F("Remove {0}?", name),
                L.T("It stops syncing the next time it tries, and keeps the data it has. Your other devices switch to a new key by themselves, so it can't read anything synced from now on. To add it back later, use Add a device."),
                L.T("Remove")))
            return;
        IsSyncBusy = true;
        try
        {
            await _saves.FlushAsync();
            await Task.Run(() => _sync.RemoveDeviceAsync(device.Id));
            SyncProblem = null;
            ShowToast(L.F("Removed {0} from sync.", name), ToastKind.Success);
        }
        catch (Exception ex) when (ex is SyncServerException or SyncFormatException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Removing a device failed");
            ShowToast(L.T("Couldn't remove it: ") + Describe(ex), ToastKind.Error);
        }
        finally
        {
            IsSyncBusy = false;
            IsSyncOn = _sync.IsOn;
            RefreshSyncDevices();
            OnPropertyChanged(nameof(SyncStatus));
        }
    }
}

/// <summary>A device in Settings → Sync.</summary>
public sealed partial class SyncDeviceRowViewModel(MainWindowViewModel shell, SyncDevice device) : ObservableObject
{
    public SyncDevice Device => device;
    public string Name => device.Name == device.Kind ? MainWindowViewModel.KindText(device.Kind) : device.Name;
    public bool IsThis => device.IsThis;
    public bool IsOther => !device.IsThis;
    public string Icon => device.Kind switch
    {
        "iPhone" or "Android phone" => "smartphone",
        "iPad" or "Android tablet" => "tablet",
        "Mac" => "laptop",
        _ => "monitor",
    };

    public string Detail => device.IsThis
        ? L.T("This device")
        : device.LastSeen is { } seen
            ? (DateTimeOffset.UtcNow - seen < TimeSpan.FromDays(1) ? L.T("Synced today") : L.F("Last synced {0}", seen.ToLocalTime().ToString("d", L.Culture)))
            : "";

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private string _editName = "";

    [RelayCommand]
    private void StartRename()
    {
        EditName = Name;
        IsEditing = true;
    }

    [RelayCommand]
    private Task SaveRenameAsync()
    {
        IsEditing = false;
        return shell.RenameSyncDeviceAsync(device, EditName);
    }

    [RelayCommand]
    private void CancelRename() => IsEditing = false;

    [RelayCommand]
    private Task RemoveAsync() => shell.RemoveSyncDeviceAsync(device);
}
