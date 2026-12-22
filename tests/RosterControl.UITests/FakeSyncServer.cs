using RosterControl.Core.Abstractions;

namespace RosterControl.UITests;

/// <summary>The sync server in memory, with the Worker's rules (cloud/src/sync.js): versions, the token, 0 = create.</summary>
public sealed class FakeSyncServer : ISyncServer
{
    public readonly Dictionary<string, (string Token, long Version, string Data)> Spaces = [];
    public int Puts { get; private set; }

    public Task<SyncDownload?> GetAsync(string spaceId, string token, long knownVersion, CancellationToken cancellationToken = default)
    {
        if (!Spaces.TryGetValue(spaceId, out var s)) return Task.FromResult<SyncDownload?>(null);
        if (s.Token != token) throw new SyncServerException(SyncFailure.Unauthorized, "This device can't open that sync.");
        return Task.FromResult<SyncDownload?>(new SyncDownload(s.Version, s.Version == knownVersion ? null : s.Data));
    }

    public Task<long> PutAsync(string spaceId, string token, long expectedVersion, string data, CancellationToken cancellationToken = default)
    {
        var exists = Spaces.TryGetValue(spaceId, out var s);
        if (exists && s.Token != token) throw new SyncServerException(SyncFailure.Unauthorized, "This device can't open that sync.");
        if ((exists ? s.Version : 0) != expectedVersion) throw new SyncServerException(SyncFailure.Conflict, "Another device synced first.");
        Puts++;
        Spaces[spaceId] = (token, expectedVersion + 1, data);
        return Task.FromResult(expectedVersion + 1);
    }

    public Task DeleteAsync(string spaceId, string token, CancellationToken cancellationToken = default)
    {
        Spaces.Remove(spaceId);
        return Task.CompletedTask;
    }
}
