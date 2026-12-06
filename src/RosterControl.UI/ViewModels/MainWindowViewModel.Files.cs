using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Rules;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>A file the app saved: where it went, when it can be opened from the app (not when it went to the share sheet).</summary>
public sealed record SavedFile(string Name, string? Path);

/// <summary>
/// Saving and opening files. Desktop: save and open dialogs with real paths. iOS: files are written inside the app and
/// handed to the share sheet (which has Save to Files), and files picked in Files or opened from other apps are copied
/// in first, so the rest of the app can always read and write plain paths.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The type id the iOS app declares for <c>.rcroster</c> files (Info.plist).</summary>
    public const string RosterFileTypeId = "com.tylersbreton.rostercontrol.roster";

    /// <summary>Larger files aren't copied in: nothing the app opens comes close.</summary>
    private const long MaxIncomingBytes = 64L * 1024 * 1024;

    private readonly IFileSharer _sharer;
    private readonly List<string> _pendingFiles = [];

    /// <summary>Files on their way out (to the share sheet) or in (from Files and other apps).</summary>
    private string ExchangeDirectory => Path.Combine(_paths.CacheDirectory, "exchange");

    /// <summary>
    /// Saves a file the user asked for: <paramref name="write"/> writes it to the path it's given. Returns null when
    /// cancelled. Exceptions from <paramref name="write"/> are the caller's to report.
    /// </summary>
    public async Task<SavedFile?> SaveFileAsync(string title, string suggestedName, string extension, string typeName,
        Func<string, Task> write, string? startFolder = null)
    {
        if (_sharer.IsSupported)
        {
            var path = Path.Combine(NewExchangeFolder("out"), suggestedName);
            await write(path);
            return await _sharer.ShareFileAsync(path, title) ? new SavedFile(suggestedName, null) : null;
        }
        if (_topLevel?.Invoke()?.StorageProvider is not { } storage) return null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            FileTypeChoices = [FileType(extension, typeName)],
            SuggestedStartLocation = startFolder is not null
                ? await storage.TryGetFolderFromPathAsync(startFolder)
                : await storage.TryGetWellKnownFolderAsync(extension == "png" ? WellKnownFolder.Pictures : WellKnownFolder.Documents),
        });
        if (file?.TryGetLocalPath() is not { } local) return null;
        await write(local);
        return new SavedFile(Path.GetFileName(local), local);
    }

    /// <returns>A path the app can read, or null when cancelled (or the file couldn't be read, with a toast).</returns>
    public async Task<string?> PickOpenFileAsync(string title, string extension, string typeName, string? startFolder = null)
    {
        if (_topLevel?.Invoke()?.StorageProvider is not { } storage) return null;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [FileType(extension, typeName)],
            SuggestedStartLocation = startFolder is not null
                ? await storage.TryGetFolderFromPathAsync(startFolder)
                : await storage.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads),
        });
        if (files.Count == 0) return null;
        // Desktop: the file itself. Phones: the picked file is only readable through the picker's access, so copy it in.
        if (!DeviceInfo.IsTouch && files[0].TryGetLocalPath() is { } local && File.Exists(local)) return local;
        return await CopyInAsync(files[0]);
    }

    private static FilePickerFileType FileType(string extension, string typeName) => new(typeName)
    {
        Patterns = [$"*.{extension}"],
        AppleUniformTypeIdentifiers = extension switch
        {
            "json" => ["public.json"],
            "png" => ["public.png"],
            "csv" => ["public.comma-separated-values-text"],
            SharedRosterFile.Extension => [RosterFileTypeId],
            _ => ["public.data"],
        },
        MimeTypes = extension switch
        {
            "json" => ["application/json"],
            "png" => ["image/png"],
            "csv" => ["text/csv"],
            _ => ["application/octet-stream"],
        },
    };

    /// <summary>Copies a picked or received file into the app; null (with a toast) when it can't be read.</summary>
    private async Task<string?> CopyInAsync(IStorageItem item)
    {
        if (item is not IStorageFile file)
        {
            ShowToast(L.F("\"{0}\" is a folder. Choose a file.", item.Name), ToastKind.Warning);
            return null;
        }
        var path = Path.Combine(NewExchangeFolder("in"), SafeFileName(file.Name));
        try
        {
            var size = (await file.GetBasicPropertiesAsync()).Size;
            if (size > (ulong)MaxIncomingBytes)
            {
                ShowToast(L.F("\"{0}\" is too large to open.", file.Name), ToastKind.Warning);
                return null;
            }
            await using var source = await file.OpenReadAsync();
            await using var target = File.Create(path);
            await source.CopyToAsync(target);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger.LogWarning(ex, "Couldn't read {File}", file.Name);
            ShowToast(L.F("Couldn't read \"{0}\": {1}", file.Name, ex.Message), ToastKind.Error);
            return null;
        }
    }

    private string NewExchangeFolder(string kind)
    {
        // A folder per file keeps its name (the share sheet and the import dialog show it) without clashes.
        var dir = Path.Combine(ExchangeDirectory, kind, Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string SafeFileName(string name)
    {
        var safe = string.Concat(Path.GetFileName(name).Split(Path.GetInvalidFileNameChars())).Trim();
        return safe.Length == 0 ? "file" : safe;
    }

    /// <summary>Removes exchanged files from earlier sessions (anything older than an hour).</summary>
    private void CleanExchangeFolder()
    {
        try
        {
            if (!Directory.Exists(ExchangeDirectory)) return;
            var cutoff = DateTime.UtcNow.AddHours(-1);
            foreach (var dir in Directory.EnumerateDirectories(ExchangeDirectory).SelectMany(Directory.EnumerateDirectories))
                if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                    Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation(ex, "Couldn't clean up shared files");
        }
    }

    // ── Files opened from other apps ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Files the system asks the app to open (iOS: from Files, Mail, AirDrop or a share sheet). Shared rosters open the
    /// add-roster dialog; backups ask before replacing everything. Waits for startup when the app is still loading.
    /// </summary>
    public async Task ReceiveFilesAsync(IEnumerable<IStorageItem> items)
    {
        foreach (var item in items)
        {
            var path = await CopyInAsync(item);
            DeleteInboxCopy(item);
            if (path is null) continue;
            Dispatcher.UIThread.VerifyAccess();
            if (_game is null || IsLoading) _pendingFiles.Add(path);
            else await OpenReceivedFileAsync(path);
        }
    }

    private void DeleteInboxCopy(IStorageItem item)
    {
        if (DeviceInfo.InboxDirectory is not { } inbox || item.TryGetLocalPath() is not { } local) return;
        if (!Path.GetFullPath(local).StartsWith(Path.GetFullPath(inbox) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return;
        try
        {
            File.Delete(local);
            if (!Directory.EnumerateFileSystemEntries(inbox).Any()) Directory.Delete(inbox);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogInformation(ex, "Couldn't delete {File} from the inbox", item.Name);
        }
    }

    private async Task OpenPendingFilesAsync()
    {
        var files = _pendingFiles.ToList();
        _pendingFiles.Clear();
        foreach (var path in files) await OpenReceivedFileAsync(path);
    }

    /// <summary>Opens a file by its type (also used by tests).</summary>
    public async Task OpenReceivedFileAsync(string path)
    {
        var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (extension == SharedRosterFile.Extension && Rosters is { } rosters)
        {
            await NavigateAsync(Section.Rosters);
            await rosters.OpenSharedRosterFileAsync(path);
        }
        else if (extension == "json" && Settings is { } settings)
        {
            await NavigateAsync(Section.Settings);
            await settings.ImportFromFileAsync(path);
        }
        else
        {
            ShowToast(L.F("Roster Control can't open \"{0}\". It opens backups (.json) and shared rosters (.{1}).", Path.GetFileName(path), SharedRosterFile.Extension), ToastKind.Warning);
        }
    }
}
