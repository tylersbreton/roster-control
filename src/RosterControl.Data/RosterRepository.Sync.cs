using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RosterControl.Core.Model;

namespace RosterControl.Data;

/// <summary>
/// Sync support (Core/Sync): every synced thing as an item, key "kind:id" → canonical JSON, and applying the items a
/// merge changed. Dates are whole milliseconds (UTC) so an item reads back exactly as it was written; otherwise a
/// device would see its own copy of the other's change as a new change and send it back.
/// </summary>
public sealed partial class RosterRepository
{
    public const string RosterKind = "roster", GroupKind = "group", EntryKind = "entry", ProfileKind = "profile",
        MatchupKind = "matchup", BuildKind = "build", TierListKind = "tierlist", CounterKind = "counter";

    /// <summary>Whether an item key is one this version syncs (others, from a newer version, are kept but left alone).</summary>
    public static bool OwnsSyncKey(string key) => key.IndexOf(':') is var i and > 0 && key[..i] is RosterKind or GroupKind or EntryKind or ProfileKind or MatchupKind or BuildKind or TierListKind or CounterKind;

    private static readonly JsonSerializerOptions SyncJson = new() { DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    private sealed record RosterItem(string Name, int Order, long Created);
    private sealed record GroupItem(string Roster, string Name, Position? Role, int Order, string? Color, long Created);
    private sealed record EntryItem(string Group, string Champion, int Order, int Proficiency, ChampionPriority Priority, long Added);
    private sealed record ProfileItem(string Notes, List<string> Tags);
    private sealed record MatchupItem(string Champion, string Opponent, Position? Role, Core.Model.MatchupKind Kind, string Note, int Order, long Updated);
    private sealed record BuildItem(string Champion, string Name, Position? Role, int Order, bool IsDefault, string? GameVersion, RunePageData Runes,
        ItemSetData Items, List<string> Spells, string Skills, string Notes, long Updated, string? GalleryId, string? GalleryKey, long? GalleryPublished,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CopiedFrom = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? CopiedVersion = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CopiedContent = null); // left out when empty: builds that aren't copies sync as before
    private sealed record TierListItem(string Name, Position? Role, int Order, List<TierData> Tiers, long Created, long Updated);
    private sealed record CounterItem(Position Role, string Enemy, string Champion, string Note, int Order, long Updated);

    private static long Ms(DateTimeOffset d) => d.ToUnixTimeMilliseconds();
    private static DateTimeOffset At(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms);
    private static string Key(string kind, string id) => $"{kind}:{id}";
    private static string Json<T>(T item) => JsonSerializer.Serialize(item, SyncJson);

    /// <summary>Everything that syncs, as items (key → JSON). Empty notes on a champion count as no item.</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetSyncItemsAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await ReadSyncItemsAsync(db, ct).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, string>> ReadSyncItemsAsync(RosterDbContext db, CancellationToken ct)
    {
        var items = new Dictionary<string, string>(StringComparer.Ordinal);
        var rosters = await db.Rosters.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var groups = await db.Groups.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var entries = await db.Entries.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var rosterSid = rosters.ToDictionary(r => r.Id, r => r.SyncId);
        var groupSid = groups.ToDictionary(g => g.Id, g => g.SyncId);
        foreach (var r in rosters) items[Key(RosterKind, r.SyncId)] = Json(new RosterItem(r.Name, r.SortOrder, Ms(r.CreatedAt)));
        foreach (var g in groups.Where(g => rosterSid.ContainsKey(g.RosterId)))
            items[Key(GroupKind, g.SyncId)] = Json(new GroupItem(rosterSid[g.RosterId], g.Name, g.Role, g.SortOrder, g.Color, Ms(g.CreatedAt)));
        foreach (var e in entries.Where(e => groupSid.ContainsKey(e.GroupId)))
            items[Key(EntryKind, e.SyncId)] = Json(new EntryItem(groupSid[e.GroupId], e.ChampionId, e.SortOrder, e.Proficiency, e.Priority, Ms(e.AddedAt)));
        foreach (var p in await db.Profiles.AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            if (p.Notes.Length > 0 || p.Tags.Count > 0) items[Key(ProfileKind, p.ChampionId)] = Json(new ProfileItem(p.Notes, p.Tags));
        foreach (var m in await db.Matchups.AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            items[Key(MatchupKind, m.SyncId)] = Json(new MatchupItem(m.ChampionId, m.OpponentId, m.Role, m.Kind, m.Note, m.SortOrder, Ms(m.UpdatedAt)));
        foreach (var b in await db.Builds.AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            items[Key(BuildKind, b.SyncId)] = Json(new BuildItem(b.ChampionId, b.Name, b.Role, b.SortOrder, b.IsDefault, b.GameVersion, b.Runes, b.Items,
                b.SummonerSpells, b.SkillOrder, b.Notes, Ms(b.UpdatedAt), b.GalleryId, b.GalleryKey, b.GalleryPublishedAt is { } g ? Ms(g) : null,
                b.CopiedFromId, b.CopiedVersion is { } c ? Ms(c) : null, b.CopiedContent));
        foreach (var t in await db.TierLists.AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            items[Key(TierListKind, t.SyncId)] = Json(new TierListItem(t.Name, t.Role, t.SortOrder, t.Tiers, Ms(t.CreatedAt), Ms(t.UpdatedAt)));
        foreach (var a in await db.CounterAnswers.AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            items[Key(CounterKind, a.SyncId)] = Json(new CounterItem(a.Role, a.EnemyId, a.ChampionId, a.Note, a.SortOrder, Ms(a.UpdatedAt)));
        return items;
    }

    /// <summary>Whether there's anything of the user's beyond the first-run roster: placements, notes, matchups, builds, tier lists or a counter plan.</summary>
    public async Task<bool> HasOwnDataAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct).ConfigureAwait(false);
        return await db.Entries.AnyAsync(ct).ConfigureAwait(false) || await db.Builds.AnyAsync(ct).ConfigureAwait(false)
            || await db.Matchups.AnyAsync(ct).ConfigureAwait(false) || await db.TierLists.AnyAsync(ct).ConfigureAwait(false)
            || await db.CounterAnswers.AnyAsync(ct).ConfigureAwait(false)
            || await db.Profiles.AnyAsync(p => p.Notes != "", ct).ConfigureAwait(false) || await db.Rosters.CountAsync(ct).ConfigureAwait(false) > 1;
    }

    /// <summary>
    /// Joining with <c>Merge</c>: this device's rosters take the ids of synced rosters with the same name (or, when each
    /// side has just one, of that one), and their groups the ids of the matching synced groups (same role; same name for
    /// groups without one), so the two become one roster instead of two of each. Placements come along by group (a
    /// champion in both takes the synced placement). Returns how many rosters were matched.
    /// </summary>
    public Task<int> AdoptSyncIdsAsync(IReadOnlyDictionary<string, string> synced, CancellationToken ct = default) => WriteAsync(async db =>
    {
        T? Read<T>(string json) where T : class
        {
            try { return JsonSerializer.Deserialize<T>(json, SyncJson); }
            catch (JsonException) { return null; }
        }
        static string? IdOf(string key, string kind) => key.StartsWith(kind + ":", StringComparison.Ordinal) ? key[(kind.Length + 1)..] : null;
        var theirRosters = synced.Select(kv => (Id: IdOf(kv.Key, RosterKind), Item: IdOf(kv.Key, RosterKind) is null ? null : Read<RosterItem>(kv.Value)))
            .Where(r => r.Id is not null && r.Item is not null).OrderBy(r => r.Item!.Order).ToList();
        var theirGroups = synced.Select(kv => (Id: IdOf(kv.Key, GroupKind), Item: IdOf(kv.Key, GroupKind) is null ? null : Read<GroupItem>(kv.Value)))
            .Where(g => g.Id is not null && g.Item is not null).OrderBy(g => g.Item!.Order).ToList();
        var rosters = await db.Rosters.OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync(ct).ConfigureAwait(false);
        var taken = rosters.Select(r => r.SyncId).ToHashSet(StringComparer.Ordinal);
        var pairs = new List<(Roster Mine, string Theirs)>();
        foreach (var r in rosters)
        {
            if (theirRosters.Any(t => t.Id == r.SyncId)) continue; // already the same roster
            var match = theirRosters.FirstOrDefault(t => !taken.Contains(t.Id!) && string.Equals(t.Item!.Name.Trim(), r.Name.Trim(), StringComparison.CurrentCultureIgnoreCase));
            if (match.Id is null) continue;
            pairs.Add((r, match.Id));
            taken.Add(match.Id);
        }
        if (pairs.Count == 0 && rosters.Count == 1 && theirRosters.Count == 1 && rosters[0].SyncId != theirRosters[0].Id)
            pairs.Add((rosters[0], theirRosters[0].Id!));
        if (pairs.Count == 0) return 0;

        var groups = await db.Groups.ToListAsync(ct).ConfigureAwait(false);
        var groupIds = groups.Select(g => g.SyncId).ToHashSet(StringComparer.Ordinal);
        foreach (var (mine, theirs) in pairs)
        {
            var candidates = theirGroups.Where(g => g.Item!.Roster == theirs && !groupIds.Contains(g.Id!)).ToList();
            foreach (var g in groups.Where(g => g.RosterId == mine.Id).OrderBy(g => g.SortOrder))
            {
                var match = candidates.FirstOrDefault(t => t.Item!.Role == g.Role
                    && (g.Role is not null || string.Equals(t.Item.Name.Trim(), g.Name.Trim(), StringComparison.CurrentCultureIgnoreCase)));
                if (match.Id is null) continue;
                candidates.Remove(match);
                groupIds.Add(match.Id);
                g.SyncId = match.Id;
            }
            mine.SyncId = theirs;
        }
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return pairs.Count;
    }, matched => matched > 0, ct);

    /// <summary>
    /// Applies what a merge changed (key → JSON, null = delete), each only if the item is still what
    /// <paramref name="expected"/> says (key → JSON, missing = absent): one changed here in the meantime is left for the
    /// next sync. A placement or matchup that matches one already here (same group and champion; same champions and
    /// role) takes the incoming id instead of becoming a second one. Returns the keys applied.
    /// </summary>
    public Task<IReadOnlySet<string>> ApplySyncAsync(IReadOnlyDictionary<string, string?> changes, IReadOnlyDictionary<string, string> expected,
        CancellationToken ct = default) => WriteAsync<IReadOnlySet<string>>(async db =>
    {
        var applied = new HashSet<string>(StringComparer.Ordinal);
        if (changes.Count == 0) return applied;
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var now = await ReadSyncItemsAsync(db, ct).ConfigureAwait(false);
        var ready = changes.Where(c => (now.TryGetValue(c.Key, out var cur) ? cur : null) == (expected.TryGetValue(c.Key, out var exp) ? exp : null))
            .ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
        static (string Kind, string Id) Split(string key) => key.IndexOf(':') is var i and > 0 ? (key[..i], key[(i + 1)..]) : ("", key);
        IEnumerable<(string Key, string Id, string? Json)> Of(string kind) =>
            ready.Select(c => (c.Key, Split(c.Key), c.Value)).Where(c => c.Item2.Kind == kind).Select(c => (c.Key, c.Item2.Id, c.Value));
        T? Read<T>(string json) where T : class
        {
            try { return JsonSerializer.Deserialize<T>(json, SyncJson); }
            catch (JsonException) { return null; }
        }

        // Upserts parents first; deletes children first (a deleted roster takes its groups and placements with it).
        foreach (var (key, id, json) in Of(RosterKind).Where(c => c.Json is not null))
        {
            if (Read<RosterItem>(json!) is not { } item) continue;
            var r = await db.Rosters.FirstOrDefaultAsync(x => x.SyncId == id, ct).ConfigureAwait(false);
            if (r is null) db.Rosters.Add(r = new Roster { SyncId = id });
            (r.Name, r.SortOrder, r.CreatedAt) = (Clean(item.Name, 60, "Roster"), item.Order, At(item.Created));
            applied.Add(key);
        }
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var rosterIds = await db.Rosters.ToDictionaryAsync(r => r.SyncId, r => r.Id, ct).ConfigureAwait(false);
        foreach (var (key, id, json) in Of(GroupKind).Where(c => c.Json is not null))
        {
            if (Read<GroupItem>(json!) is not { } item || !rosterIds.TryGetValue(item.Roster, out var rosterId)) continue;
            var g = await db.Groups.FirstOrDefaultAsync(x => x.SyncId == id, ct).ConfigureAwait(false);
            if (g is null) db.Groups.Add(g = new RosterGroup { SyncId = id });
            (g.RosterId, g.Name, g.Role, g.SortOrder, g.Color, g.CreatedAt) = (rosterId, Clean(item.Name, 80, "Group"), item.Role, item.Order, item.Color, At(item.Created));
            applied.Add(key);
        }
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var groupIds = await db.Groups.ToDictionaryAsync(g => g.SyncId, g => g.Id, ct).ConfigureAwait(false);
        foreach (var (key, id, json) in Of(EntryKind))
        {
            if (json is null)
            {
                await db.Entries.Where(x => x.SyncId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                applied.Add(key);
                continue;
            }
            if (Read<EntryItem>(json) is not { } item || !groupIds.TryGetValue(item.Group, out var groupId)) continue;
            var e = await db.Entries.FirstOrDefaultAsync(x => x.SyncId == id, ct).ConfigureAwait(false);
            var same = await db.Entries.FirstOrDefaultAsync(x => x.GroupId == groupId && x.ChampionId == item.Champion && x.SyncId != id, ct).ConfigureAwait(false);
            if (e is null && same is not null) (e, same) = (same, null);
            if (same is not null) db.Entries.Remove(same);
            if (e is null) db.Entries.Add(e = new RosterEntry());
            (e.SyncId, e.GroupId, e.ChampionId, e.SortOrder, e.Proficiency, e.Priority, e.AddedAt) =
                (id, groupId, item.Champion, item.Order, Math.Clamp(item.Proficiency, 0, 5), item.Priority, At(item.Added));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            applied.Add(key);
        }
        foreach (var (key, id, _) in Of(GroupKind).Where(c => c.Json is null))
        {
            var gid = await db.Groups.Where(x => x.SyncId == id).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (gid is { } g) await db.Entries.Where(x => x.GroupId == g).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await db.Groups.Where(x => x.SyncId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            applied.Add(key);
        }
        foreach (var (key, id, _) in Of(RosterKind).Where(c => c.Json is null))
        {
            // The last roster stays (the app always has one); the next sync tells the other devices it's still here.
            if (await db.Rosters.CountAsync(ct).ConfigureAwait(false) <= 1) continue;
            var rid = await db.Rosters.Where(x => x.SyncId == id).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (rid is { } r)
            {
                var gs = await db.Groups.Where(x => x.RosterId == r).Select(x => x.Id).ToListAsync(ct).ConfigureAwait(false);
                await db.Entries.Where(x => gs.Contains(x.GroupId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                await db.Groups.Where(x => x.RosterId == r).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                await db.Rosters.Where(x => x.Id == r).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            }
            applied.Add(key);
        }

        foreach (var (key, id, json) in Of(ProfileKind))
        {
            var p = await db.Profiles.FirstOrDefaultAsync(x => x.ChampionId == id, ct).ConfigureAwait(false);
            if (json is null)
            {
                if (p is not null) db.Profiles.Remove(p);
            }
            else if (Read<ProfileItem>(json) is { } item)
            {
                if (p is null) db.Profiles.Add(p = new ChampionProfile { ChampionId = id });
                (p.Notes, p.Tags, p.UpdatedAt) = (item.Notes, item.Tags, DateTimeOffset.UtcNow);
            }
            else continue;
            applied.Add(key);
        }
        foreach (var (key, id, json) in Of(MatchupKind))
        {
            if (json is null)
            {
                await db.Matchups.Where(x => x.SyncId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                applied.Add(key);
                continue;
            }
            if (Read<MatchupItem>(json) is not { } item) continue;
            var m = await db.Matchups.FirstOrDefaultAsync(x => x.SyncId == id, ct).ConfigureAwait(false);
            var same = await db.Matchups.FirstOrDefaultAsync(x => x.ChampionId == item.Champion && x.OpponentId == item.Opponent && x.Role == item.Role && x.SyncId != id, ct).ConfigureAwait(false);
            if (m is null && same is not null) (m, same) = (same, null);
            if (same is not null) db.Matchups.Remove(same);
            if (m is null) db.Matchups.Add(m = new Matchup());
            (m.SyncId, m.ChampionId, m.OpponentId, m.Role, m.Kind, m.Note, m.SortOrder, m.UpdatedAt) =
                (id, item.Champion, item.Opponent, item.Role, item.Kind, item.Note, item.Order, At(item.Updated));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            applied.Add(key);
        }
        foreach (var (key, id, json) in Of(BuildKind))
        {
            if (json is null)
            {
                await db.Builds.Where(x => x.SyncId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                applied.Add(key);
                continue;
            }
            if (Read<BuildItem>(json) is not { } item) continue;
            var b = await db.Builds.FirstOrDefaultAsync(x => x.SyncId == id, ct).ConfigureAwait(false);
            if (b is null) db.Builds.Add(b = new Build { SyncId = id });
            (b.ChampionId, b.Name, b.Role, b.SortOrder, b.IsDefault, b.GameVersion) = (item.Champion, item.Name, item.Role, item.Order, item.IsDefault, item.GameVersion);
            (b.Runes, b.Items, b.SummonerSpells, b.SkillOrder, b.Notes, b.UpdatedAt) = (item.Runes ?? new(), item.Items ?? new(), item.Spells ?? ["", ""], item.Skills ?? "", item.Notes ?? "", At(item.Updated));
            (b.GalleryId, b.GalleryKey, b.GalleryPublishedAt) = (item.GalleryId, item.GalleryKey, item.GalleryPublished is { } g ? At(g) : null);
            (b.CopiedFromId, b.CopiedVersion, b.CopiedContent) = (item.CopiedFrom, item.CopiedVersion is { } c ? At(c) : null, item.CopiedContent);
            applied.Add(key);
        }
        foreach (var (key, id, json) in Of(TierListKind))
        {
            if (json is null)
            {
                await db.TierLists.Where(x => x.SyncId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                applied.Add(key);
                continue;
            }
            if (Read<TierListItem>(json) is not { } item) continue;
            var t = await db.TierLists.FirstOrDefaultAsync(x => x.SyncId == id, ct).ConfigureAwait(false);
            if (t is null) db.TierLists.Add(t = new TierList { SyncId = id });
            (t.Name, t.Role, t.SortOrder, t.Tiers, t.CreatedAt, t.UpdatedAt) = (item.Name, item.Role, item.Order, item.Tiers ?? [], At(item.Created), At(item.Updated));
            applied.Add(key);
        }
        foreach (var (key, id, json) in Of(CounterKind))
        {
            if (json is null)
            {
                await db.CounterAnswers.Where(x => x.SyncId == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
                applied.Add(key);
                continue;
            }
            if (Read<CounterItem>(json) is not { } item || !Enum.IsDefined(item.Role) || string.IsNullOrEmpty(item.Enemy) || string.IsNullOrEmpty(item.Champion)) continue;
            var a = await db.CounterAnswers.FirstOrDefaultAsync(x => x.SyncId == id, ct).ConfigureAwait(false);
            // The same answer added on two devices: one stays (the pair is unique).
            var same = await db.CounterAnswers.FirstOrDefaultAsync(x => x.Role == item.Role && x.EnemyId == item.Enemy && x.ChampionId == item.Champion && x.SyncId != id, ct).ConfigureAwait(false);
            if (a is null && same is not null) (a, same) = (same, null);
            if (same is not null) db.CounterAnswers.Remove(same);
            if (a is null) db.CounterAnswers.Add(a = new CounterAnswer());
            (a.SyncId, a.Role, a.EnemyId, a.ChampionId, a.Note, a.SortOrder, a.UpdatedAt) = (id, item.Role, item.Enemy, item.Champion, item.Note ?? "", item.Order, At(item.Updated));
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            applied.Add(key);
        }
        // Kinds this version doesn't know (a newer app's) are left out: their keys aren't applied.
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return applied;
    }, applied => applied.Count > 0, ct); // a sync that brought nothing isn't a change (it would schedule the next sync, and so on)
}
