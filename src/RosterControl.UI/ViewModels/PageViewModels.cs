using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Abstractions;
using RosterControl.Data;

namespace RosterControl.UI.ViewModels;

/// <summary>All champions, with what you have recorded for each (roster, builds, matchups, tags).</summary>
public sealed partial class LibraryViewModel : ObservableObject, IPage
{
    private readonly IShell _shell;
    private Dictionary<string, List<string>> _tags = new(StringComparer.OrdinalIgnoreCase);

    public LibraryViewModel(IShell shell)
    {
        _shell = shell;
        Browser = new ChampionBrowserViewModel(shell.Game);
        Browser.ExtraFilter = Filter;
        Browser.ExtraFiltersActive = () => OnlyRoster || NotInRoster || OnlyWithBuilds || SelectedTag != "Any tag";
        Browser.ResetExtraFilters = () =>
        {
            OnlyRoster = false;
            NotInRoster = false;
            OnlyWithBuilds = false;
            SelectedTag = "Any tag";
        };
        _onlyRoster = shell.Preferences.Get("library.onlyRoster", false);
        _notInRoster = !_onlyRoster && shell.Preferences.Get("library.notInRoster", false);
        _onlyWithBuilds = shell.Preferences.Get("library.onlyWithBuilds", false);
        _selectedTag = shell.Preferences.Get("library.tag", "Any tag");
        Browser.ExtraChips = ExtraChips;
        Browser.Remember(shell.Preferences, "library.browser");
    }

    public string Title => "Champions";
    public ChampionBrowserViewModel Browser { get; }

    [ObservableProperty]
    private bool _onlyRoster;

    /// <summary>Champions in no group of the active roster (the opposite of <see cref="OnlyRoster"/>).</summary>
    [ObservableProperty]
    private bool _notInRoster;

    [ObservableProperty]
    private bool _onlyWithBuilds;

    [ObservableProperty]
    private IReadOnlyList<string> _tagOptions = ["Any tag"];

    [ObservableProperty]
    private string _selectedTag = "Any tag";

    public bool HasTags => TagOptions.Count > 1;

    partial void OnOnlyRosterChanged(bool value)
    {
        _shell.Preferences.Set("library.onlyRoster", value);
        if (value) NotInRoster = false;
        Browser.Refilter();
    }

    partial void OnNotInRosterChanged(bool value)
    {
        _shell.Preferences.Set("library.notInRoster", value);
        if (value) OnlyRoster = false;
        Browser.Refilter();
    }

    partial void OnOnlyWithBuildsChanged(bool value)
    {
        _shell.Preferences.Set("library.onlyWithBuilds", value);
        Browser.Refilter();
    }

    partial void OnSelectedTagChanged(string value)
    {
        if (value is not null) _shell.Preferences.Set("library.tag", value);
        Browser.Refilter();
    }

    private IEnumerable<FilterChip> ExtraChips()
    {
        if (SelectedTag is { } tag && tag != "Any tag") yield return new FilterChip(tag, () => SelectedTag = "Any tag");
        if (OnlyRoster) yield return new FilterChip("In my roster", () => OnlyRoster = false);
        if (NotInRoster) yield return new FilterChip("Not in roster", () => NotInRoster = false);
        if (OnlyWithBuilds) yield return new FilterChip("Has builds", () => OnlyWithBuilds = false);
    }

    /// <summary>Enter in the search box: open the best match.</summary>
    [RelayCommand]
    private void OpenFirst()
    {
        if (Browser.FirstTile is { } tile) Open(tile);
    }
    partial void OnTagOptionsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasTags));

    private bool Filter(ChampionTileViewModel t) =>
        (!OnlyRoster || t.IsInRoster)
        && (!NotInRoster || !t.IsInRoster)
        && (!OnlyWithBuilds || t.HasBuilds)
        && (SelectedTag == "Any tag" || (_tags.TryGetValue(t.Id, out var tags) && tags.Contains(SelectedTag, StringComparer.OrdinalIgnoreCase)));

    public async Task OnNavigatedToAsync()
    {
        var counts = await _shell.Repository.GetChampionCountsAsync();
        var groups = await _shell.Repository.GetGroupsAsync();
        var membership = groups.SelectMany(g => g.Entries).GroupBy(e => e.ChampionId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var t in Browser.All)
        {
            counts.TryGetValue(t.Id, out var c);
            t.BuildCount = c.Builds;
            t.MatchupCount = c.Matchups;
            t.GroupCount = membership.TryGetValue(t.Id, out var n) ? n : 0;
        }
        var profiles = await _shell.Repository.GetProfilesAsync();
        _tags = profiles.ToDictionary(p => p.ChampionId, p => p.Tags, StringComparer.OrdinalIgnoreCase);
        var selected = SelectedTag;
        TagOptions = new[] { "Any tag" }.Concat(profiles.SelectMany(p => p.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)).ToList();
        SelectedTag = TagOptions.Contains(selected) ? selected : "Any tag";
        Browser.Refilter();
        Browser.Meta = await _shell.GetMetaIndexAsync();
    }

    [RelayCommand]
    private void Open(ChampionTileViewModel tile) => _shell.OpenChampion(tile.Id, null, Browser.Sequence("Champions"));
}

