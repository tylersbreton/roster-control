using RosterControl.Core.GameData;

namespace RosterControl.Core.Abstractions;

/// <summary>Downloads public images once and serves them from the local disk cache afterwards.</summary>
public interface IAssetCache
{
    string? TryGetCachedPath(string url);
    Task<string?> GetAsync(string url, CancellationToken cancellationToken);
    /// <summary>Deletes cached images of patches not listed. Returns the number of patches removed.</summary>
    int PruneVersions(IReadOnlyCollection<string> keep);
}

public enum GameDataSource
{
    /// <summary>Freshly checked against Data Dragon.</summary>
    Online,
    /// <summary>Loaded from the local cache because the network was unavailable.</summary>
    Cache,
    /// <summary>Loaded from the cache for a fast start; the patch list is checked online in the background.</summary>
    StartupCache,
}

public sealed record GameDataStatus(string Version, GameDataSource Source, DateTimeOffset LoadedAt, IReadOnlyList<string> Warnings);

/// <summary>
/// Daily OP.GG win rates and counter matchups, published nightly to the project's Cloudflare Worker. Each day is
/// downloaded once and kept on disk; only days that are missing (up to the last 30) or were re-collected are fetched.
/// </summary>
public interface IMetaStatsService
{
    /// <summary>False when the build has no stats address (the Meta tab then says so).</summary>
    bool IsConfigured { get; }

    /// <param name="forceRefresh">Check for new days now instead of at most once an hour.</param>
    Task<MetaHistory> GetHistoryAsync(bool forceRefresh, CancellationToken cancellationToken);

    /// <summary>
    /// The newest day (the last of <see cref="GetHistoryAsync"/>'s days), or null when there is none. Pages that only show
    /// today's numbers use this, so they don't wait for every saved day to be read.
    /// </summary>
    async Task<MetaDay?> GetNewestDayAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        var history = await GetHistoryAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
        return history.Days.Count > 0 ? history.Days[^1] : null;
    }

    /// <summary>Deletes every saved day, so the next request downloads them again (Meta tab → Re-download, Settings).</summary>
    Task ClearCacheAsync(CancellationToken cancellationToken);

    /// <summary>The folder the days are saved in (for Settings' cache size).</summary>
    string CacheFolder { get; }
}

/// <summary>Reference data (champions, items, runes, spells) for the newest available Data Dragon version.</summary>
public interface IGameDataService
{
    GameDataSnapshot? Current { get; }
    GameDataStatus? Status { get; }
    /// <summary>When the patch list was last fetched from Data Dragon successfully.</summary>
    DateTimeOffset? LastPatchCheck { get; }

    /// <summary>Loads the newest fully cached patch without network access (fast start). Null when nothing is cached.</summary>
    Task<GameDataSnapshot?> LoadCachedAsync(IProgress<string>? progress, CancellationToken cancellationToken);
    /// <summary>
    /// Loads the newest patch (checking the patch list online). <paramref name="forceRefresh"/> also re-downloads the
    /// non-versioned documents (stat shards, champion positions) instead of using their cached copies.
    /// </summary>
    Task<GameDataSnapshot> LoadAsync(bool forceRefresh, IProgress<string>? progress, CancellationToken cancellationToken);
    Task<ChampionAbilities?> GetAbilitiesAsync(string championId, CancellationToken cancellationToken);

    /// <summary>Damage, ratios and other ability numbers from the game files (Community Dragon). Null if unavailable.</summary>
    Task<AbilityNumbers?> GetAbilityNumbersAsync(string championId, CancellationToken cancellationToken);

    /// <summary>Formulas of runes such as Electrocute or Grasp (game files, Community Dragon). Null if unavailable.</summary>
    Task<RuneNumbers?> GetRuneNumbersAsync(CancellationToken cancellationToken);

    /// <summary>Checks Data Dragon for a patch newer than <see cref="Current"/>. Returns it, or null (also when offline).</summary>
    Task<string?> CheckForNewPatchAsync(CancellationToken cancellationToken);

    /// <summary>Item data of another patch (to show what changed since a build was saved). Null if unavailable.</summary>
    Task<IReadOnlyDictionary<string, ItemInfo>?> GetItemsForVersionAsync(string version, CancellationToken cancellationToken);
}

/// <summary>
/// Share codes' server (the project's Cloudflare Worker): keeps an encrypted share 30 minutes, until it's claimed once.
/// Only ids (hashes of codes) and encrypted data pass through here; see <see cref="Rules.ShareCode"/>.
/// </summary>
public interface IShareCodeService
{
    /// <summary>Uploads a share; returns when it expires. Throws <see cref="ShareCodeException"/> (e.g. the id is taken).</summary>
    Task<DateTimeOffset> UploadAsync(string id, string data, CancellationToken cancellationToken = default);

