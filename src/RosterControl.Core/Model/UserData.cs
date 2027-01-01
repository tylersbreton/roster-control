namespace RosterControl.Core.Model;

// Persistent user data. These are plain classes; the Data project maps them with EF Core (SQLite).
// Champions, items, runes and spells are referenced by their stable Data Dragon identifiers.

/// <summary>Ids that name the same item on every device that syncs (Core/Sync): 32 random hex characters.</summary>
public static class SyncIds
{
    public static string New() => Guid.NewGuid().ToString("N");
}

/// <summary>
/// A named set of roster groups, e.g. "Solo/Duo", "Flex" or "ARAM". Builds, matchups, notes and tags belong to the
/// champion and are shared by every roster.
/// </summary>
public sealed class Roster
{
    public int Id { get; set; }
    /// <summary>The same item on every synced device (random; see Core/Sync). Never copied to a new item.</summary>
    public string SyncId { get; set; } = SyncIds.New();
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>How a new roster starts.</summary>
public enum RosterTemplate
{
    /// <summary>One group per role (Top, Jungle, Middle, Bottom, Support).</summary>
    Roles,
    Empty,
    /// <summary>A copy of another roster's groups and placements.</summary>
    Copy,
}

/// <summary>A named group of champions (by default one per role).</summary>
public sealed class RosterGroup
{
    public int Id { get; set; }
    /// <summary>The same item on every synced device (random; see Core/Sync). Never copied to a new item.</summary>
    public string SyncId { get; set; } = SyncIds.New();
    public int RosterId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Optional role the group represents (drives the group icon and the role of new builds).</summary>
    public Position? Role { get; set; }
    public int SortOrder { get; set; }
    /// <summary>Accent colour (#RRGGBB).</summary>
    public string? Color { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<RosterEntry> Entries { get; set; } = [];
}

/// <summary>A champion placed in a roster group, with the player's own proficiency and priority for that placement.</summary>
public sealed class RosterEntry
{
    public int Id { get; set; }
    /// <summary>The same item on every synced device (random; see Core/Sync). Never copied to a new item.</summary>
    public string SyncId { get; set; } = SyncIds.New();
    public int GroupId { get; set; }
    /// <summary>Data Dragon champion id (e.g. "MonkeyKing").</summary>
    public string ChampionId { get; set; } = "";
    public int SortOrder { get; set; }
    /// <summary>0 (unrated) to 5.</summary>
    public int Proficiency { get; set; }
    public ChampionPriority Priority { get; set; } = ChampionPriority.Secondary;
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Champion-level notes and tags (shared by all placements of the champion).</summary>
public sealed class ChampionProfile
{
    public string ChampionId { get; set; } = "";
    public string Notes { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// "<see cref="ChampionId"/> is good/weak against <see cref="OpponentId"/>", either in every role (<see cref="Role"/>
/// null) or only when played in one role. A role-specific matchup overrides the all-roles one for that role.
/// </summary>
public sealed class Matchup
{
    public int Id { get; set; }
    /// <summary>The same item on every synced device (random; see Core/Sync). Never copied to a new item.</summary>
    public string SyncId { get; set; } = SyncIds.New();
    public string ChampionId { get; set; } = "";
    public string OpponentId { get; set; } = "";
    /// <summary>Role this matchup applies to; null = all roles.</summary>
    public Position? Role { get; set; }
    public MatchupKind Kind { get; set; }
    public string Note { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A saved build for a champion: rune page, item set, summoner spells and skill order.</summary>
public sealed class Build
{
    public int Id { get; set; }
    /// <summary>The same item on every synced device (random; see Core/Sync). Never copied to a new item.</summary>
    public string SyncId { get; set; } = SyncIds.New();
    public string ChampionId { get; set; } = "";
    public string Name { get; set; } = "New build";
    public Position? Role { get; set; }
    public int SortOrder { get; set; }
    /// <summary>The go-to build for its <see cref="Role"/> (at most one per champion and role; null role = any role).</summary>
    public bool IsDefault { get; set; }
    /// <summary>Data Dragon version current when the build was last edited (used to draw items removed since).</summary>
    public string? GameVersion { get; set; }
    public RunePageData Runes { get; set; } = new();
    public ItemSetData Items { get; set; } = new();
    /// <summary>Two summoner spell ids (Data Dragon ids such as "SummonerFlash"); empty string = empty slot.</summary>
    public List<string> SummonerSpells { get; set; } = ["", ""];
    /// <summary>One character per champion level: Q, W, E, R, or '-' for unassigned. Up to 18 characters.</summary>
    public string SkillOrder { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>The build's id in the build gallery once published from this device; null when it isn't.</summary>
    public string? GalleryId { get; set; }
    /// <summary>
    /// The secret that lets this device update or take down its published build (the gallery keeps only its hash). Kept
    /// in backups, so a restored device still owns its builds; never in shared roster files or copies.
    /// </summary>
    public string? GalleryKey { get; set; }
    /// <summary>When this device last published or updated the build in the gallery (later edits aren't there yet).</summary>
    public DateTimeOffset? GalleryPublishedAt { get; set; }

    /// <summary>The gallery build this one was copied from, to hear when its author updates it; null when it wasn't.</summary>
    public string? CopiedFromId { get; set; }
    /// <summary>The version of that gallery build last taken (its UpdatedAt): a newer one is an update.</summary>
    public DateTimeOffset? CopiedVersion { get; set; }
    /// <summary>
    /// What was last taken from the gallery (<see cref="Abstractions.GalleryBuildContent"/> as JSON): shows what the
    /// author changed since, and whether this copy was changed here (then an update asks before replacing it).
    /// </summary>
    public string? CopiedContent { get; set; }

    /// <summary>A new build with this one's content (its own: never the gallery link, which stays with the original).</summary>
    public Build CloneAsNew(string name) => new()
    {
        ChampionId = ChampionId,
        Name = name,
        Role = Role,
        GameVersion = GameVersion,
        Runes = Runes.Clone(),
        Items = Items.Clone(),
        SummonerSpells = [.. SummonerSpells],
        SkillOrder = SkillOrder,
        Notes = Notes,
    };
}

public sealed class RunePageData
{
    public int? PrimaryStyleId { get; set; }
    public int? SubStyleId { get; set; }
    /// <summary>Keystone + three primary runes, one per row (0 = not chosen).</summary>
    public List<int> PrimaryPerks { get; set; } = [0, 0, 0, 0];
    /// <summary>Up to two secondary runes in selection order (oldest first).</summary>
    public List<int> SubPerks { get; set; } = [];
    /// <summary>Offense, flex and defense stat shards (0 = not chosen).</summary>
    public List<int> Shards { get; set; } = [0, 0, 0];

    public RunePageData Clone() => new()
    {
        PrimaryStyleId = PrimaryStyleId,
        SubStyleId = SubStyleId,
        PrimaryPerks = [.. PrimaryPerks],
        SubPerks = [.. SubPerks],
        Shards = [.. Shards],
    };
}

public sealed class ItemSetData
{
    public List<ItemBlockData> Blocks { get; set; } = [];

    public ItemSetData Clone() => new() { Blocks = Blocks.Select(b => new ItemBlockData { Name = b.Name, Items = [.. b.Items] }).ToList() };

    public static ItemSetData CreateDefault() => new()
    {
        Blocks =
        [
            new ItemBlockData { Name = "Starting Items" },
            new ItemBlockData { Name = "Core Build" },
            new ItemBlockData { Name = "Situational" },
        ],
    };
}

public sealed class ItemBlockData
{
    public string Name { get; set; } = "";
    /// <summary>Data Dragon item ids, in order. Duplicates are allowed (e.g. two potions).</summary>
    public List<string> Items { get; set; } = [];
}

/// <summary>
/// A named tier list ("Mid tiers", "Fun picks"): ranked rows of champions, each champion at most once. Unplaced
/// champions aren't stored. Independent of rosters.
/// </summary>
public sealed class TierList
{
    public int Id { get; set; }
    /// <summary>The same item on every synced device (random; see Core/Sync). Never copied to a new item.</summary>
    public string SyncId { get; set; } = SyncIds.New();
    public string Name { get; set; } = "";
    /// <summary>Optional role the list ranks champions for (filters the pool and labels the list); null = any role.</summary>
    public Position? Role { get; set; }
    public int SortOrder { get; set; }
    /// <summary>Top tier first.</summary>
    public List<TierData> Tiers { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>S, A, B, C and D, from red to blue.</summary>
    public static List<TierData> DefaultTiers() =>
    [
        new() { Name = "S", Color = "#EE5A6F" },
        new() { Name = "A", Color = "#E0815A" },
        new() { Name = "B", Color = "#E5C35C" },
        new() { Name = "C", Color = "#6FCB74" },
        new() { Name = "D", Color = "#6FA8F5" },
    ];
}

/// <summary>
/// One answer in the counter plan: "when they play <see cref="EnemyId"/> in <see cref="Role"/>, I play
/// <see cref="ChampionId"/>". An enemy's answers are ordered by <see cref="SortOrder"/> (first = the pick you want most).
/// Separate from matchup notes. One per role, enemy and champion.
/// </summary>
public sealed class CounterAnswer
{
    public int Id { get; set; }
    /// <summary>The same item on every synced device (random; see Core/Sync). Never copied to a new item.</summary>
    public string SyncId { get; set; } = SyncIds.New();
    public Position Role { get; set; }
    public string EnemyId { get; set; } = "";
    public string ChampionId { get; set; } = "";
    public string Note { get; set; } = "";
    public int SortOrder { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>One row of a tier list.</summary>
public sealed class TierData
{
    public string Name { get; set; } = "";
    /// <summary>Label colour (#RRGGBB).</summary>
    public string Color { get; set; } = "#8C99AD";
    /// <summary>Data Dragon champion ids, in order.</summary>
    public List<string> Champions { get; set; } = [];

    public TierData Clone() => new() { Name = Name, Color = Color, Champions = [.. Champions] };
}

public sealed class Preference
{
    public string Key { get; set; } = "";
    public string ValueJson { get; set; } = "";
}