public sealed partial class SettingsViewModel : ObservableObject, IPage
{
    private readonly MainWindowViewModel _main;
    private readonly IAppPaths _paths;
    private readonly BackupService _backups;

    public SettingsViewModel(MainWindowViewModel main, IAppPaths paths, BackupService backups)
    {
        _main = main;
        _paths = paths;
        _backups = backups;
    }

    public string Title => "Settings";
    public string DataFolder => _paths.Root;
    public string StorageText => Services.DeviceInfo.IsTouch
        ? "Your rosters, builds and notes are stored on this device, inside the app, and included in its iCloud or computer backups. To move them to another device, use Backup & restore below."
        : _paths.Mode switch
    {
        StorageMode.Portable => "Portable: data is stored in the data folder of this copy of the app, so each copy has its own rosters. Updates never touch it.",
        StorageMode.Explicit => "Data is stored in the folder given with --data.",
        _ => "Data is stored in your user profile because the application folder is not writable.",
    };
    public string DatabasePath => _paths.DatabasePath;

    [ObservableProperty]
    private string _gameVersion = "";

    [ObservableProperty]
    private string _gameDataStatus = "";

    [ObservableProperty]
    private IReadOnlyList<string> _warnings = [];

    [ObservableProperty]
    private string _backupStatus = "";

    [ObservableProperty]
    private bool _isBusy;

