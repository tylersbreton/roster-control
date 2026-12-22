using System.Text.Json;
using System.Text.Json.Serialization;

namespace RosterControl.Core.Sync;

/// <summary>
/// What a device knows about the synced data, item by item: each item's content (JSON, null once deleted) and when it
/// last changed. Devices merge their states by keeping, for every item, the newest change (deletions included), so
/// edits to different items on two devices both survive; only the same item changed on both keeps the newer edit.
/// The same shape is kept on the device (its own changes, stamped as they're saved) and on the server (encrypted).
/// </summary>
public sealed class SyncState
{
    public const int CurrentFormat = 1;

    /// <summary>How long a deletion is remembered, so a device that syncs late still deletes the item.</summary>
    public static readonly TimeSpan TombstoneLifetime = TimeSpan.FromDays(180);

    [JsonPropertyName("f")] public int Format { get; set; } = CurrentFormat;

    /// <summary>Key ("kind:id") → stamp.</summary>
    [JsonPropertyName("i")] public Dictionary<string, SyncStamp> Items { get; set; } = new(StringComparer.Ordinal);

    public static SyncState Empty => new();

    /// <summary>The items that exist (not deleted): key → JSON.</summary>
    public IReadOnlyDictionary<string, string> Live() =>
        Items.Where(i => i.Value.Json is not null).ToDictionary(i => i.Key, i => i.Value.Json!, StringComparer.Ordinal);

    /// <summary>
    /// This state brought up to <paramref name="current"/> (the device's data now, key → JSON): an item that's new or
    /// changed is stamped <paramref name="now"/>; one that's gone becomes a deletion stamped <paramref name="now"/>;
    /// deletions older than <see cref="TombstoneLifetime"/> are dropped. Items <paramref name="owns"/> says no to (kinds a
    /// newer version of the app syncs) are carried over as they are.
    /// </summary>
    public SyncState Restamp(IReadOnlyDictionary<string, string> current, DateTimeOffset now, Func<string, bool>? owns = null)
    {
        var at = now.ToUnixTimeMilliseconds();
        var oldest = (now - TombstoneLifetime).ToUnixTimeMilliseconds();
        var next = new SyncState();
        foreach (var (key, json) in current)
            next.Items[key] = Items.TryGetValue(key, out var was) && was.Json == json ? was : new SyncStamp(json, at);
        foreach (var (key, was) in Items)
        {
            if (current.ContainsKey(key)) continue;
            if (owns is not null && !owns(key)) next.Items[key] = was;
            else if (was.Json is not null) next.Items[key] = new SyncStamp(null, at);
            else if (was.At >= oldest) next.Items[key] = was;
        }
        return next;
    }

    /// <summary>Whether two states hold the same items, contents and stamps.</summary>
    public bool SameAs(SyncState other) =>
        Items.Count == other.Items.Count && Items.All(i => other.Items.TryGetValue(i.Key, out var o) && o == i.Value);

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Reads a state; a newer format than this app knows throws <see cref="SyncFormatException"/>.</summary>
    public static SyncState FromJson(string json)
    {
        var state = JsonSerializer.Deserialize<SyncState>(json, Options) ?? new SyncState();
        if (state.Format > CurrentFormat) throw new SyncFormatException(state.Format);
        state.Items = new Dictionary<string, SyncStamp>(state.Items, StringComparer.Ordinal);
        return state;
    }

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.Never };
}

/// <summary>An item's content (JSON; null = deleted) and when it was last changed (ms since 1970, the changing device's clock).</summary>
public sealed record SyncStamp([property: JsonPropertyName("j")] string? Json, [property: JsonPropertyName("t")] long At);

/// <summary>The synced data was written by a newer version of the app.</summary>
public sealed class SyncFormatException(int format) : Exception($"The synced data is format {format}; this version of Roster Control reads up to {SyncState.CurrentFormat}.")
{
    public int Format { get; } = format;
}

/// <summary>The result of merging this device's state with the synced one.</summary>
/// <param name="State">The merged state: what both should hold now.</param>
/// <param name="Changes">What this device's data needs: key → new JSON (null = delete). Empty when nothing came in.</param>
/// <param name="Upload">Whether the merged state differs from the synced one (this device has something to send).</param>
public sealed record SyncMergeResult(SyncState State, IReadOnlyDictionary<string, string?> Changes, bool Upload);

public static class SyncMerge
{
    /// <summary>
    /// Merges <paramref name="local"/> (this device, freshly restamped) with <paramref name="remote"/> (the synced copy):
    /// every item keeps its newest stamp; on the same time the larger content wins, so every device picks the same.
    /// </summary>
    public static SyncMergeResult Merge(SyncState local, SyncState remote)
    {
        var merged = new SyncState();
        foreach (var key in local.Items.Keys.Union(remote.Items.Keys, StringComparer.Ordinal))
        {
            local.Items.TryGetValue(key, out var l);
            remote.Items.TryGetValue(key, out var r);
            merged.Items[key] = (l, r) switch
            {
                (null, _) => r!,
                (_, null) => l,
                _ => Newer(l, r),
            };
        }
        var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, stamp) in merged.Items)
        {
            var had = local.Items.TryGetValue(key, out var l) ? l.Json : null;
            if (had != stamp.Json) changes[key] = stamp.Json;
        }
        return new SyncMergeResult(merged, changes, !merged.SameAs(remote));
    }

    /// <summary>The newer of two stamps; on a tie the one with the larger content (a deletion is the smallest).</summary>
    public static SyncStamp Newer(SyncStamp a, SyncStamp b) =>
        a.At != b.At ? (a.At > b.At ? a : b) : string.CompareOrdinal(a.Json ?? "", b.Json ?? "") >= 0 ? a : b;
}
