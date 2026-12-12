using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>Spreadsheet (CSV) exports: the stats table, the items, every roster placement and every matchup.</summary>
public static class CsvExports
{
    /// <summary>Asks where to save <paramref name="csv"/> (or shares it on iOS), saves it, and offers to open it.</summary>
    public static async Task SaveAsync(IShell shell, string title, string suggestedName, string csv)
    {
        var safe = string.Concat(suggestedName.Split(Path.GetInvalidFileNameChars()));
        try
        {
            var saved = await shell.SaveFileAsync(title, L.F("{0}.{1}", safe, Csv.Extension), Csv.Extension, L.T("CSV spreadsheet"), path => Csv.SaveAsync(path, csv));
            if (saved is null) return;
            if (saved.Path is { } path)
                shell.ShowToast(L.F("Saved {0}", saved.Name), ToastKind.Success, L.T("Open"), () =>
                {
                    shell.Launcher.OpenFile(path);
                    return Task.CompletedTask;
                });
            else
                shell.ShowToast(L.F("Exported {0}", saved.Name), ToastKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            shell.ShowToast(L.T("Couldn't save the file: ") + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>Every placement in every roster: one row per champion per group.</summary>
    public static string Rosters(IReadOnlyList<Roster> rosters, IReadOnlyList<RosterGroup> groups, GameDataSnapshot game)
    {
        var byRoster = rosters.ToDictionary(r => r.Id);
        var rows = groups
            .OrderBy(g => byRoster.TryGetValue(g.RosterId, out var r) ? r.SortOrder : int.MaxValue).ThenBy(g => g.RosterId).ThenBy(g => g.SortOrder)
            .SelectMany(g => g.Entries.OrderBy(e => e.SortOrder).Select(e => new object?[]
            {
                byRoster.TryGetValue(g.RosterId, out var r) ? r.Name : "",
                g.Name,
                g.Role?.DisplayName() ?? "",
                game.Champion(e.ChampionId)?.Name ?? e.ChampionId,
                e.Priority.Label(),
                e.Proficiency,
                e.AddedAt.ToLocalTime().ToString("yyyy-MM-dd"),
            }));
        return Csv.Write([L.T("Roster"), L.T("Group"), L.T("Role"), L.T("Champion"), L.T("Priority"), L.T("Stars"), L.T("Added")], rows);
    }

    /// <summary>Every matchup: champion, opponent, role (blank = all roles), good or weak, and the note.</summary>
    public static string Matchups(IReadOnlyList<Matchup> matchups, GameDataSnapshot game)
    {
        string Name(string id) => game.Champion(id)?.Name ?? id;
        var rows = matchups
            .OrderBy(m => Name(m.ChampionId), StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Kind).ThenBy(m => Name(m.OpponentId), StringComparer.OrdinalIgnoreCase)
            .Select(m => new object?[]
            {
                Name(m.ChampionId),
                Name(m.OpponentId),
                m.Role?.DisplayName() ?? L.T("All roles"),
                m.Kind == MatchupKind.GoodAgainst ? L.T("Good against") : L.T("Weak against"),
                m.Note.Trim(),
            });
        return Csv.Write([L.T("Champion"), L.T("Opponent"), L.T("Role"), L.T("Matchup"), L.T("Note")], rows);
    }

    /// <summary>The stats table as shown (filters and sort), at its level.</summary>
    public static string Stats(IReadOnlyList<ChampionStatRow> rows, int level)
    {
        var header = new List<string> { L.T("Champion"), L.T("Class"), L.T("Roles"), L.T("Melee or ranged"), L.T("In my roster"), L.T("Level") };
        header.AddRange(StatColumn.All.Select(c => c.Key switch
        {
            "ad" => L.T("Attack damage"),
            "as" => L.T("Attack speed"),
            "mr" => L.T("Magic resist"),
            "ms" => L.T("Move speed"),
            "range" => L.T("Attack range"),
            "hpgrowth" => L.T("Health per level"),
            "adgrowth" => L.T("Attack damage per level"),
            "winrate" => L.T("Win rate % (OP.GG)"),
            "pickrate" => L.T("Pick rate % (OP.GG)"),
            "banrate" => L.T("Ban rate % (OP.GG)"),
            _ => c.Header,
        }));
        return Csv.Write(header, rows.Select(r => new object?[]
        {
            r.Name,
            r.ClassText,
            string.Join(" · ", r.Champion.Positions.Select(p => p.DisplayName())),
            r.RangeText,
            r.IsInRoster,
            level,
        }.Concat(r.Cells.Select(c => (object?)c.Value))));
    }

    /// <summary>The items as shown (filters and sort): cost, gold value and efficiency, maps, builds and each stat.</summary>
    public static string Items(IReadOnlyList<ItemTileViewModel> tiles, IReadOnlyDictionary<string, List<ItemUsage>> usage, string? previousPatch = null)
    {
        var stats = tiles.SelectMany(t => BuildCalculator.StatsOf(t.Item)).Select(s => (s.Name, s.IsPercent)).Distinct().ToList();
        var header = new List<string> { L.T("Item"), L.T("Item id"), L.T("Tier"), L.T("Cost"), L.T("Gold value"), L.T("Gold efficiency %"), L.T("Summoner's Rift"), L.T("ARAM"), L.T("Builds using it"), L.T("Used in") };
        header.AddRange(stats.Select(s => s.IsPercent ? s.Name + " %" : s.Name));
        header.AddRange([L.T("Effects"), L.T("Stats from passives")]);
        if (previousPatch is not null) header.Add(L.T("Changes this patch"));
        return Csv.Write(header, tiles.Select(t =>
        {
            var own = BuildCalculator.StatsOf(t.Item);
            var used = usage.TryGetValue(t.Item.Id, out var u) ? u : [];
            var row = new object?[]
            {
                t.Name,
                t.Item.Id,
                t.Item.Tier.ToString(),
                t.Item.TotalGold,
                t.Efficiency is { } e ? Math.Round(e.Worth) : null,
                t.Efficiency is { } e2 ? Math.Round(e2.Percent, 1) : null,
                t.Item.OnSummonersRift,
                t.Item.OnAram,
                used.Select(x => x.BuildId).Distinct().Count(),
                string.Join("; ", used.Select(x => x.Text).Distinct()),
            }.Concat(stats.Select(s => own.Where(o => o.Name == s.Name && o.IsPercent == s.IsPercent).Sum(o => o.Value) is var v && v != 0 ? (object?)v : null))
            .Concat([t.EffectsText.Replace(" · ", "; ", StringComparison.Ordinal), t.PassiveText]);
            return previousPatch is null ? row : row.Append(t.ChangeText ?? "");
        }));
    }
}
