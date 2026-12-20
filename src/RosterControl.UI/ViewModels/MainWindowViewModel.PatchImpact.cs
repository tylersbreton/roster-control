using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Patch review's champion changes: the newest patch's changes from the Worker, your champions first (any roster), with
/// OP.GG's win, pick and ban rates against the last patch, and a flag when one of yours dropped a lot.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The patch whose champion changes were looked at on Patch review (the banner stops counting them).</summary>
    internal const string ChampionsSeenKey = "patchReview.championsSeen";

    private readonly IPatchChangesService _patchChanges;
    private int _impactScan;

    /// <summary>The champion to scroll to when Patch review opens (from a champion page's patch pill).</summary>
    private string? _patchReviewFocus;

    /// <summary>"16.24.1" → "16.24".</summary>
    internal static string PatchOf(string version)
    {
        var parts = version.Split('.');
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : version;
    }

    private async Task RefreshPatchImpactAsync()
    {
        if (_game is not { } game || !_patchChanges.IsConfigured) return;
        var scan = ++_impactScan;
        var patch = PatchOf(game.Version);
        var changes = await _patchChanges.GetAsync(patch, false, CancellationToken.None);
        // Off the UI thread: reading the saved days can take a moment once an hour.
        var history = Meta.IsConfigured ? await Task.Run(() => Meta.GetHistoryAsync(false, CancellationToken.None)) : MetaHistory.Empty;
        var roles = await YourRolesAsync();
        if (scan != _impactScan || !ReferenceEquals(game, _game)) return;

        var meta = changes is null ? null : PatchMeta.For(history, patch, changes.Previous);
        var impacts = new List<ChampionImpact>();
        foreach (var champion in game.Champions)
        {
            var change = changes?.For(champion.Id);
            var yours = roles.TryGetValue(champion.Id, out var played);
            var moves = new List<MetaMove>();
            if (meta is not null)
            {
                // The roles you play it in; else (or when none has numbers) its main role.
                foreach (var role in played ?? []) if (meta.For(champion.Id, role) is { } move) moves.Add(move);
                if (moves.Count == 0 && meta.MainRole(champion.Id) is { } main && meta.For(champion.Id, main) is { } mainMove) moves.Add(mainMove);
            }
            if (change is null && !(yours && moves.Any(m => m.IsBigDrop))) continue;
            impacts.Add(new ChampionImpact(game, champion, change, yours, moves));
        }

        // Items, runes and spells A–Z by their name in the app's language.
        List<NextEntryRow> Rows(NextKind kind) => changes?.Others is not { } others ? []
            : others.Of(kind).Select(e => new NextEntryRow(game, others, e)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Review.Items = Rows(NextKind.Item);
        Review.Runes = Rows(NextKind.Rune);
        Review.Spells = Rows(NextKind.Spell);
        Review.Changes = changes;
        Review.YourChampions = impacts.Where(i => i.IsYours).OrderByDescending(i => i.HasDrop).ThenBy(i => i.ChampionName, StringComparer.CurrentCultureIgnoreCase).ToList();
        Review.OtherChampions = impacts.Where(i => !i.IsYours).OrderBy(i => i.ChampionName, StringComparer.CurrentCultureIgnoreCase).ToList();
        Review.MetaNote = changes is null || !Meta.IsConfigured ? ""
            : meta is { } m ? L.F("Win rates are OP.GG Emerald+: {0}'s final numbers against {1} so far ({2} days).", changes.Previous, patch, m.Days)
            : L.F("OP.GG's win rates for {0} are compared with {1} once {0} has {2} days of games.", patch, changes.Previous, PatchMeta.MinDays);
        Review.ChampionsSeen = changes is not null && _preferences.Get(ChampionsSeenKey, "") == changes.Patch;
    }

    /// <summary>Champions on any of your rosters, with the roles of the groups they're in (none for groups without a role).</summary>
    private async Task<Dictionary<string, HashSet<Position>>> YourRolesAsync()
    {
        var result = new Dictionary<string, HashSet<Position>>(StringComparer.OrdinalIgnoreCase);
        foreach (var roster in await _repository.GetRostersAsync())
            foreach (var group in await _repository.GetGroupsAsync(roster.Id))
                foreach (var entry in group.Entries)
                {
                    if (!result.TryGetValue(entry.ChampionId, out var set)) result[entry.ChampionId] = set = [];
                    if (group.Role is { } role) set.Add(role);
                }
        return result;
    }

    /// <summary>Patch review looked at: the banner stops counting this patch's champion changes.</summary>
    internal void MarkPatchChampionsSeen()
    {
        if (Review.Changes is not { } changes) return;
        _preferences.Set(ChampionsSeenKey, changes.Patch);
        Review.ChampionsSeen = true;
    }

    /// <summary>Opens Patch review scrolled to <paramref name="championId"/>'s changes (a champion page's patch pill).</summary>
    public void OpenPatchReviewAt(string championId)
    {
        _patchReviewFocus = championId;
        OpenPatchReview();
    }

    private string? TakePatchReviewFocus()
    {
        var focus = _patchReviewFocus;
        _patchReviewFocus = null;
        return focus;
    }

    /// <summary>"Find alternatives": the Meta table for <paramref name="role"/>, best win rate first.</summary>
    public async Task OpenBestInRoleAsync(Position role)
    {
        Stats?.ShowBestInRole(role);
        await NavigateAsync(Section.Stats, pushHistory: true);
    }
}
