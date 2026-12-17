using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// "Suggested from your games" (Settings → Riot account): champions the player plays that aren't in this roster. First
/// the ones with at least <see cref="MinGames"/> Summoner's Rift games (most first), then high mastery. Only
/// suggestions: nothing is added unless the player clicks or drags one in.
/// </summary>
public sealed partial class RostersViewModel
{
    private const string DismissedKey = "rosters.suggestions.dismissed";
    internal const int MinGames = 3;
    internal const int MinMasteryLevel = 10;
    private const int MaxSuggestions = 6;

    public ObservableCollection<RosterSuggestionViewModel> Suggestions { get; } = [];

    [ObservableProperty]
    private bool _hasSuggestions;

    private const string SuggestionsOpenKey = "rosters.suggestions.open";

    /// <summary>The suggestions card is open (folded to its title, remembered, to leave room on small screens).</summary>
    [ObservableProperty]
    private bool _showSuggestions = true;

    partial void OnShowSuggestionsChanged(bool value) => _shell.Preferences.Set(SuggestionsOpenKey, value);

    [RelayCommand]
    private void ToggleSuggestions() => ShowSuggestions = !ShowSuggestions;

    internal void RefreshSuggestions()
    {
        Suggestions.Clear();
        if (_shell.PlayerStats is { } stats)
        {
            var dismissed = _shell.Preferences.Get<List<string>>(DismissedKey, []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var inRoster = Groups.SelectMany(g => g.Entries).Select(e => e.ChampionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool Wanted(string id) => !inRoster.Contains(id) && !dismissed.Contains(id) && Suggestions.All(s => !string.Equals(s.Champion.Id, id, StringComparison.OrdinalIgnoreCase));

            foreach (var (id, s) in stats.Played(RiotGameMode.Rift).Where(p => p.Stats.Games >= MinGames))
            {
                if (Suggestions.Count >= MaxSuggestions) break;
                if (!Wanted(id) || Game.Champion(id) is not { } champion) continue;
                var role = stats.MainRole(id);
                var text = L.F("{0} · {1}", L.P("{0} game", "{0} games", s.Games), PlayerStatsFormat.Percent(s.WinRate));
                Suggestions.Add(new RosterSuggestionViewModel(this, champion, Game.Version, role, text,
                    L.F("You've played {0} in {1} of your recent Summoner's Rift games: {2}.", champion.Name, s.Games, PlayerStatsFormat.Line(s))));
            }
            foreach (var (id, m) in stats.MasteryRanking().Where(p => p.Mastery.Level >= MinMasteryLevel))
            {
                if (Suggestions.Count >= MaxSuggestions) break;
                if (!Wanted(id) || Game.Champion(id) is not { } champion) continue;
                Suggestions.Add(new RosterSuggestionViewModel(this, champion, Game.Version, stats.MainRole(id) ?? (champion.Positions.Count > 0 ? champion.Positions[0] : null),
                    L.F("Mastery {0}", m.Level), PlayerStatsFormat.Mastery(m)));
            }
        }
        HasSuggestions = Suggestions.Count > 0;
    }

    /// <summary>Adds a suggestion to the group for the role it's played in most (or opens the champion without one).</summary>
    internal async Task AddSuggestionAsync(RosterSuggestionViewModel suggestion)
    {
        var group = suggestion.Role is { } role ? Groups.FirstOrDefault(g => g.Role == role) : null;
        if (group is null)
        {
            _shell.OpenChampion(suggestion.Champion.Id);
            return;
        }
        await group.DropAsync(suggestion.DragData, null, after: false, copy: false);
        _shell.ShowToast(L.F("Added {0} to {1}", suggestion.Champion.Name, group.Name), ToastKind.Success);
        RefreshSuggestions();
    }

    internal void DismissSuggestion(RosterSuggestionViewModel suggestion)
    {
        var dismissed = _shell.Preferences.Get<List<string>>(DismissedKey, []);
        if (!dismissed.Contains(suggestion.Champion.Id, StringComparer.OrdinalIgnoreCase)) dismissed.Add(suggestion.Champion.Id);
        _shell.Preferences.Set(DismissedKey, dismissed);
        RefreshSuggestions();
    }
}

/// <summary>One "Suggested from your games" champion: click adds it to its role's group, drag puts it anywhere.</summary>
public sealed partial class RosterSuggestionViewModel(RostersViewModel owner, ChampionInfo champion, string version, Position? role, string text, string tip)
    : ObservableObject
{
    public ChampionInfo Champion { get; } = champion;
    public string Name => Champion.Name;
    public string IconUrl { get; } = AssetUrls.ChampionSquare(version, champion.ImageFile);
    public Position? Role { get; } = role;
    public string? RoleIconUrl => Role is { } r ? AssetUrls.PositionIcon(r) : null;
    public bool HasRole => Role is not null;
    public string Text { get; } = text;
    public string Tip { get; } = tip;
    public ChampionDragData DragData => new(Champion, IconUrl, null);

    [RelayCommand]
    private Task Add() => owner.AddSuggestionAsync(this);

    [RelayCommand]
    private void Dismiss() => owner.DismissSuggestion(this);
}