    /// <summary>Claims a share, which deletes it. Throws <see cref="ShareCodeException"/> when it's expired, used or unknown.</summary>
    Task<string> ClaimAsync(string id, CancellationToken cancellationToken = default);
}

/// <summary>
/// The sync server (cloud/src/sync.js): one encrypted copy per sync space, replaced whole, with a version so two
/// devices can't overwrite each other's changes unseen. Every call throws <see cref="SyncServerException"/> on failure.
/// </summary>
public interface ISyncServer
{
    /// <summary>The space's copy, or null when there's none (yet, or anymore); <see cref="SyncDownload.Unchanged"/> when it's still <paramref name="knownVersion"/>.</summary>
    Task<SyncDownload?> GetAsync(string spaceId, string token, long knownVersion, CancellationToken cancellationToken = default);

    /// <summary>Replaces the copy if it's still <paramref name="expectedVersion"/> (0 = there's none yet); returns the new version. A newer copy throws with <see cref="SyncFailure.Conflict"/>.</summary>
    /// <param name="lockAfter">The space's last put: later puts and deletes are refused (a device was removed and the others moved).</param>
    Task<long> PutAsync(string spaceId, string token, long expectedVersion, string data, CancellationToken cancellationToken = default, bool lockAfter = false);

    /// <summary>Deletes the copy (every device stops syncing). Already gone counts as done.</summary>
    Task DeleteAsync(string spaceId, string token, CancellationToken cancellationToken = default);
}

/// <param name="Version">The copy's version.</param>
/// <param name="Data">The sealed state (base64); null when <see cref="Unchanged"/>.</param>
public sealed record SyncDownload(long Version, string? Data)
{
    public bool Unchanged => Data is null;
}

public enum SyncFailure { Network, Conflict, Unauthorized, TooLarge, TooMany, Server }

public sealed class SyncServerException(SyncFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public SyncFailure Failure { get; } = failure;
}

/// <summary>A share code request failed; the message is for the user.</summary>
public sealed class ShareCodeException(string message, bool idTaken = false, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Another share has this id (a new code fixes it).</summary>
    public bool IdTaken { get; } = idTaken;
}

/// <summary>A report from the app's feedback form. <paramref name="Kind"/> is "bug", "idea" or "other".</summary>
public sealed record FeedbackReport(string Kind, string Title, string Body, string? Email, IReadOnlyDictionary<string, string> Diagnostics, string? Log);

/// <summary>The GitHub issue a report became.</summary>
/// <param name="Token">Lets this device follow the issue (Worker 1.18+); null from an older Worker.</param>
public sealed record FeedbackReceipt(int Issue, string Url, string? Token = null);

/// <summary>An issue this device sent and can follow, with the token the Worker gave it.</summary>
public sealed record FeedbackFollow(int Issue, string Token);

/// <summary>A reply the developer wrote on the issue (other people's comments aren't passed on).</summary>
public sealed record FeedbackComment(long Id, string Body, DateTimeOffset At);

/// <summary>Where an issue stands.</summary>
/// <param name="Reason">"completed" or "not_planned" when closed.</param>
/// <param name="FixedIn">The release that fixed it ("1.18.0"), from the label the release workflow adds.</param>
public sealed record FeedbackStatus(int Issue, string Url, bool IsClosed, string? Reason, string? FixedIn, IReadOnlyList<FeedbackComment> Comments);

/// <summary>Sends feedback to the project's Worker, which files it as a GitHub issue (cloud/src/feedback.js).</summary>
public interface IFeedbackService
{
    /// <summary>Throws <see cref="FeedbackException"/> with a message for the user when it can't be sent.</summary>
    Task<FeedbackReceipt> SendAsync(FeedbackReport report, CancellationToken cancellationToken = default);

    /// <summary>The state of issues this device sent, and the developer's replies (at most 20 at once). Issues the Worker
    /// doesn't know with that token are left out. Throws <see cref="FeedbackException"/> when it can't be reached.</summary>
    Task<IReadOnlyList<FeedbackStatus>> GetStatusAsync(IReadOnlyList<FeedbackFollow> issues, CancellationToken cancellationToken = default);
}

public sealed class FeedbackException(string message, Exception? inner = null) : Exception(message, inner);