    public bool HasWarnings => Warnings.Count > 0;
    partial void OnWarningsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasWarnings));

    // ── App version & updates ──────────────────────────────────────────────────────────────────────

    public string AppVersion => _main.Updates.CurrentVersion;
    public string ReleasesUrl => Services.AppLinks.RepositoryUrl + "/releases";
    public const string SponsorUrl = "https://github.com/sponsors/tylersbreton";
    public bool UpdatesSupported => _main.Updates.IsSupported;
    public bool IsUpdateReady => _main.Updates.State == Services.AppUpdateState.ReadyToRestart;
    public bool CanCheckForUpdates => UpdatesSupported && _main.Updates.State is not (Services.AppUpdateState.Checking or Services.AppUpdateState.Downloading or Services.AppUpdateState.ReadyToRestart);

    public string UpdateStatus
    {
        get
        {
            var u = _main.Updates;
            var checkedAt = u.LastChecked is { } t ? $" (checked {t:t})" : "";
            return u.State switch
            {
                Services.AppUpdateState.NotSupported => "Development build — updates are only available in releases downloaded from GitHub.",
                Services.AppUpdateState.Checking => "Checking GitHub for a new version…",
                Services.AppUpdateState.Downloading => $"Downloading version {u.AvailableVersion}… {u.DownloadProgress}%",
                Services.AppUpdateState.ReadyToRestart => $"Version {u.AvailableVersion} is downloaded and ready. Restart to update — your data is kept.",
                Services.AppUpdateState.UpToDate => "You have the latest version" + checkedAt + ".",
                Services.AppUpdateState.Failed => $"Couldn't check for updates{checkedAt}: {u.LastError} It will try again later.",
                _ => "Checks for updates at startup and every 4 hours.",
            };
        }
    }

    public void RefreshUpdateStatus()
    {
        OnPropertyChanged(nameof(UpdateStatus));
        OnPropertyChanged(nameof(IsUpdateReady));
        OnPropertyChanged(nameof(CanCheckForUpdates));
    }

    [RelayCommand]
    private Task CheckForUpdatesAsync() => _main.Updates.CheckAndDownloadAsync();

    [RelayCommand]
    private void OpenReleases() => _main.Launcher.OpenUrl(ReleasesUrl);

    [RelayCommand]
    private void OpenSponsor() => _main.Launcher.OpenUrl(SponsorUrl);

    public void RefreshGameDataStatus()
    {
        var status = _main.GameData.Status;
        GameVersion = status?.Version ?? "—";
        var check = _main.GameData.LastPatchCheck is { } t ? $"Patch list checked online at {t:t}." : "Not checked online yet this session.";
        GameDataStatus = status is null ? "" : status.Source switch
        {
            GameDataSource.Online => $"Up to date. {check}",
            GameDataSource.StartupCache => $"Opened from the local cache for a fast start. {check}",
            _ => $"Offline: using the local cache. {check}",
        };
        Warnings = status?.Warnings ?? [];
    }

    // ── Display ────────────────────────────────────────────────────────────────────────────────────

    public IReadOnlyList<ScaleOption> ScaleOptions { get; } = MainWindowViewModel.ScaleSteps.Select(s => new ScaleOption(s)).ToList();

    public ScaleOption SelectedScale
    {
        get => ScaleOptions.OrderBy(o => Math.Abs(o.Scale - _main.UiScale)).First();
        set
        {
            if (value is null) return;
            _main.UiScale = value.Scale;
            OnPropertyChanged();
        }
    }

    // ── Cache ──────────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    private string _cacheText = "Calculating…";

    private async Task RefreshCacheSizeAsync()
    {
        var cache = _paths.CacheDirectory;
        var (images, data, meta) = await Task.Run(() => (FolderSize(Path.Combine(cache, "images")), FolderSize(Path.Combine(cache, "data")), FolderSize(_main.Meta.CacheFolder)));
        CacheText = $"Images {FormatSize(images)} · Game data {FormatSize(data)} · OP.GG stats {FormatSize(meta)} (old patches and days are removed automatically)";
    }

    private static long FolderSize(string path)
    {
        try
        {
            return Directory.Exists(path) ? new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024 * 1024):0.0} GB",
        >= 1024L * 1024 => $"{bytes / (1024.0 * 1024):0} MB",
        _ => $"{bytes / 1024.0:0} KB",
    };

    [RelayCommand]
    private async Task ClearImageCacheAsync()
    {
        if (!await _main.ConfirmAsync("Clear cached images?", "Champion, item and rune images will be downloaded again as you use the app. Your rosters and builds are not affected.", "Clear images", danger: false))
            return;
        var folder = Path.Combine(_paths.CacheDirectory, "images");
        await Task.Run(() =>
        {
            if (!Directory.Exists(folder)) return;
            foreach (var dir in Directory.EnumerateDirectories(folder))
            {
                try { Directory.Delete(dir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Serilog.Log.Debug("Could not delete {Dir}: {Message}", dir, ex.Message); }
            }
        });
        await RefreshCacheSizeAsync();
        _main.ShowToast("Image cache cleared", ToastKind.Success);
    }

    /// <summary>Deletes the saved OP.GG days; Meta tabs download them again when next opened.</summary>
    [RelayCommand]
    private async Task ClearMetaCacheAsync()
    {
        if (!await _main.ConfirmAsync("Clear OP.GG stats?", "The saved win rates and matchups (up to the last 30 days) will be downloaded again the next time you open a champion's Meta tab. Your rosters and builds are not affected.", "Clear stats", danger: false))
            return;
        try
        {
            await _main.Meta.ClearCacheAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ShowToast("The saved stats couldn't be deleted: " + ex.Message, ToastKind.Error);
            return;
        }
        await RefreshCacheSizeAsync();
        _main.ShowToast("OP.GG stats cleared; they'll download again on the Meta tab", ToastKind.Success);
    }

    public Task OnNavigatedToAsync()
    {
        RefreshUpdateStatus();
        RefreshGameDataStatus();
        OnPropertyChanged(nameof(SelectedScale));
        _ = RefreshCacheSizeAsync();
        var latest = Directory.Exists(_paths.BackupDirectory)
            ? Directory.EnumerateFiles(_paths.BackupDirectory, "*.json").Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).FirstOrDefault()
            : null;
        BackupStatus = latest is null ? "No backups yet." : $"Latest backup: {latest.Name} ({latest.LastWriteTime:g})";
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void OpenDataFolder() => _main.Launcher.OpenFolder(_paths.Root);

    // ── Display options (stored by the shell) ──────────────────────────────────────────────────────

    /// <summary>The shell, for settings it stores itself (e.g. the quick-look shortcut).</summary>
    public MainWindowViewModel Shell => _main;

    [RelayCommand]
    private void OpenQuickLook() => _main.OpenQuickLook();

    public bool ReduceMotion
    {
        get => _main.ReduceMotion;
        set
        {
            _main.ReduceMotion = value;
            OnPropertyChanged();
        }
    }

    public bool ReopenLast
    {
        get => _main.ReopenLast;
        set
        {
            _main.ReopenLast = value;
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private void ShowWhatsNew() => _main.ShowWhatsNew();

    // ── Troubleshooting ────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void OpenLogsFolder() => _main.Launcher.OpenFolder(_paths.LogDirectory);

    /// <summary>Copies version, system, data and recent warnings/errors for a bug report (user folder names hidden).</summary>
    [RelayCommand]
    private async Task CopyDiagnosticsAsync()
    {
        var text = await BuildDiagnosticsAsync();
        if (await _main.CopyTextAsync(text))
            _main.ShowToast("Diagnostic info copied. Paste it into your bug report.", ToastKind.Success);
        else
            _main.ShowToast("Couldn't access the clipboard.", ToastKind.Error);
    }

    public async Task<string> BuildDiagnosticsAsync()
    {
        var repo = _main.Repository;
        var rosters = await repo.GetRostersAsync();
        var groups = await repo.GetGroupsAsync();
        var builds = await repo.GetAllBuildsAsync();
        var matchups = await repo.GetMatchupsAsync();
        var status = _main.GameData.Status;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Roster Control diagnostics");
        sb.AppendLine($"Version: {AppVersion}{(_main.Updates.IsSupported ? "" : " (development build)")}");
        sb.AppendLine($"OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Storage: {_paths.Mode} — {Redact(_paths.Root)}");
        sb.AppendLine($"Game data: patch {GameVersion}, {status?.Source.ToString() ?? "unknown"}; last patch check {(_main.GameData.LastPatchCheck is { } t ? t.ToLocalTime().ToString("g") : "not yet")}");
        foreach (var warning in Warnings) sb.AppendLine($"  warning: {warning}");
        sb.AppendLine($"Cache: {CacheText}");
        sb.AppendLine($"Data: {rosters.Count} roster(s); active has {groups.Count} groups, {groups.Sum(g => g.Entries.Count)} placements; {builds.Count} builds; {matchups.Count} matchups");
        sb.AppendLine($"Display: zoom {_main.UiScale:P0}, reduce motion {(_main.ReduceMotion ? "on" : "off")}");
        sb.AppendLine();
        sb.AppendLine("Recent warnings and errors:");
        var problems = RecentLogProblems(30);
        if (problems.Count == 0) sb.AppendLine("  (none)");
        foreach (var line in problems) sb.AppendLine("  " + Redact(line));
        return sb.ToString();
    }

    private List<string> RecentLogProblems(int max)
    {
        var lines = new List<string>();
        try
        {
            var files = Directory.Exists(_paths.LogDirectory)
                ? new DirectoryInfo(_paths.LogDirectory).GetFiles("roster-*.log").OrderByDescending(f => f.LastWriteTimeUtc).Take(2).Reverse()
                : [];
            foreach (var file in files)
            {
                // The log is open for writing by the app itself: share it.
                using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line)
                    if (line.Contains(" [WRN] ", StringComparison.Ordinal) || line.Contains(" [ERR] ", StringComparison.Ordinal) || line.Contains(" [FTL] ", StringComparison.Ordinal))
                        lines.Add(line.Length > 300 ? line[..300] + "…" : line);
            }
        }
        catch (IOException ex)
        {
            lines.Add("(could not read the log: " + ex.Message + ")");
        }
        return lines.TakeLast(max).ToList();
    }

    /// <summary>Hides the Windows user name in paths.</summary>
    private static string Redact(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(profile) ? text : text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void OpenBackupsFolder() => _main.Launcher.OpenFolder(_paths.BackupDirectory);

    public bool CanOpenBackupsFolder => _main.Launcher.CanOpenFolders;

    /// <summary>The theme that follows the system: iOS calls it Automatic.</summary>
    public string SystemThemeText => OperatingSystem.IsIOS() ? "Automatic" : OperatingSystem.IsWindows() ? "Match Windows" : "Match system";

    /// <summary>"Open backups folder" on desktop, "Show in Files" on iOS.</summary>
    public string OpenBackupsFolderText => Services.DeviceInfo.FilesLocation is null ? "Open backups folder" : "Show in Files";

    public string BackupHelpText => Services.DeviceInfo.FilesLocation is { } location
        ? $"Export everything (groups, proficiencies, builds, matchups, notes, tags) as a backup file: choose Save to Files, AirDrop, Mail or another app. Import one to replace your current data. A backup is also saved automatically once a day (the last 10 are kept) in Files → {location} → Roster Control → Backups. To move everything to another device, send it with a code."
        : "Export everything (groups, proficiencies, builds, matchups, notes, tags) to a JSON file, or import one to replace your current data. An automatic backup is written once a day (the last 10 are kept). To move everything to another device, send it with a code.";

    [RelayCommand]
    private async Task RefreshGameDataAsync()
    {
        await _main.ReloadGameDataAsync(force: true);
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        IsBusy = true;
        try
        {
            await _main.Saves.FlushAsync();
            var saved = await _main.SaveFileAsync("Export roster backup", $"roster-control-{DateTime.Now:yyyyMMdd}.json", "json", "Roster Control backup",
                path => _backups.ExportToFileAsync(path, _main.Game.Version), _paths.BackupDirectory);
            if (saved is not null) _main.ShowToast($"Exported {saved.Name}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Export failed");
            _main.ShowToast("Export failed: " + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
            await OnNavigatedToAsync();
        }
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var path = await _main.PickOpenFileAsync("Import roster backup", "json", "Roster Control backup", _paths.BackupDirectory);
        if (path is not null) await ImportFromFileAsync(path);
    }

    /// <summary>Sends everything to another device with a share code (works once, for 30 minutes).</summary>
    [RelayCommand]
    private Task SendBackupByCodeAsync() => _main.ShareByCodeAsync(Core.Rules.ShareCode.BackupKind, "everything (a full backup)", async () =>
    {
        await _main.Saves.FlushAsync();
        using var stream = new MemoryStream();
        await _backups.ExportAsync(stream, _main.Game.Version);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    });

    /// <summary>A backup (or a roster) someone shared with a code.</summary>
    [RelayCommand]
    private Task EnterShareCodeAsync() => _main.EnterShareCodeAsync();

    /// <summary>Reads a backup, says what's in it and, if confirmed, replaces everything with it.</summary>
    public async Task ImportFromFileAsync(string path)
    {
        RosterBackup backup;
        try
        {
            await using var fs = File.OpenRead(path);
            backup = await BackupService.ReadAsync(fs);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _main.ShowToast(ex.Message, ToastKind.Error);
            return;
        }
        await ImportBackupAsync(backup, $"\"{Path.GetFileName(path)}\"");
    }

    /// <summary>Says what's in a backup (from a file or a share code) and, if confirmed, replaces everything with it.</summary>
    /// <param name="source">What it is, for the question ("\"backup.json\"", "The backup from the share code").</param>
    public async Task ImportBackupAsync(RosterBackup backup, string source)
    {
        var champions = backup.Groups.Sum(g => g.Entries.Count);
        var ok = await _main.ConfirmAsync("Replace all data?",
            $"{source} contains {backup.Groups.Count} groups, {champions} roster placements, {backup.Builds.Count} builds and {backup.Matchups.Count} matchups (exported {backup.ExportedAt:g}).\n\nYour current data will be replaced. A safety backup is saved first.",
            "Replace and import");
        if (!ok) return;
        IsBusy = true;
        try
        {
            await _main.Saves.FlushAsync();
            await _backups.ImportAsync(backup, _main.Game.Version);
            await _main.ResetPagesAsync();
            _main.ShowToast("Backup imported", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Import failed");
            _main.ShowToast("Import failed: " + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
            await OnNavigatedToAsync();
        }
    }
}

public sealed record ScaleOption(double Scale)
{
    public string Label => Scale == 1.0 ? "100% (default)" : $"{Scale * 100:0}%";
    public override string ToString() => Label;
}
