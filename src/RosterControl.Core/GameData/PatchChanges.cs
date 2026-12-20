namespace RosterControl.Core.GameData;

/// <summary>Whether a change helps the champion (more damage, a shorter cooldown), hurts it, or does both or neither.</summary>
public enum ChangeDirection
{
    Adjusted,
    Buff,
    Nerf,
}

/// <summary>
/// One number of a champion that changed in a patch, as the game files have it (not the patch notes' words).
/// </summary>
/// <param name="Slot">"P", "Q", "W", "E" or "R"; empty for a base stat.</param>
/// <param name="Kind">
/// <see cref="PatchChangeKinds.Stat"/> (<paramref name="Label"/> is a key of <see cref="PatchChangeKinds.StatKeys"/>),
/// <see cref="PatchChangeKinds.Cooldown"/>, <see cref="PatchChangeKinds.Cost"/>, or <see cref="PatchChangeKinds.Value"/>
/// (a number of the ability, labelled as the game files name it: "Total damage").
/// </param>
/// <param name="Before">The value's text before the patch ("40/65/90 (+50% AP)"); null when it's new.</param>
/// <param name="After">The value's text after the patch; null when it was removed.</param>
/// <param name="From">The numbers before (per rank for cooldowns and costs), for stats, cooldowns and costs.</param>
/// <param name="To">The numbers after.</param>
public sealed record PatchChangeLine(
    string Slot,
    string Kind,
    string Label,
    string? Before,
    string? After,
    IReadOnlyList<double>? From,
    IReadOnlyList<double>? To,
    ChangeDirection Direction);

/// <summary>A champion's changes in a patch, with an overall direction (Buff or Nerf only when every change agrees).</summary>
public sealed record ChampionPatchChange(string Champion, ChangeDirection Overall, IReadOnlyList<PatchChangeLine> Lines);

/// <summary>
/// Every champion whose numbers changed between <paramref name="Previous"/> and <paramref name="Patch"/> ("16.24"), and
/// the items, runes and summoner spells that changed (<paramref name="Others"/>, in the app's language, compared like the
/// next-patch preview; null when they aren't worked out or couldn't be fetched).
/// </summary>
public sealed record PatchChanges(string Patch, string Previous, DateTimeOffset WrittenAt, IReadOnlyList<ChampionPatchChange> Champions, NextPatch? Others = null)
{
    public ChampionPatchChange? For(string championId) =>
        Champions.FirstOrDefault(c => string.Equals(c.Champion, championId, StringComparison.OrdinalIgnoreCase));
}

public static class PatchChangeKinds
{
    public const string Stat = "stat";
    public const string Cooldown = "cooldown";
    public const string Cost = "cost";
    public const string Value = "value";

    /// <summary>Base stats compared between patches, in the order they're listed.</summary>
    public static readonly IReadOnlyList<string> StatKeys =
    [
        "health", "healthPerLevel", "healthRegen", "healthRegenPerLevel",
        "mana", "manaPerLevel", "manaRegen", "manaRegenPerLevel",
        "attackDamage", "attackDamagePerLevel", "attackSpeed", "attackSpeedPerLevel", "attackRange",
        "armor", "armorPerLevel", "magicResist", "magicResistPerLevel", "moveSpeed",
    ];
}

/// <summary>
/// The champion changes of a patch, worked out once by the project's Worker (from the game files of both patches) so the
/// app downloads one small file instead of every champion's files twice.
/// </summary>
public interface IPatchChangesService
{
    bool IsConfigured { get; }

    /// <summary>The changes of <paramref name="patch"/> ("16.24"); null when they aren't worked out yet or can't be fetched.</summary>
    Task<PatchChanges?> GetAsync(string patch, bool forceRefresh, CancellationToken cancellationToken);
}
