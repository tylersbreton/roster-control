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
        Browser.ExtraFiltersActive = () => OnlyRoster || NotInRoster || OnlyWithBuilds || SelectedTag != AnyTag;
        Browser.ResetExtraFilters = () =>
        {
            OnlyRoster = false;
            NotInRoster = false;
            OnlyWithBuilds = false;
            SelectedTag = AnyTag;
        };
        _onlyRoster = shell.Preferences.Get("library.onlyRoster", false);
        _notInRoster = !_onlyRoster && shell.Preferences.Get("library.notInRoster", false);
        _onlyWithBuilds = shell.Preferences.Get("library.onlyWithBuilds", false);
        _selectedTag = shell.Preferences.Get("library.tag", AnyTag);
        Browser.ExtraChips = ExtraChips;
        Browser.Remember(shell.Preferences, "library.browser");
    }

    public string Title => L.T("Champions");

    /// <summary>The tag filter's "no filter" choice (in the app's language).</summary>
    private static string AnyTag => L.T("Any tag");
    public ChampionBrowserViewModel Browser { get; }

    [ObservableProperty]
    private bool _onlyRoster;

    /// <summary>Champions in no group of the active roster (the opposite of <see cref="OnlyRoster"/>).</summary>
    [ObservableProperty]
    private bool _notInRoster;

    [ObservableProperty]
    private bool _onlyWithBuilds;

    [ObservableProperty]
    private IReadOnlyList<string> _tagOptions = [AnyTag];

    [ObservableProperty]
    private string _selectedTag = AnyTag;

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
        if (SelectedTag is { } tag && tag != AnyTag) yield return new FilterChip(tag, () => SelectedTag = AnyTag);
        if (OnlyRoster) yield return new FilterChip(L.T("In my roster"), () => OnlyRoster = false);
        if (NotInRoster) yield return new FilterChip(L.T("Not in roster"), () => NotInRoster = false);
        if (OnlyWithBuilds) yield return new FilterChip(L.T("Has builds"), () => OnlyWithBuilds = false);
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
        && (SelectedTag == AnyTag || (_tags.TryGetValue(t.Id, out var tags) && tags.Contains(SelectedTag, StringComparer.OrdinalIgnoreCase)));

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
        var tagOptions = new[] { AnyTag }.Concat(profiles.SelectMany(p => p.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)).ToList();
        if (!tagOptions.SequenceEqual(TagOptions)) TagOptions = tagOptions;
        SelectedTag = TagOptions.Contains(selected) ? selected : AnyTag;
        Browser.Refilter();
        Browser.Meta = await _shell.GetMetaIndexAsync();
    }

    [RelayCommand]
    private void Open(ChampionTileViewModel tile) => _shell.OpenChampion(tile.Id, null, Browser.Sequence(L.T("Champions")));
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

    public string Title => L.T("Settings");
    public string DataFolder => _paths.Root;
    public string StorageText => Services.DeviceInfo.IsTouch
        ? (Services.DeviceInfo.IsAndroid
            ? L.T("Your rosters, builds and notes are stored on this device, inside the app, and included in Android's backup to your Google account. To move them to another device, use Backup & restore below.")
            : L.T("Your rosters, builds and notes are stored on this device, inside the app, and included in its iCloud or computer backups. To move them to another device, use Backup & restore below."))
        : _paths.Mode switch
    {
        StorageMode.Portable => L.T("Portable: data is stored in the data folder of this copy of the app, so each copy has its own rosters. Updates never touch it."),
        StorageMode.Explicit => L.T("Data is stored in the folder given with --data."),
        StorageMode.MacApplicationSupport => L.T("Your rosters, builds and notes are stored in your Mac account's Library (Application Support), so updates never touch them and Time Machine backs them up."),
        _ => L.T("Data is stored in your user profile because the application folder is not writable."),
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
            var checkedAt = u.LastChecked is { } t ? L.F(" (checked {0:t})", t) : "";
            return u.State switch
            {
                Services.AppUpdateState.NotSupported => L.T("Development build — updates are only available in releases downloaded from GitHub."),
                Services.AppUpdateState.Checking => L.T("Checking GitHub for a new version…"),
                Services.AppUpdateState.Downloading => L.F("Downloading version {0}… {1}%", u.AvailableVersion, u.DownloadProgress),
                Services.AppUpdateState.ReadyToRestart => L.F("Version {0} is downloaded and ready. Restart to update — your data is kept.", u.AvailableVersion),
                Services.AppUpdateState.UpToDate => L.T("You have the latest version") + checkedAt + ".",
                Services.AppUpdateState.Failed => L.F("Couldn't check for updates{0}: {1} It will try again later.", checkedAt, u.LastError),
                _ => L.T("Checks for updates at startup and every 4 hours."),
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
    private void OpenSponsor() => _main.SupportDevelopment();

    /// <summary>Where Support development leads: the store's tips (iOS) or GitHub Sponsors.</summary>
    public string SupportTip => !_main.TipsInStore ? L.T("Opens GitHub Sponsors in your browser")
        : Services.DeviceInfo.IsAndroid ? L.T("Leave a tip through Google Play") : L.T("Leave a tip through the App Store");

    public string SupportText => _main.TipsInStore
        ? L.T("Roster Control is free, with no ads. If it helps you, a tip keeps it going.")
        : L.T("Roster Control is free. If it helps you, a sponsorship keeps it going.");

    public void RefreshGameDataStatus()
    {
        var status = _main.GameData.Status;
        GameVersion = status?.Version ?? "—";
        var check = _main.GameData.LastPatchCheck is { } t ? L.F("Patch list checked online at {0:t}.", t) : L.T("Not checked online yet this session.");
        GameDataStatus = status is null ? "" : status.Source switch
        {
            GameDataSource.Online => L.F("Up to date. {0}", check),
            GameDataSource.StartupCache => L.F("Opened from the local cache for a fast start. {0}", check),
            _ => L.F("Offline: using the local cache. {0}", check),
        };
        Warnings = status?.Warnings ?? [];
    }

    // ── Display ────────────────────────────────────────────────────────────────────────────────────

    public IReadOnlyList<ScaleOption> ScaleOptions { get; } = MainWindowViewModel.ScaleSteps.Select(s => new ScaleOption(s)).ToList();

    /// <summary>"System default (…)" first, then every language in its own name.</summary>
    public IReadOnlyList<LanguageOption> LanguageOptions { get; } =
    [
        new("", L.F("System default ({0})", MainWindowViewModel.SystemLanguage.NativeName)),
        .. Core.Localization.AppLanguages.All.Select(l => new LanguageOption(l.Code, l.NativeName)),
    ];

    public LanguageOption SelectedLanguage
    {
        get => LanguageOptions.FirstOrDefault(o => o.Code == _main.LanguageChoice) ?? LanguageOptions[0];
        set
        {
            if (value is null || value.Code == _main.LanguageChoice) return;
            _ = _main.ChangeLanguageAsync(value.Code);
        }
    }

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
    private string _cacheText = L.T("Calculating…");

    private async Task RefreshCacheSizeAsync()
    {
        var cache = _paths.CacheDirectory;
        var (images, data, meta) = await Task.Run(() => (FolderSize(Path.Combine(cache, "images")), FolderSize(Path.Combine(cache, "data")), FolderSize(_main.Meta.CacheFolder)));
        CacheText = L.F("Images {0} · Game data {1} · OP.GG stats {2} (old patches and days are removed automatically)", FormatSize(images), FormatSize(data), FormatSize(meta));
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
        if (!await _main.ConfirmAsync(L.T("Clear cached images?"), L.T("Champion, item and rune images will be downloaded again as you use the app. Your rosters and builds are not affected."), L.T("Clear images"), danger: false))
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
        _main.ShowToast(L.T("Image cache cleared"), ToastKind.Success);
    }

    /// <summary>Deletes the saved OP.GG days; Meta tabs download them again when next opened.</summary>
    [RelayCommand]
    private async Task ClearMetaCacheAsync()
    {
        if (!await _main.ConfirmAsync(L.T("Clear OP.GG stats?"), L.T("The saved win rates and matchups (up to the last 30 days) will be downloaded again the next time you open a champion's Meta tab. Your rosters and builds are not affected."), L.T("Clear stats"), danger: false))
            return;
        try
        {
            await _main.Meta.ClearCacheAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ShowToast(L.T("The saved stats couldn't be deleted: ") + ex.Message, ToastKind.Error);
            return;
        }
        await RefreshCacheSizeAsync();
        _main.ShowToast(L.T("OP.GG stats cleared; they'll download again on the Meta tab"), ToastKind.Success);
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
        BackupStatus = latest is null ? L.T("No backups yet.") : L.F("Latest backup: {0} ({1:g})", latest.Name, latest.LastWriteTime);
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

    [RelayCommand]
    private void SendFeedback() => _main.OpenFeedback();

    // ── Troubleshooting ────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void OpenLogsFolder() => _main.Launcher.OpenFolder(_paths.LogDirectory);

    /// <summary>Copies version, system, data and recent warnings/errors for a bug report (user folder names hidden).</summary>
    [RelayCommand]
    private async Task CopyDiagnosticsAsync()
    {
        var text = await BuildDiagnosticsAsync();
        if (await _main.CopyTextAsync(text))
            _main.ShowToast(L.T("Diagnostic info copied. Paste it into your bug report."), ToastKind.Success);
        else
            _main.ShowToast(L.T("Couldn't access the clipboard."), ToastKind.Error);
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

    /// <summary>Hides the user name in paths (the home folder: %USERPROFILE% on Windows, ~ on a Mac).</summary>
    private static string Redact(string text)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrEmpty(profile) ? text : text.Replace(profile, Services.DeviceInfo.IsMac ? "~" : "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void OpenBackupsFolder() => _main.Launcher.OpenFolder(_paths.BackupDirectory);

    public bool CanOpenBackupsFolder => _main.Launcher.CanOpenFolders;

    /// <summary>The theme that follows the system: iOS calls it Automatic, Windows and Android name the system.</summary>
    public string SystemThemeText => Services.DeviceInfo.IsAndroid ? L.T("Match system") : OperatingSystem.IsIOS() ? L.T("Automatic") : OperatingSystem.IsWindows() ? L.T("Match Windows") : L.T("Match system");

    /// <summary>"Open backups folder" on desktop, "Show in Files" on iOS.</summary>
    public string OpenBackupsFolderText => Services.DeviceInfo.FilesLocation is null ? L.T("Open backups folder") : L.T("Show in Files");

    public string BackupHelpText => Services.DeviceInfo.FilesLocation is { } location
        ? L.F("Export everything (groups, proficiencies, builds, matchups, notes, tags) as a backup file: choose Save to Files, AirDrop, Mail or another app. Import one to replace your current data. A backup is also saved automatically once a day (the last 10 are kept) in Files → {0} → Roster Control → Backups. To move everything to another device, send it with a code.", L.T(location))
        : L.T("Export everything (groups, proficiencies, builds, matchups, notes, tags) to a JSON file, or import one to replace your current data. An automatic backup is written once a day (the last 10 are kept). To move everything to another device, send it with a code.");

    /// <summary>What backups carry of My history (under the backup help).</summary>
    public string BackupHistoryText => L.T("With a Riot account linked, backups also carry it with its LP history and goals: Riot only gives your current rank, so the history can't be fetched again.");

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
            var saved = await _main.SaveFileAsync(L.T("Export roster backup"), $"roster-control-{DateTime.Now:yyyyMMdd}.json", "json", L.T("Roster Control backup"),
                path => _backups.ExportToFileAsync(path, _main.Game.Version), _paths.BackupDirectory);
            if (saved is not null) _main.ShowToast(L.F("Exported {0}", saved.Name), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Export failed");
            _main.ShowToast(L.T("Export failed: ") + ex.Message, ToastKind.Error);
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
        var path = await _main.PickOpenFileAsync(L.T("Import roster backup"), "json", L.T("Roster Control backup"), _paths.BackupDirectory);
        if (path is not null) await ImportFromFileAsync(path);
    }

    /// <summary>Sends everything to another device with a share code (works once, for 30 minutes).</summary>
    [RelayCommand]
    private Task SendBackupByCodeAsync() => _main.ShareByCodeAsync(Core.Rules.ShareCode.BackupKind, L.T("everything (a full backup)"), async () =>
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
        var ok = await _main.ConfirmAsync(L.T("Replace all data?"),
            L.F("{0} contains {1} groups, {2} roster placements, {3} builds and {4} matchups (exported {5:g}).\n\nYour current data will be replaced. A safety backup is saved first.", source, backup.Groups.Count, champions, backup.Builds.Count, backup.Matchups.Count, backup.ExportedAt)
            + (BackupService.HistorySummary(backup) is { } history
                ? "\n\n" + L.F("It also has My history, which replaces this device's: the Riot account {0}, LP history points: {1}, goals: {2}.", history.RiotId, history.RankChecks, history.Goals)
                : ""),
            L.T("Replace and import"));
        if (!ok) return;
        IsBusy = true;
        try
        {
            await _main.Saves.FlushAsync();
            await _backups.ImportAsync(backup, _main.Game.Version);
            if (backup.History is not null) await _main.ReloadRiotAfterRestoreAsync();
            await _main.ResetPagesAsync();
            _main.ShowToast(L.T("Backup imported"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Import failed");
            _main.ShowToast(L.T("Import failed: ") + ex.Message, ToastKind.Error);
        }
        finally
        {
            IsBusy = false;
            await OnNavigatedToAsync();
        }
    }
}

/// <summary>A choice in Settings → Language ("" = the device's language).</summary>
public sealed record LanguageOption(string Code, string Label)
{
    public override string ToString() => Label;
}

public sealed record ScaleOption(double Scale)
{
    public string Label => Scale == 1.0 ? L.T("100% (default)") : L.F("{0:0}%", Scale * 100);
    public override string ToString() => Label;
}
