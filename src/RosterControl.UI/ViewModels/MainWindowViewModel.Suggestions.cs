using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Roster suggestions from the player's games (<see cref="RosterSuggestions"/>): after a refresh that brought new games,
/// up to <see cref="MaxSuggestions"/> new ones arrive in the notifications, each with Apply and Dismiss. A suggestion is
/// made once: its key is remembered (preferences "suggestions.seen") whatever becomes of it, even if the notifications
/// are cleared.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string SuggestionsSeenKey = "suggestions.seen";
    internal const int MaxSuggestions = 3;

    /// <summary>Looks for suggestions in the account's games against the active roster and the matchup notes.</summary>
    internal async Task SuggestAsync(RiotAccount account, RiotHistory history)
    {
        if (_game is not { } game) return;
        try
        {
            var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Id);
            var games = history.Matches.Select(m => (Match: m, Me: m.Player(account.Puuid))).Where(g => g.Me is not null).Select(g => (g.Match, g.Me!));
            var groups = await _repository.GetGroupsAsync();
            var matchups = await _repository.GetMatchupsAsync();
            var seen = _preferences.Get(SuggestionsSeenKey, new List<string>());
            var found = RosterSuggestions.For(games, key => byKey.GetValueOrDefault(key), groups, matchups, seen.ToHashSet(), DateTimeOffset.UtcNow)
                .Take(MaxSuggestions).ToList();
            if (found.Count == 0 || RiotAccount?.Puuid != account.Puuid) return;
            foreach (var s in found)
            {
                var (title, text) = Describe(s, groups);
                Notify(NotificationKind.Suggestion, title, text, toast: s == found[0], suggestion: s);
                seen.Add(s.Key);
            }
            _preferences.Set(SuggestionsSeenKey, seen);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Couldn't look for roster suggestions");
        }
    }

    private string Name(string championId) => Game.Champion(championId)?.Name ?? championId;

    /// <summary>"Ahri: Secondary → Main?" · "You won 9 of your last 12 Middle games on Ahri."</summary>
    internal (string Title, string Text) Describe(RosterSuggestion s, IReadOnlyList<RosterGroup> groups)
    {
        var champion = Name(s.Champion);
        var role = s.Role?.DisplayName() ?? "";
        switch (s.Kind)
        {
            case SuggestionKind.Promote or SuggestionKind.Demote:
                return (L.F("{0}: {1} → {2}?", champion, s.From!.Value.Label(), s.To!.Value.Label()),
                    role.Length > 0 ? L.F("You won {0} of your last {1} {2} games on {3}.", s.Wins, s.Games, role, champion)
                        : L.F("You won {0} of your last {1} games on {2}.", s.Wins, s.Games, champion));
            case SuggestionKind.Add:
                var group = groups.FirstOrDefault(g => g.Id == s.GroupId)?.Name ?? role;
                return (L.F("Add {0} to {1}?", champion, group),
                    L.F("{0} {1} games in the last {2} days, {3} won. Added as {4}.", s.Games, role, RosterSuggestions.AddDays, s.Wins, s.To!.Value.Label()));
            default:
                var opponent = Name(s.Opponent!);
                return (s.Matchup == MatchupKind.GoodAgainst ? L.F("{0}: good against {1}?", champion, opponent) : L.F("{0}: weak against {1}?", champion, opponent),
                    L.F("You won {0} of {1} {2} games as {3} against {4}. Adds it to {3}'s matchup notes.", s.Wins, s.Games, role, champion, opponent));
        }
    }

    /// <summary>Makes the suggested change, if it still applies (the roster may have changed since).</summary>
    [RelayCommand]
    private async Task ApplySuggestionAsync(NotificationViewModel notification)
    {
        if (notification.Stored.Suggestion is not { } s || notification.Outcome is not null) return;
        notification.IsRead = true;
        var applied = false;
        var groups = await _repository.GetGroupsAsync();
        switch (s.Kind)
        {
            case SuggestionKind.Promote or SuggestionKind.Demote:
                if (groups.SelectMany(g => g.Entries).FirstOrDefault(e => e.Id == s.EntryId && e.ChampionId == s.Champion && e.Priority == s.From) is { } entry)
                {
                    await _repository.UpdateEntryAsync(entry.Id, entry.Proficiency, s.To!.Value);
                    applied = true;
                }
                break;
            case SuggestionKind.Add:
                if (groups.FirstOrDefault(g => g.Id == s.GroupId) is { } group && group.Entries.All(e => e.ChampionId != s.Champion))
                {
                    await _repository.AddEntryAsync(group.Id, s.Champion, 0, s.To ?? ChampionPriority.Pocket);
                    applied = true;
                }
                break;
            case SuggestionKind.Matchup:
                var matchups = await _repository.GetMatchupsAsync(s.Champion);
                if (matchups.All(m => m.OpponentId != s.Opponent))
                {
                    await _repository.SetMatchupAsync(s.Champion, s.Opponent!, s.Matchup!.Value,
                        L.F("From your games: {0}.", PlayerStatsFormat.Record(s.Wins, s.Games - s.Wins)), s.Role);
                    applied = true;
                }
                break;
        }
        notification.Outcome = applied ? SuggestionOutcome.Applied : SuggestionOutcome.Stale;
        CountUnread();
        SaveNotifications();
        if (applied)
        {
            ShowToast(notification.Title.TrimEnd('?') + " · " + L.T("Done"), ToastKind.Success);
            if (Rosters is { } rosters && IsRostersSection) await rosters.ReloadAsync();
        }
        else ShowToast(L.T("Your roster changed since: this suggestion no longer applies."), ToastKind.Info);
    }

    [RelayCommand]
    private void DismissSuggestion(NotificationViewModel notification)
    {
        if (notification.Stored.Suggestion is null || notification.Outcome is not null) return;
        notification.IsRead = true;
        notification.Outcome = SuggestionOutcome.Dismissed;
        CountUnread();
        SaveNotifications();
    }
}
