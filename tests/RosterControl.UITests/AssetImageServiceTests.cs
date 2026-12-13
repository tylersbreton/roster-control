using RosterControl.Core.Abstractions;
using RosterControl.UI.Services;

namespace RosterControl.UITests;

/// <summary>
/// The image service's list of loads in progress. A load that finished before its entry was stored used to stay listed
/// forever: the UI tests then waited for it in every frame (one run hung for 20 minutes), and a failed image never
/// retried for the rest of the session.
/// </summary>
public sealed class AssetImageServiceTests
{
    /// <summary>Answers at once with no image, like an image that can't be downloaded; counts the requests.</summary>
    private sealed class NoImages : IAssetCache
    {
        public int Requests;
        public string? TryGetCachedPath(string url) => null;
        public Task<string?> GetAsync(string url, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult<string?>(null);
        }
        public int PruneVersions(IReadOnlyCollection<string> keep) => 0;
    }

    [Test]
    public async Task Finished_loads_never_stay_listed()
    {
        var images = new AssetImageService(new NoImages());
        // Many threads starting loads that finish as soon as they start (the old code left thousands listed).
        var workers = Enumerable.Range(0, Environment.ProcessorCount * 2).Select(t => Task.Run(() =>
            Enumerable.Range(0, 50_000).Select(i => (Task)images.GetAsync($"https://example.test/{t}/{i % 500}.png", 96, false)).ToList()));
        foreach (var loads in await Task.WhenAll(workers)) await Task.WhenAll(loads);
        Assert.That(images.LoadingCount, Is.Zero, string.Join(", ", images.LoadingKeys.Take(5)));
    }

    [Test]
    public async Task A_failed_image_is_tried_again()
    {
        var cache = new NoImages();
        var images = new AssetImageService(cache);
        Assert.That(await images.GetAsync("https://example.test/a.png", 96, false), Is.Null);
        Assert.That(await images.GetAsync("https://example.test/a.png", 96, false), Is.Null);
        Assert.That(cache.Requests, Is.EqualTo(2));
    }
}