/// <summary>
/// The player's own Riot match history (Settings → Riot account), through the project's Worker (cloud/src/riot.js): the
/// app holds no Riot key. Games are kept on the device once fetched and never asked for again.
/// </summary>
public interface IRiotService
{
    /// <summary>False when the build has no server address.</summary>
    bool IsConfigured { get; }

    /// <summary>Looks up a Riot ID on a platform ("na1"). Throws <see cref="RiotException"/> with a message for the user.</summary>
    Task<RiotAccount> FindAccountAsync(string name, string tag, string platform, CancellationToken cancellationToken = default);

    /// <summary>
    /// The account's games and profile: from the device when checked less than an hour ago (unless
    /// <paramref name="forceRefresh"/>), otherwise new games are listed and fetched. <paramref name="progress"/> reports
    /// the history as games arrive. Never throws for network trouble: <see cref="RiotHistory.Error"/> says what failed.
    /// </summary>
    Task<RiotHistory> GetHistoryAsync(RiotAccount account, bool forceRefresh, IProgress<RiotHistory>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// A game's timeline (when the game is opened, and in the background for the lane report): from the device if it
    /// was fetched before (in <paramref name="minVersion"/> or later), otherwise through the server (which keeps it too).
    /// Throws <see cref="RiotException"/> with a message for the user.
    /// </summary>
    Task<RiotTimeline> GetTimelineAsync(string platform, string matchId, CancellationToken cancellationToken, int minVersion = 0);

    /// <summary>
    /// Players' ranked entries now (an opened game's scoreboard and a player's quick details), by PUUID; an unranked
    /// player has none. Kept only in memory, for a few minutes. Players Riot was too busy for are left out. Throws
    /// <see cref="RiotException"/> with a message for the user.
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<RiotRank>>> GetRanksAsync(string platform, IReadOnlyCollection<string> puuids, CancellationToken cancellationToken = default);

    /// <summary>A game's timeline if it's on the device already (null otherwise); never asks the server.</summary>
    RiotTimeline? GetSavedTimeline(string matchId);

    /// <summary>Deletes the saved games and profile (Settings → Remove).</summary>
    Task ClearAsync(CancellationToken cancellationToken);

    /// <summary>The folder the games are saved in (for Settings' cache size).</summary>
    string CacheFolder { get; }
}

/// <summary>A Riot lookup failed; the message is for the user.</summary>
public sealed class RiotException(string message, bool notFound = false, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>No account has that Riot ID on that server.</summary>
    public bool NotFound { get; } = notFound;
}

/// <summary>
/// An error report, sent only when the user agrees (Settings → Error reports: ask each time, always, never). Already
/// scrubbed (<see cref="Rules.ErrorReports.Scrub"/>): no folders, emails or Riot IDs. <paramref name="Where"/> is the
/// part of the app that logged it ("DraftViewModel").
/// </summary>
public sealed record ErrorReport(string Type, string Message, string Stack, string Where);

/// <summary>Sends error reports to the project's Worker (<c>POST /v1/errors</c>, cloud/src/errors.js).</summary>
public interface IErrorReportService
{
    /// <summary>False when it couldn't be sent (no connection, limited); never throws.</summary>
    Task<bool> SendAsync(ErrorReport report, CancellationToken cancellationToken = default);
}

/// <summary>
/// A Discord card (an embed): Color is 0xRRGGBB; Thumbnail an https image (the champion's icon); Author the line above the
/// title (the Riot ID); Footer the small line under it.
/// </summary>
public sealed record DiscordEmbed(string Title, string Description, int Color, string? Thumbnail = null, string? Author = null, string? Footer = null,
    DateTimeOffset? Timestamp = null);

public enum DiscordPostResult
{
    Sent,
    /// <summary>Discord says the webhook doesn't exist (deleted, or the link was changed).</summary>
    Gone,
    /// <summary>Discord turned the post down (400): kept as an error, not tried again.</summary>
    Rejected,
    /// <summary>Discord asked to wait longer than the app does: tried again at the next refresh.</summary>
    RateLimited,
    /// <summary>Discord couldn't be reached: tried again at the next refresh.</summary>
    Offline,
}

/// <summary>
/// One Discord post: an embed (the text card), or a picture (a PNG, the game card image) with an optional line of text
/// under the name (Content, Discord markdown).
/// </summary>
public sealed record DiscordMessage(DiscordEmbed? Embed = null, byte[]? Image = null, string? Content = null);

/// <summary>Posts to a Discord channel's webhook, straight from the device (Discord game results).</summary>
public interface IDiscordWebhook
{
    Task<DiscordPostResult> PostAsync(string webhook, DiscordMessage message, CancellationToken cancellationToken = default);
}
