using RosterControl.Core.Model;

namespace RosterControl.Core.Abstractions;

/// <summary>
/// The build gallery (the Worker's cloud/src/gallery.js): builds people chose to publish, browsed by champion and role,
/// copied into your own builds. Anonymous unless a nickname was typed; no accounts: a published build belongs to the
/// device holding its key (<see cref="Build.GalleryKey"/>). Every call throws <see cref="GalleryException"/> on failure.
/// </summary>
public interface IBuildGallery
{
    /// <summary>A page of the gallery, most copied or newest first; hidden (taken down) builds aren't in it.</summary>
    Task<GalleryPage> ListAsync(GalleryQuery query, CancellationToken cancellationToken = default);

    /// <summary>Builds by id (your own published ones, to show their copies), hidden ones included and marked.</summary>
    Task<IReadOnlyList<GalleryBuild>> GetAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default);

    /// <summary>Publishes a build; returns its gallery id. <paramref name="key"/> is the device's secret for it.</summary>
    Task<string> PublishAsync(GalleryUpload upload, string key, CancellationToken cancellationToken = default);

    /// <summary>Replaces a published build with its current version (its copies stay).</summary>
    Task UpdateAsync(string id, string key, GalleryUpload upload, CancellationToken cancellationToken = default);

    /// <summary>Takes a published build down. Already gone counts as done.</summary>
    Task UnpublishAsync(string id, string key, CancellationToken cancellationToken = default);

    /// <summary>Counts a copy (once an hour from one place); returns the build's copies.</summary>
    Task<int> CopyAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Reports a build for the admin to review.</summary>
    Task ReportAsync(string id, GalleryReportReason reason, CancellationToken cancellationToken = default);
}

public enum GallerySort { Copies, Newest }

/// <summary>Why a build is reported: its name, description or nickname; spam; a build that doesn't work; something else.</summary>
public enum GalleryReportReason { Text, Spam, Broken, Other }

/// <param name="Champion">Data Dragon id, or null for every champion.</param>
/// <param name="Role">Builds for this role and for any role; null for all.</param>
/// <param name="Patches">"16.24"-style patches to include; null or empty for all.</param>
public sealed record GalleryQuery(string? Champion, Position? Role, IReadOnlyList<string>? Patches, GallerySort Sort, int Offset = 0);

public sealed record GalleryPage(IReadOnlyList<GalleryBuild> Builds, bool More);

/// <summary>What a build in the gallery holds: never its notes.</summary>
public sealed record GalleryBuildContent(RunePageData Runes, ItemSetData Items, List<string> SummonerSpells, string SkillOrder)
{
    public static GalleryBuildContent Of(Build build) => new(build.Runes.Clone(), build.Items.Clone(), [.. build.SummonerSpells], build.SkillOrder);
}

public sealed record GalleryUpload(string Champion, Position? Role, string Patch, string Name, string Description, string Nickname, GalleryBuildContent Build);

public sealed record GalleryBuild(
    string Id, string Champion, Position? Role, string Patch, string Name, string Description, string Nickname,
    GalleryBuildContent Build, int Copies, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, bool Hidden = false);

public enum GalleryFailure
{
    /// <summary>The gallery couldn't be reached.</summary>
    Network,
    /// <summary>The build isn't in the gallery anymore.</summary>
    NotFound,
    /// <summary>The key isn't this build's (another device published it).</summary>
    NotOwner,
    /// <summary>Too many requests from here for now.</summary>
    TooMany,
    /// <summary>The gallery turned the build down: <see cref="Exception.Message"/> says why (in English).</summary>
    Rejected,
}

public sealed class GalleryException(GalleryFailure failure, string message, Exception? inner = null) : Exception(message, inner)
{
    public GalleryFailure Failure { get; } = failure;
}

/// <summary>Gallery rules the app checks before sending (the Worker checks them again).</summary>
public static class GalleryRules
{
    public const int NameLength = 40;
    public const int DescriptionLength = 200;
    public const int NicknameLength = 24;

    /// <summary>"16.24" from a Data Dragon version ("16.24.1"); null when there's none.</summary>
    public static string? PatchOf(string? gameVersion) =>
        gameVersion?.Split('.') is [var major, var minor, ..] && int.TryParse(major, out _) && int.TryParse(minor, out _) ? $"{major}.{minor}" : null;

    /// <summary>A new secret for a published build (256 bits, URL-safe base64).</summary>
    public static string NewKey() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The patch and the two before it ("16.24" → 16.24, 16.23, 16.22); the year's first patches reach into the last year's.</summary>
    public static IReadOnlyList<string> RecentPatches(string patch)
    {
        if (patch.Split('.') is not [var a, var b] || !int.TryParse(a, out var major) || !int.TryParse(b, out var minor)) return [patch];
        var list = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            list.Add($"{major}.{minor}");
            if (--minor < 1) (major, minor) = (major - 1, 24);
        }
        return list;
    }

    /// <summary>A link in text the gallery would refuse (it takes no links).</summary>
    public static bool HasLink(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"(https?://|www\.|\b[a-z0-9-]+\.(com|net|org|gg|io|ly|me|tv|xyz|ru|cn)\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
