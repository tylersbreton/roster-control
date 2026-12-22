using System.Text.Json;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Sync;

namespace RosterControl.Data;

/// <summary>What a sync did.</summary>
/// <param name="Received">Items this device's data took from the other devices (pages showing them need a reload).</param>
/// <param name="Sent">Whether this device's changes went up.</param>
/// <param name="Stopped">The synced copy is gone (another device stopped syncing and deleted it): this device stopped too.</param>
public sealed record SyncOutcome(int Received, bool Sent, bool Stopped = false);

/// <summary>How a device that already has data joins.</summary>
public enum SyncJoin
{
    /// <summary>This device's data becomes the synced data (a new phone, say).</summary>
    Replace,
    /// <summary>Both are kept: this device's rosters, builds and the rest are added to the synced ones.</summary>
    Merge,
}

/// <summary>
/// Syncs this device's data (<see cref="RosterRepository"/>'s items) with the other devices through
/// <see cref="ISyncServer"/>: stamps local changes, downloads the synced copy, merges item by item
/// (<see cref="SyncMerge"/>), applies what came in, uploads what's new, and starts over when another device got there
/// first. Its own file (sync.json in the data folder) holds the secret, the last synced copy and this device's stamps.
/// One call at a time.
/// </summary>
public sealed class SyncEngine(RosterRepository repository, ISyncServer server, string file, Func<DateTimeOffset>? clock = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.UtcNow);
    private Saved? _saved;
    private bool _loaded;

    /// <summary>The largest sealed copy the server takes (cloud/src/sync.js).</summary>
    public const int MaxBytes = 1_500_000;

    private sealed class Saved
    {
        public string Secret { get; set; } = "";
        public long Version { get; set; }
        public SyncState State { get; set; } = new();
        public SyncState Remote { get; set; } = new();
        public DateTimeOffset? LastSync { get; set; }
    }

    /// <summary>Whether this device syncs.</summary>
    public bool IsOn => Load() is not null;

    /// <summary>When this device last synced (null: not yet, or off).</summary>
    public DateTimeOffset? LastSync => Load()?.LastSync;

    /// <summary>The secret another device needs to join (null when off).</summary>
    public string? Secret => Load()?.Secret;

    private Saved? Load()
    {
        if (_loaded) return _saved;
        _loaded = true;
        try
        {
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            var secret = root.GetProperty("secret").GetString();
            if (!SyncSpace.IsSecret(secret)) return null;
            _saved = new Saved
            {
                Secret = secret!,
                Version = root.TryGetProperty("version", out var v) ? v.GetInt64() : 0,
                State = root.TryGetProperty("state", out var s) ? SyncState.FromJson(s.GetRawText()) : new(),
                Remote = root.TryGetProperty("remote", out var r) ? SyncState.FromJson(r.GetRawText()) : new(),
                LastSync = root.TryGetProperty("lastSync", out var l) && l.ValueKind == JsonValueKind.String ? l.GetDateTimeOffset() : null,
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IOException)
        {
            _saved = null;
        }
        return _saved;
    }

    private void Save(Saved? saved)
    {
        _saved = saved;
        _loaded = true;
        if (saved is null)
        {
            if (File.Exists(file)) File.Delete(file);
            return;
        }
        var json = $"{{\"secret\":{JsonSerializer.Serialize(saved.Secret)},\"version\":{saved.Version},\"lastSync\":{JsonSerializer.Serialize(saved.LastSync)},\"state\":{saved.State.ToJson()},\"remote\":{saved.Remote.ToJson()}}}";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temp = file + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>Starts syncing with a new space (the first device): everything here goes up.</summary>
    public async Task<SyncOutcome> StartAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Save(new Saved { Secret = SyncSpace.New().Secret });
        }
        finally { _gate.Release(); }
        return await SyncAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Joins the devices that share <paramref name="secret"/>. Throws <see cref="SyncServerException"/> (Unauthorized when there's no such sync).</summary>
    public async Task<SyncOutcome> JoinAsync(string secret, SyncJoin how, CancellationToken ct = default)
    {
        var space = new SyncSpace(secret);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var download = await server.GetAsync(space.Id, space.Token, 0, ct).ConfigureAwait(false)
                ?? throw new SyncServerException(SyncFailure.Unauthorized, "That sync isn't on the server anymore.");
            var remote = space.Open(download.Data!);
            var mine = await repository.GetSyncItemsAsync(ct).ConfigureAwait(false);
            SyncState local;
            if (how == SyncJoin.Replace)
            {
                // Become the synced data: what's only here goes, without telling the others (they never had it).
                var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
                var theirs = remote.Live();
                foreach (var (key, json) in theirs) if (!mine.TryGetValue(key, out var m) || m != json) changes[key] = json;
                foreach (var key in mine.Keys) if (!theirs.ContainsKey(key)) changes[key] = null;
                await repository.ApplySyncAsync(changes, mine, ct).ConfigureAwait(false);
                local = remote;
            }
            else
            {
                // Keep both: what's here is stamped as old, so on anything both have (a champion's notes) theirs wins.
                local = new SyncState();
                foreach (var (key, json) in mine) local.Items[key] = new SyncStamp(json, 1);
            }
            Save(new Saved { Secret = secret, Version = 0, State = local, Remote = new SyncState() });
        }
        finally { _gate.Release(); }
        return await SyncAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Stops syncing on this device; <paramref name="deleteServerCopy"/> also deletes the synced copy (every device stops).</summary>
    public async Task StopAsync(bool deleteServerCopy, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (deleteServerCopy && Load() is { } saved)
            {
                var space = new SyncSpace(saved.Secret);
                await server.DeleteAsync(space.Id, space.Token, ct).ConfigureAwait(false);
            }
            Save(null);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Stamps changes made here since the last time (works offline; a sync does it too).</summary>
    public async Task StampAsync(CancellationToken ct = default)
    {
        if (!IsOn) return;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Load() is not { } saved) return;
            var next = saved.State.Restamp(await repository.GetSyncItemsAsync(ct).ConfigureAwait(false), _now(), RosterRepository.OwnsSyncKey);
            if (next.SameAs(saved.State)) return;
            saved.State = next;
            Save(saved);
        }
        finally { _gate.Release(); }
    }

    /// <summary>One sync. Throws <see cref="SyncServerException"/> (offline, too large…) and <see cref="SyncFormatException"/> (a newer app's data).</summary>
    public async Task<SyncOutcome> SyncAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Load() is not { } saved) return new SyncOutcome(0, false);
            var space = new SyncSpace(saved.Secret);
            var received = 0;
            for (var attempt = 0; ; attempt++)
            {
                var local = saved.State.Restamp(await repository.GetSyncItemsAsync(ct).ConfigureAwait(false), _now(), RosterRepository.OwnsSyncKey);
                var download = await server.GetAsync(space.Id, space.Token, saved.Version, ct).ConfigureAwait(false);
                if (download is null && saved.Version > 0)
                {
                    Save(null);
                    return new SyncOutcome(received, false, Stopped: true);
                }
                var remote = download is null ? new SyncState() : download.Unchanged ? saved.Remote : space.Open(download.Data!);
                var remoteVersion = download?.Version ?? 0;

                var merge = SyncMerge.Merge(local, remote);
                var incoming = merge.Changes.Where(c => RosterRepository.OwnsSyncKey(c.Key)).ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal);
                var applied = await repository.ApplySyncAsync(incoming, local.Live(), ct).ConfigureAwait(false);
                received += applied.Count;
                // Anything not applied (changed here meanwhile, or its group is gone) stays as this device has it.
                var next = merge.State;
                foreach (var key in incoming.Keys.Where(k => !applied.Contains(k)))
                    if (local.Items.TryGetValue(key, out var mine)) next.Items[key] = mine;
                    else next.Items.Remove(key);
                next = next.Restamp(await repository.GetSyncItemsAsync(ct).ConfigureAwait(false), _now(), RosterRepository.OwnsSyncKey);
                var upload = SyncMerge.Merge(next, remote).State;

                var sent = false;
                if (!upload.SameAs(remote) || download is null)
                {
                    var data = space.Seal(upload);
                    if (data.Length > MaxBytes) throw new SyncServerException(SyncFailure.TooLarge, "There's too much to sync.");
                    try
                    {
                        remoteVersion = await server.PutAsync(space.Id, space.Token, remoteVersion, data, ct).ConfigureAwait(false);
                        sent = true;
                    }
                    catch (SyncServerException ex) when (ex.Failure == SyncFailure.Conflict && attempt < 4)
                    {
                        // Another device synced in between: merge with theirs and try again.
                        saved.State = upload;
                        saved.Remote = remote;
                        saved.Version = download?.Version ?? 0;
                        Save(saved);
                        continue;
                    }
                }
                saved.State = upload;
                saved.Remote = upload;
                saved.Version = remoteVersion;
                saved.LastSync = _now();
                Save(saved);
                return new SyncOutcome(received, sent);
            }
        }
        finally { _gate.Release(); }
    }
}
