using System.Text.Json;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Sync;

namespace RosterControl.Data;

/// <summary>What a sync did.</summary>
/// <param name="Received">Items this device's data took from the other devices (pages showing them need a reload).</param>
/// <param name="Sent">Whether this device's changes went up.</param>
/// <param name="Stopped">The synced copy is gone (another device stopped syncing and deleted it): this device stopped too.</param>
/// <param name="Removed">Another device removed this one from the sync: it stopped, and its data stays.</param>
/// <param name="Joined">Devices that joined since the last sync (their names).</param>
public sealed record SyncOutcome(int Received, bool Sent, bool Stopped = false, bool Removed = false, IReadOnlyList<string>? Joined = null);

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
/// <para>
/// Each device lists itself in the synced data ("device:&lt;id&gt;", <see cref="SyncDeviceInfo"/>) with a public key.
/// Removing a device (<see cref="RemoveDeviceAsync"/>) moves the others to a new space with a new secret: the old space
/// keeps a locked note (<see cref="SyncMoved"/>) with the new secret encrypted for each device that stays, so they follow
/// on their next sync and the removed one stops.
/// </para>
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
        /// <summary>This device's id in the sync (16 hex characters) and its private key (<see cref="SyncDeviceKeys"/>).</summary>
        public string DeviceId { get; set; } = "";
        public string DeviceKey { get; set; } = "";
        /// <summary>When this device joined (Unix ms): the others say so once. Null for a device listed after it joined.</summary>
        public long? Joined { get; set; }
    }

    private static readonly long SeenEveryMs = (long)TimeSpan.FromHours(20).TotalMilliseconds;
    private static readonly long JoinedNewsMs = (long)TimeSpan.FromDays(2).TotalMilliseconds;

    /// <summary>What this device is ("Windows PC", "iPhone"…): its name in the list until renamed.</summary>
    public string DeviceKind { get; set; } = "Device";

    /// <summary>This device's id in the sync (null when off).</summary>
    public string? DeviceId => Load()?.DeviceId;

    /// <summary>The devices in the sync, this one first, then by when they joined.</summary>
    public IReadOnlyList<SyncDevice> Devices
    {
        get
        {
            if (Load() is not { } saved) return [];
            return saved.State.Live()
                .Where(kv => kv.Key.StartsWith(SyncDeviceInfo.Prefix, StringComparison.Ordinal))
                .Select(kv => (Id: kv.Key[SyncDeviceInfo.Prefix.Length..], Info: SyncDeviceInfo.FromJson(kv.Value)))
                .Where(d => d.Info is not null)
                .Select(d => new SyncDevice(d.Id, d.Info!.Name, d.Info.Kind, DateTimeOffset.FromUnixTimeMilliseconds(d.Info.Seen),
                    d.Info.Joined is { } j ? DateTimeOffset.FromUnixTimeMilliseconds(j) : null, d.Id == saved.DeviceId))
                .OrderByDescending(d => d.IsThis).ThenBy(d => d.Joined ?? DateTimeOffset.MinValue).ThenBy(d => d.Name, StringComparer.CurrentCulture)
                .ToList();
        }
    }

    private static void NewIdentity(Saved saved)
    {
        saved.DeviceId = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
        saved.DeviceKey = SyncDeviceKeys.New().Private;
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
                DeviceId = root.TryGetProperty("device", out var d) ? d.GetString() ?? "" : "",
                DeviceKey = root.TryGetProperty("deviceKey", out var k) ? k.GetString() ?? "" : "",
                Joined = root.TryGetProperty("joined", out var jn) && jn.ValueKind == JsonValueKind.Number ? jn.GetInt64() : null,
            };
            // Synced before devices were listed: this device gets its id and key now.
            if (_saved.DeviceId.Length != 16 || _saved.DeviceKey.Length == 0)
            {
                NewIdentity(_saved);
                Save(_saved);
            }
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
        var json = $"{{\"secret\":{JsonSerializer.Serialize(saved.Secret)},\"version\":{saved.Version},\"lastSync\":{JsonSerializer.Serialize(saved.LastSync)}," +
                   $"\"device\":{JsonSerializer.Serialize(saved.DeviceId)},\"deviceKey\":{JsonSerializer.Serialize(saved.DeviceKey)},\"joined\":{JsonSerializer.Serialize(saved.Joined)}," +
                   $"\"state\":{saved.State.ToJson()},\"remote\":{saved.Remote.ToJson()}}}";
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
            var saved = new Saved { Secret = SyncSpace.New().Secret, Joined = _now().ToUnixTimeMilliseconds() };
            NewIdentity(saved);
            Save(saved);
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
            if (remote.Live().ContainsKey(SyncMoved.Key))
                throw new SyncServerException(SyncFailure.Unauthorized, "That code is for a sync that moved. Ask the other device for a new code.");
            // Merging: a roster here with the same name as a synced one (a new phone's first roster) becomes that one.
            if (how == SyncJoin.Merge) await repository.AdoptSyncIdsAsync(remote.Live(), ct).ConfigureAwait(false);
            var mine = await repository.GetSyncItemsAsync(ct).ConfigureAwait(false);
            SyncState local;
            if (how == SyncJoin.Replace)
            {
                // Become the synced data: what's only here goes, without telling the others (they never had it).
                var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
                var theirs = remote.Live().Where(kv => RosterRepository.OwnsSyncKey(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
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
            var saved = new Saved { Secret = secret, Version = 0, State = local, Remote = new SyncState(), Joined = _now().ToUnixTimeMilliseconds() };
            NewIdentity(saved);
            Save(saved);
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
                // Follow a move first (a device was removed meanwhile), so the copy deleted is the one in use.
                try
                {
                    await SyncCoreAsync(saved, ct).ConfigureAwait(false);
                }
                catch (SyncServerException)
                {
                }
                if (Load() is { } current)
                {
                    var space = new SyncSpace(current.Secret);
                    await server.DeleteAsync(space.Id, space.Token, ct).ConfigureAwait(false);
                }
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
            return await SyncCoreAsync(saved, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<SyncOutcome> SyncCoreAsync(Saved saved, CancellationToken ct)
    {
        {
            var space = new SyncSpace(saved.Secret);
            var received = 0;
            var moves = 0;
            var firstSync = saved.Version == 0;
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

                // A device was removed and the others moved to a new space: follow, or stop if this is the one removed.
                if (SyncMoved.FromJson(remote.Live().GetValueOrDefault(SyncMoved.Key)) is { } moved)
                {
                    if (moves++ < 3 && moved.Keys.TryGetValue(saved.DeviceId, out var wrapped) && SyncDeviceKeys.Unwrap(wrapped, saved.DeviceKey) is { } movedTo && movedTo != saved.Secret)
                    {
                        saved.Secret = movedTo;
                        saved.Version = 0;
                        saved.Remote = new SyncState();
                        Save(saved);
                        space = new SyncSpace(movedTo);
                        attempt--;
                        continue;
                    }
                    Save(null);
                    return new SyncOutcome(received, false, Stopped: true, Removed: true);
                }

                local = WithThisDevice(saved, local, remote);
                var merge = SyncMerge.Merge(local, remote);
                var nowMs = _now().ToUnixTimeMilliseconds();
                List<string> joined = firstSync ? [] : merge.Changes
                    .Where(c => c.Key.StartsWith(SyncDeviceInfo.Prefix, StringComparison.Ordinal) && c.Value is not null && !local.Items.ContainsKey(c.Key))
                    .Select(c => SyncDeviceInfo.FromJson(c.Value))
                    .Where(d => d?.Joined is { } j && nowMs - j < JoinedNewsMs)
                    .Select(d => d!.Name).ToList();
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
                return new SyncOutcome(received, sent, Joined: joined.Count > 0 ? joined : null);
            }
        }
    }

    /// <summary>This device's item: added, or updated when its kind or key changed or it last said it synced 20 hours ago.</summary>
    private SyncState WithThisDevice(Saved saved, SyncState local, SyncState remote)
    {
        var key = SyncDeviceInfo.Prefix + saved.DeviceId;
        local.Items.TryGetValue(key, out var mine);
        remote.Items.TryGetValue(key, out var theirs);
        var current = mine is null ? theirs : theirs is null ? mine : SyncMerge.Newer(mine, theirs);
        var info = SyncDeviceInfo.FromJson(current?.Json);
        var now = _now().ToUnixTimeMilliseconds();
        var next = new SyncDeviceInfo(info?.Name ?? DeviceKind, DeviceKind, SyncDeviceKeys.PublicOf(saved.DeviceKey), info?.Joined ?? saved.Joined,
            info is not null && now - info.Seen < SeenEveryMs ? info.Seen : now);
        var json = next.ToJson();
        if (current?.Json == json)
        {
            if (mine is null && theirs is not null) local.Items[key] = theirs;
            return local;
        }
        local.Items[key] = new SyncStamp(json, now);
        return local;
    }

    /// <summary>Renames a device in the list (any device's, for every device).</summary>
    public async Task<SyncOutcome> RenameDeviceAsync(string deviceId, string name, CancellationToken ct = default)
    {
        name = name.Trim();
        if (name.Length == 0) return new SyncOutcome(0, false);
        if (name.Length > 40) name = name[..40];
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Load() is not { } saved) return new SyncOutcome(0, false);
            var key = SyncDeviceInfo.Prefix + deviceId;
            if (!saved.State.Items.TryGetValue(key, out var stamp) || SyncDeviceInfo.FromJson(stamp.Json) is not { } info) return new SyncOutcome(0, false);
            // A copy: after a sync State and Remote are the same object, and the change must show against Remote.
            saved.State = SyncState.FromJson(saved.State.ToJson());
            saved.State.Items[key] = new SyncStamp((info with { Name = name }).ToJson(), Math.Max(_now().ToUnixTimeMilliseconds(), stamp.At + 1));
            Save(saved);
            return await SyncCoreAsync(saved, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Removes another device: the devices that stay move to a new space with a new secret (each gets it encrypted with
    /// its own key, through a locked note in the old space), so the removed device can't read or change what's synced
    /// from now on. It stops syncing on its next try and keeps its data.
    /// </summary>
    public async Task RemoveDeviceAsync(string deviceId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Load() is not { } saved || deviceId == saved.DeviceId) return;
            var outcome = await SyncCoreAsync(saved, ct).ConfigureAwait(false);
            if (outcome.Stopped || Load() is not { } current) return;
            saved = current;
            var old = new SyncSpace(saved.Secret);
            var next = SyncSpace.New();
            long nextVersion = 0;
            for (var attempt = 0; ; attempt++)
            {
                var now = Math.Max(_now().ToUnixTimeMilliseconds(), saved.State.Items.Values.Select(s => s.At).DefaultIfEmpty(0).Max() + 1);
                var state = SyncState.FromJson(saved.State.ToJson());
                state.Items[SyncDeviceInfo.Prefix + deviceId] = new SyncStamp(null, now);
                var keys = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (key, json) in state.Live())
                    if (key.StartsWith(SyncDeviceInfo.Prefix, StringComparison.Ordinal) && SyncDeviceInfo.FromJson(json) is { } info)
                        try
                        {
                            keys[key[SyncDeviceInfo.Prefix.Length..]] = SyncDeviceKeys.Wrap(next.Secret, info.Key);
                        }
                        catch (System.Security.Cryptography.CryptographicException)
                        {
                            // A key that can't be read: that device joins again with a code.
                        }
                var data = next.Seal(state);
                if (data.Length > MaxBytes) throw new SyncServerException(SyncFailure.TooLarge, "There's too much to sync.");
                nextVersion = await server.PutAsync(next.Id, next.Token, nextVersion, data, ct).ConfigureAwait(false);
                var note = new SyncState();
                note.Items[SyncMoved.Key] = new SyncStamp(new SyncMoved(keys, now).ToJson(), now);
                try
                {
                    await server.PutAsync(old.Id, old.Token, saved.Version, old.Seal(note), ct, lockAfter: true).ConfigureAwait(false);
                }
                catch (SyncServerException ex) when (ex.Failure == SyncFailure.Conflict && attempt < 4)
                {
                    // Another device synced in between: take its changes, then move again.
                    var again = await SyncCoreAsync(saved, ct).ConfigureAwait(false);
                    if (again.Stopped || Load() is not { } latest || latest.Secret != old.Secret) return;
                    saved = latest;
                    continue;
                }
                saved.Secret = next.Secret;
                saved.Version = nextVersion;
                saved.State = state;
                saved.Remote = state;
                saved.LastSync = _now();
                Save(saved);
                return;
            }
        }
        finally { _gate.Release(); }
    }
}
