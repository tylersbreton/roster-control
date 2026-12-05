using RosterControl.Core.Abstractions;

namespace RosterControl.UITests;

/// <summary>The share server in memory, with the Worker's rules: 30 minutes, single use, an id can't be reused.</summary>
public sealed class FakeShareCodes : IShareCodeService
{
    private readonly Dictionary<string, (string Data, DateTimeOffset ExpiresAt)> _shares = [];

    /// <summary>The server's clock: the real time (fixed once, codes made late in a long test run would look old).</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    private DateTimeOffset Now => Clock();
    public int Uploads { get; private set; }
    public IReadOnlyDictionary<string, (string Data, DateTimeOffset ExpiresAt)> Shares => _shares;

    public Task<DateTimeOffset> UploadAsync(string id, string data, CancellationToken cancellationToken = default)
    {
        if (_shares.TryGetValue(id, out var existing) && existing.ExpiresAt > Now) throw new ShareCodeException("That code is in use.", idTaken: true);
        Uploads++;
        var expires = Now.AddMinutes(30);
        _shares[id] = (data, expires);
        return Task.FromResult(expires);
    }

    public Task<string> ClaimAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!_shares.Remove(id, out var share) || share.ExpiresAt <= Now)
            throw new ShareCodeException("That code has expired or was already used. Codes work once, for 30 minutes: ask for a new one.");
        return Task.FromResult(share.Data);
    }
}
