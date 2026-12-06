using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The dialog for sharing a roster with a share code or as a <c>.rcroster</c> file (choose what to include, then get a
/// code or save) or adding one someone shared (preview, then a new roster or merged into the current one).
/// </summary>
public sealed partial class RosterShareViewModel : ObservableObject
{
    private readonly RostersViewModel _owner;
    private readonly IShell _shell;
    private readonly SharedRosterFile? _file;

    private RosterShareViewModel(RostersViewModel owner, IShell shell, SharedRosterFile? file)
    {
        _owner = owner;
        _shell = shell;
        _file = file;
    }

    public bool IsExport => _file is null;
    public bool IsImport => _file is not null;
    public string Title { get; private init; } = "";
    public string Summary { get; private init; } = "";
    public string Warning { get; private init; } = "";
    public bool HasWarning => Warning.Length > 0;

    // ── Export ────────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    private bool _includeRatings = true;

    [ObservableProperty]
    private bool _includeBuilds = true;

    public string BuildsOptionText { get; private init; } = "";
    public bool CanIncludeBuilds { get; private init; }

    internal static async Task<RosterShareViewModel> ForExportAsync(RostersViewModel owner, IShell shell)
    {
        var champions = owner.AllEntries.Select(e => e.ChampionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var builds = (await shell.Repository.GetAllBuildsAsync()).Count(b => champions.Contains(b.ChampionId));
        return new RosterShareViewModel(owner, shell, null)
        {
            Title = L.F("Share \"{0}\"", owner.RosterName),
            Summary = L.P("{0} group", "{0} groups", owner.Groups.Count) + " · " + L.P("{0} champion", "{0} champions", champions.Count) + ". " +
                      L.T("Share it with a code (works once, for 30 minutes) or save a file. Notes are never included."),
            BuildsOptionText = builds == 0 ? L.T("Builds (none for these champions yet)") : L.F("Builds of these champions ({0})", builds),
            CanIncludeBuilds = builds > 0,
            IncludeBuilds = builds > 0,
        };
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var safeName = string.Concat(_owner.RosterName.Split(Path.GetInvalidFileNameChars())).Trim();
        var file = await CreateFileAsync();
        SavedFile? saved;
        try
        {
            saved = await _shell.SaveFileAsync(L.T("Share roster"), L.F("{0}.{1}", (safeName.Length == 0 ? "Roster" : safeName), SharedRosterFile.Extension),
                SharedRosterFile.Extension, L.T("Roster Control roster"), path => File.WriteAllTextAsync(path, file.Serialize()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.ShowToast(L.T("Couldn't save the file: ") + ex.Message, ToastKind.Error);
            return;
        }
        if (saved is not null) Saved(file, saved);
    }

    /// <summary>Shares the roster with a code instead of a file (the code dialog takes over).</summary>
    [RelayCommand]
    private async Task ShareByCodeAsync()
    {
        var file = await CreateFileAsync();
        _owner.ShareDialog = null;
        await _shell.ShareByCodeAsync(ShareCode.RosterKind, file.Builds.Count > 0
                ? L.P("the roster \"{1}\" with {0} build", "the roster \"{1}\" with {0} builds", file.Builds.Count, file.Name)
                : L.F("the roster \"{0}\"", file.Name),
            () => Task.FromResult(file.Serialize()));
    }

    /// <summary>Writes the roster file to <paramref name="path"/> with the chosen options (tests).</summary>
    internal async Task SaveToAsync(string path)
    {
        var file = await CreateFileAsync();
        try
        {
            await File.WriteAllTextAsync(path, file.Serialize());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.ShowToast(L.T("Couldn't save the file: ") + ex.Message, ToastKind.Error);
            return;
        }
        Saved(file, new SavedFile(Path.GetFileName(path), path));
    }

    private async Task<SharedRosterFile> CreateFileAsync()
    {
        await _shell.Saves.FlushAsync();
        var groups = await _shell.Repository.GetGroupsAsync(_owner.ActiveRosterId);
        var builds = IncludeBuilds && CanIncludeBuilds ? await _shell.Repository.GetAllBuildsAsync() : null;
        var version = typeof(RosterShareViewModel).Assembly.GetName().Version?.ToString(3);
        return SharedRosterFile.Create(_owner.RosterName, groups, IncludeRatings, builds, version, _shell.Game.Version);
    }

    private void Saved(SharedRosterFile file, SavedFile saved)
    {
        _owner.ShareDialog = null;
        var what = file.Builds.Count > 0 ? L.P(" with {0} build", " with {0} builds", file.Builds.Count) : "";
        if (saved.Path is { } path)
            _shell.ShowToast(L.F("Saved {0}{1}. Send it to anyone with Roster Control.", saved.Name, what), ToastKind.Success, L.T("Show"), () =>
            {
                _shell.Launcher.RevealFile(path);
                return Task.CompletedTask;
            });
        else
            _shell.ShowToast(L.F("Shared {0}{1}. Anyone with Roster Control can add it.", saved.Name, what), ToastKind.Success);
    }

    // ── Import ────────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Merge))]
    private bool _asNewRoster = true;

    public bool Merge
    {
        get => !AsNewRoster;
        set => AsNewRoster = !value;
    }

    [ObservableProperty]
    private string _newName = "";

    /// <param name="mode">"new" or "merge".</param>
    [RelayCommand]
    private void ChooseMode(string mode) => AsNewRoster = mode != "merge";

    public string MergeText { get; private init; } = "";
    public bool HasBuildsToImport { get; private init; }
    public string ImportBuildsText { get; private init; } = "";

    internal static RosterShareViewModel ForImport(RostersViewModel owner, IShell shell, SharedRosterFile file)
    {
        var game = shell.Game;
        var champions = file.Groups.SelectMany(g => g.Entries).Select(e => e.ChampionId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var unknown = champions.Where(id => game.Champion(id) is null).ToList();
        var warnings = new List<string>();
        if (unknown.Count > 0) warnings.Add(L.F("Not in patch {0} (skipped): {1}.", game.Version, string.Join(", ", unknown)));
        if (file.IsFromNewerVersion) warnings.Add(L.T("Made by a newer version of Roster Control: anything this version doesn't know is left out. Update to import everything."));
        var name = file.Name;
        for (var n = 2; owner.Rosters.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)); n++) name = $"{file.Name} {n}";
        var ratings = file.IncludesRatings ? "with proficiency and priority" : "without ratings";
        return new RosterShareViewModel(owner, shell, file)
        {
            Title = L.F("Add the roster \"{0}\"", file.Name),
            Summary = L.P("{0} group", "{0} groups", file.Groups.Count) + " · " + L.P("{0} champion", "{0} champions", champions.Count) + ", " + ratings +
                      (file.GameVersion is { } v ? L.F(" · shared on patch {0}", v) : "") + ".",
            Warning = string.Join(" ", warnings),
            NewName = name,
            MergeText = L.F("Merge into \"{0}\": groups with the same name or role get the new champions; other groups are added", owner.RosterName),
            HasBuildsToImport = file.Builds.Count > 0,
            ImportBuildsText = L.F("Add their builds ({0}) next to yours; identical ones are skipped and nothing is replaced", file.Builds.Count),
            IncludeBuilds = file.Builds.Count > 0,
        };
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        if (_file is null) return;
        await _shell.Saves.FlushAsync();
        var game = _shell.Game;
        RosterImportResultView result;
        try
        {
            var r = await _shell.Repository.ImportSharedRosterAsync(_file, AsNewRoster ? null : _owner.ActiveRosterId, NewName, IncludeBuilds && HasBuildsToImport,
                id => game.Champion(id)?.Id);
            result = new RosterImportResultView(r.RosterId, r.PlacementsAdded, r.GroupsAdded, r.BuildsAdded, r.BuildsAlreadyThere);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Roster import failed");
            _shell.ShowToast(L.T("Couldn't add the roster: ") + ex.Message, ToastKind.Error);
            return;
        }
        _owner.ShareDialog = null;
        _shell.MarkDirty();
        if (AsNewRoster) await _shell.SwitchRosterAsync(result.RosterId);
        else await _owner.ReloadAsync();
        var builds = result.Builds > 0 ? ", " + L.P("{0} build", "{0} builds", result.Builds) : "";
        var same = result.SameBuilds > 0 ? " " + L.P("({0} identical build skipped)", "({0} identical builds skipped)", result.SameBuilds) : "";
        _shell.ShowToast(AsNewRoster
            ? L.F("Added the roster \"{0}\": {1}{2}{3}.", NewName.Trim(), L.P("{0} champion", "{0} champions", result.Placements), builds, same)
            : L.F("Merged: {0}, {1}{2}{3}.", L.P("{0} new placement", "{0} new placements", result.Placements), L.P("{0} new group", "{0} new groups", result.Groups), builds, same), ToastKind.Success);
    }

    private sealed record RosterImportResultView(int RosterId, int Placements, int Groups, int Builds, int SameBuilds);

    [RelayCommand]
    private void Cancel() => _owner.ShareDialog = null;

    private static string S(int n) => n == 1 ? "" : "s";
}
