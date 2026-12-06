using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>Several rosters (Solo/Duo, Flex, ARAM…): switching, creating, renaming, sharing as a file.</summary>
public sealed partial class RostersViewModel
{
    // ── Rosters (Solo/Duo, Flex, ARAM…) ────────────────────────────────────────────────────────────

    public ObservableCollection<RosterChoice> Rosters { get; } = [];
    public int ActiveRosterId { get; private set; }

    [ObservableProperty]
    private string _rosterName = "";

    [ObservableProperty]
    private string _newRosterName = "";

    [ObservableProperty]
    private string _renameText = "";

    public bool CanDeleteRoster => Rosters.Count > 1;
    public string RosterHeading => RosterName.ToUpperInvariant();

    partial void OnRosterNameChanged(string value) => OnPropertyChanged(nameof(RosterHeading));

    private async Task LoadRostersAsync()
    {
        var repo = _shell.Repository;
        var rosters = await repo.GetRostersAsync();
        ActiveRosterId = await repo.GetActiveRosterIdAsync();
        Rosters.Clear();
        foreach (var r in rosters)
        {
            var champions = (await repo.GetGroupsAsync(r.Id)).SelectMany(g => g.Entries).Select(e => e.ChampionId)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count();
            Rosters.Add(new RosterChoice(r.Id, r.Name, champions, r.Id == ActiveRosterId));
        }
        RosterName = Rosters.FirstOrDefault(r => r.IsActive)?.Name ?? "";
        RenameText = RosterName;
        OnPropertyChanged(nameof(CanDeleteRoster));
    }

    [RelayCommand]
    private Task SwitchRosterAsync(RosterChoice roster) => roster.IsActive ? Task.CompletedTask : _shell.SwitchRosterAsync(roster.Id);

    /// <param name="template">"Roles", "Empty" or "Copy".</param>
    [RelayCommand]
    private async Task NewRosterAsync(string template)
    {
        var kind = Enum.TryParse<RosterTemplate>(template, out var t) ? t : RosterTemplate.Roles;
        var name = (NewRosterName ?? "").Trim();
        if (name.Length == 0) name = kind == RosterTemplate.Copy ? L.F("{0} (copy)", RosterName) : L.T("New roster");
        for (var n = 2; Rosters.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)); n++)
            name = $"{name.TrimEnd(' ', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9')} {n}";
        var roster = await _shell.Repository.AddRosterAsync(name, kind, ActiveRosterId);
        NewRosterName = "";
        await _shell.SwitchRosterAsync(roster.Id);
        _shell.ShowToast(L.F("Created roster \"{0}\"", roster.Name), ToastKind.Success);
    }

    [RelayCommand]
    private async Task RenameRosterAsync()
    {
        var name = (RenameText ?? "").Trim();
        if (name.Length == 0 || name == RosterName) return;
        await _shell.Repository.RenameRosterAsync(ActiveRosterId, name);
        await LoadRostersAsync();
    }

    // ── Sharing a roster as a file ─────────────────────────────────────────────────────────────────

    /// <summary>The share (export) or add (import) dialog; null when closed.</summary>
    [ObservableProperty]
    private RosterShareViewModel? _shareDialog;

    [RelayCommand]
    private async Task ShareRosterAsync() => ShareDialog = await RosterShareViewModel.ForExportAsync(this, _shell);

    /// <summary>Every roster's placements as a spreadsheet.</summary>
    internal async Task<string> RostersCsvAsync()
    {
        var rosters = await _shell.Repository.GetRostersAsync();
        var groups = new List<Core.Model.RosterGroup>();
        foreach (var roster in rosters) groups.AddRange(await _shell.Repository.GetGroupsAsync(roster.Id));
        return CsvExports.Rosters(rosters, groups, _shell.Game);
    }

    internal async Task<string> MatchupsCsvAsync() => CsvExports.Matchups(await _shell.Repository.GetMatchupsAsync(), _shell.Game);

    [RelayCommand]
    private async Task ExportRostersCsvAsync() => await CsvExports.SaveAsync(_shell, L.T("Export rosters"), L.T("Rosters"), await RostersCsvAsync());

    [RelayCommand]
    private async Task ExportMatchupsCsvAsync() => await CsvExports.SaveAsync(_shell, L.T("Export matchups"), L.T("Matchups"), await MatchupsCsvAsync());

    [RelayCommand]
    private async Task ImportRosterAsync()
    {
        var path = await _shell.PickOpenFileAsync(L.T("Add a shared roster"), Core.Rules.SharedRosterFile.Extension, L.T("Roster Control roster"));
        if (path is not null) await OpenSharedRosterFileAsync(path);
    }

    /// <summary>Reads a shared roster file and shows what it contains before anything is added.</summary>
    public async Task OpenSharedRosterFileAsync(string path)
    {
        string text;
        try
        {
            if (new FileInfo(path).Length > Core.Rules.SharedRosterFile.MaxFileBytes)
            {
                _shell.ShowToast(L.T("That file is too large to be a roster file."), ToastKind.Warning);
                return;
            }
            text = await File.ReadAllTextAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.ShowToast(L.T("Couldn't read the file: ") + ex.Message, ToastKind.Error);
            return;
        }
        if (!Core.Rules.SharedRosterFile.TryParse(text, out var file, out var error))
        {
            _shell.ShowToast(error!, ToastKind.Warning);
            return;
        }
        ShowSharedRoster(file);
    }

    /// <summary>Shows what a shared roster (from a file or a share code) contains before anything is added.</summary>
    public void ShowSharedRoster(Core.Rules.SharedRosterFile file) => ShareDialog = RosterShareViewModel.ForImport(this, _shell, file);

    /// <summary>A roster or backup someone shared with a code.</summary>
    [RelayCommand]
    private Task EnterShareCodeAsync() => _shell.EnterShareCodeAsync();

    [RelayCommand]
    private async Task DeleteRosterAsync()
    {
        if (!CanDeleteRoster) return;
        var count = Groups.Sum(g => g.Entries.Count);
        var ok = await _shell.ConfirmAsync(L.F("Delete the roster \"{0}\"?", RosterName),
            L.F("Its {0} and {1} are removed. Builds, matchups and notes are shared by all rosters and are kept.", L.P("{0} group", "{0} groups", Groups.Count), L.P("{0} placement", "{0} placements", count)),
            L.T("Delete roster"));
        if (!ok) return;
        var name = RosterName;
        await _shell.Repository.DeleteRosterAsync(ActiveRosterId);
        var next = Rosters.First(r => r.Id != ActiveRosterId);
        await _shell.SwitchRosterAsync(next.Id);
        _shell.ShowToast(L.F("Deleted roster \"{0}\"", name));
    }
}
