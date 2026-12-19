namespace RosterControl.Core.GameData;

/// <summary>What a test-server change is about.</summary>
public enum NextKind { Champion, Item, Rune, Spell }

/// <summary>Whether the thing is new on the test server, gone from it, or changed.</summary>
public enum NextStatus { Changed, New, Removed }

/// <summary>
/// One changed number on the test server, with its history there: when it last changed and what it was before (Riot
/// changes numbers again during a test cycle). A <paramref name="Reverted"/> line is back to the live value.
/// </summary>
/// <param name="Updated">When the job first saw this value; null on the first preview of a patch.</param>
/// <param name="Was">The test server's previous value (text), when it changed since an earlier test build.</param>
/// <param name="WasTo">The previous numbers, for stats, cooldowns and gold.</param>
public sealed record NextLine(PatchChangeLine Line, DateTimeOffset? Updated = null, string? Was = null, IReadOnlyList<double>? WasTo = null, bool Reverted = false)
{
    /// <summary>Lines are matched across test builds by where they are and what they are.</summary>
    public string Key => $"{Line.Slot}|{Line.Kind}|{Line.Label}";
}

/// <summary>An item's, rune's or summoner spell's text, live and on the test server, in one language.</summary>
/// <param name="Before">The live text; null for something new.</param>
/// <param name="After">The test server's text; null for something removed.</param>
/// <param name="Was">The test server's previous text, when it changed since an earlier test build.</param>
public sealed record NextText(string? Before, string? After, DateTimeOffset? Updated = null, string? Was = null)
{
    public bool Changed => Before != After;
}

/// <summary>A champion, item, rune or summoner spell that the test server changes.</summary>
/// <param name="Id">Champion alias ("MonkeyKing"), item id ("3031"), rune id ("8112") or Data Dragon spell id ("SummonerFlash").</param>
/// <param name="Name">In the preview's language (champion names are looked up in the app's game data).</param>
/// <param name="Icon">An image URL (Community Dragon); null for champions, which the app has.</param>
public sealed record NextEntry(NextKind Kind, string Id, string Name, string? Icon, NextStatus Status, ChangeDirection Overall,
    IReadOnlyList<NextLine> Lines, NextText? Text = null);

/// <summary>
/// The test server (PBE) against live: every champion, item, rune and summoner spell whose numbers or text differ.
/// Worked out by tools/next-patch.cs every few hours; one copy per language.
/// </summary>
/// <param name="Patch">The test server's patch ("17.1").</param>
/// <param name="Live">The live patch it's compared with ("16.24").</param>
/// <param name="Build">The test server's game build ("17.1.8493427+…").</param>
/// <param name="ChangedAt">When the preview's content last changed (a test build that changed nothing keeps it).</param>
public sealed record NextPatch(string Patch, string Live, string Build, string LiveBuild, DateTimeOffset WrittenAt, DateTimeOffset ChangedAt,
    IReadOnlyList<NextEntry> Entries)
{
    public IEnumerable<NextEntry> Of(NextKind kind) => Entries.Where(e => e.Kind == kind);

    public NextEntry? Find(NextKind kind, string id) => Entries.FirstOrDefault(e => e.Kind == kind && string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Kinds of <see cref="PatchChangeLine"/> that only the next-patch preview has.</summary>
public static class NextLineKinds
{
    /// <summary>An item stat; the label is the stat's English name ("Attack Damage"), Before/After its text ("25%").</summary>
    public const string ItemStat = "itemStat";

    /// <summary>An item's total gold (lower is better).</summary>
    public const string Gold = "gold";
}

/// <summary>The app's access to the next-patch preview (the Worker's GET /v1/next-patch).</summary>
public interface INextPatchService
{
    bool IsConfigured { get; }

    /// <summary>The preview in the game data's language; null when there's none (or it can't be fetched and none is saved).</summary>
    Task<NextPatch?> GetAsync(bool forceRefresh, CancellationToken cancellationToken);
}
