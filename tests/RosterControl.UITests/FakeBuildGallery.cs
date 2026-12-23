using RosterControl.Core.Abstractions;
using RosterControl.Core.Model;

namespace RosterControl.UITests;

/// <summary>The build gallery in memory, with the Worker's rules: owner keys, hidden builds, copies, reports.</summary>
public sealed class FakeBuildGallery : IBuildGallery
{
    private readonly List<(GalleryBuild Build, string Key)> _builds = [];
    private int _next;

    public FakeBuildGallery() => Seed("16.24");

    public IReadOnlyList<GalleryBuild> Builds => _builds.Select(b => b.Build).ToList();
    public List<(string Id, GalleryReportReason Reason)> Reports { get; } = [];
    /// <summary>Set to make every call fail as if offline.</summary>
    public bool Offline { get; set; }

    /// <summary>Back to the sample builds (a test that published or copied leaves the next one a fresh gallery).</summary>
    /// <param name="patch">The game data's patch: the samples are on it and the one before.</param>
    public void Seed(string patch)
    {
        var before = GalleryRules.RecentPatches(patch)[1];
        _builds.Clear();
        Reports.Clear();
        Offline = false;
        var now = DateTimeOffset.UtcNow;
        Add(Sample("Ahri", Position.Middle, patch, "Electrocute roams", "Shove, roam at 6, look for charm picks on the side lanes.", "", 128, now.AddDays(-3),
            [8112, 8139, 8138, 8135], 8100, 8200, [8226, 8210], ["1056", "2003"], ["6655", "3020", "4645", "3089"], "QWEQQRQWQWRWWEEREE"), "other-device-key-1");
        Add(Sample("Ahri", Position.Middle, before, "First Strike poke", "", "QuietMid", 41, now.AddDays(-9),
            [8369, 8304, 8345, 8347], 8300, 8000, [9111, 8014], ["1056"], ["3165", "3020", "4645"], "QEWQQRQEQERWWEEREE"), "other-device-key-2");
        Add(Sample("Zed", Position.Middle, patch, "Lethality one-shot", "Take Ignite into squishy mids.", "shadowstep", 77, now.AddDays(-1),
            [8112, 8143, 8138, 8135], 8100, 8000, [9111, 8014], ["1055"], ["6692", "3158", "6694"], "QWEQQRQEQERWWEEREE"), "other-device-key-3");
    }

    private void Add(GalleryBuild build, string key) => _builds.Add((build, key));

    private static GalleryBuild Sample(string champion, Position role, string patch, string name, string description, string nickname, int copies, DateTimeOffset at,
        int[] primary, int primaryStyle, int subStyle, int[] sub, string[] start, string[] core, string skills) =>
        new($"sample{champion.ToLowerInvariant()[..2]}{copies:000}".PadRight(10, 'a')[..10], champion, role, patch, name, description, nickname,
            new GalleryBuildContent(
                new RunePageData { PrimaryStyleId = primaryStyle, SubStyleId = subStyle, PrimaryPerks = [.. primary], SubPerks = [.. sub], Shards = [5008, 5008, 5001] },
                new ItemSetData { Blocks = [new ItemBlockData { Name = "Starting Items", Items = [.. start] }, new ItemBlockData { Name = "Core Build", Items = [.. core] }] },
                ["SummonerFlash", "SummonerDot"], skills),
            copies, at, at);

    private void Check()
    {
        if (Offline) throw new GalleryException(GalleryFailure.Network, "Couldn't reach the build gallery.");
    }

    public Task<IReadOnlyList<GalleryBuild>> WeekAsync(CancellationToken cancellationToken = default)
    {
        Check();
        var since = DateTimeOffset.UtcNow.AddDays(-7);
        return Task.FromResult<IReadOnlyList<GalleryBuild>>(_builds.Select(b => b.Build).Where(b => !b.Hidden && b.Copies > 0 && b.CreatedAt >= since)
            .OrderByDescending(b => b.Copies).ThenByDescending(b => b.CreatedAt).Take(200).ToList());
    }

    public Task<GalleryPage> ListAsync(GalleryQuery query, CancellationToken cancellationToken = default)
    {
        Check();
        var list = _builds.Select(b => b.Build).Where(b => !b.Hidden)
            .Where(b => query.Champion is null || b.Champion == query.Champion)
            .Where(b => query.Role is null || b.Role is null || b.Role == query.Role)
            .Where(b => query.Patches is not { Count: > 0 } patches || patches.Contains(b.Patch));
        list = query.Sort == GallerySort.Newest ? list.OrderByDescending(b => b.UpdatedAt) : list.OrderByDescending(b => b.Copies).ThenByDescending(b => b.UpdatedAt);
        var page = list.Skip(query.Offset).Take(41).ToList();
        return Task.FromResult(new GalleryPage(page.Take(40).ToList(), page.Count > 40));
    }

    public Task<IReadOnlyList<GalleryBuild>> GetAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default)
    {
        Check();
        return Task.FromResult<IReadOnlyList<GalleryBuild>>(_builds.Select(b => b.Build).Where(b => ids.Contains(b.Id)).ToList());
    }

    public Task<string> PublishAsync(GalleryUpload upload, string key, CancellationToken cancellationToken = default)
    {
        Check();
        var id = $"pub{++_next:0000000}";
        var now = DateTimeOffset.UtcNow;
        Add(new GalleryBuild(id, upload.Champion, upload.Role, upload.Patch, upload.Name, upload.Description, upload.Nickname, upload.Build, 0, now, now), key);
        return Task.FromResult(id);
    }

    public Task UpdateAsync(string id, string key, GalleryUpload upload, CancellationToken cancellationToken = default)
    {
        var i = Owned(id, key);
        var old = _builds[i].Build;
        _builds[i] = (old with { Role = upload.Role, Patch = upload.Patch, Name = upload.Name, Description = upload.Description, Nickname = upload.Nickname, Build = upload.Build, UpdatedAt = DateTimeOffset.UtcNow }, key);
        return Task.CompletedTask;
    }

    public Task UnpublishAsync(string id, string key, CancellationToken cancellationToken = default)
    {
        Check();
        if (_builds.FindIndex(b => b.Build.Id == id) < 0) return Task.CompletedTask;
        _builds.RemoveAt(Owned(id, key));
        return Task.CompletedTask;
    }

    private int Owned(string id, string key)
    {
        Check();
        var i = _builds.FindIndex(b => b.Build.Id == id);
        if (i < 0) throw new GalleryException(GalleryFailure.NotFound, "That build isn't in the gallery anymore.");
        if (_builds[i].Key != key) throw new GalleryException(GalleryFailure.NotOwner, "Only the device that published this build can change it.");
        return i;
    }

    public Task<int> CopyAsync(string id, CancellationToken cancellationToken = default)
    {
        Check();
        var i = _builds.FindIndex(b => b.Build.Id == id);
        if (i < 0) throw new GalleryException(GalleryFailure.NotFound, "That build isn't in the gallery anymore.");
        _builds[i] = (_builds[i].Build with { Copies = _builds[i].Build.Copies + 1 }, _builds[i].Key);
        return Task.FromResult(_builds[i].Build.Copies);
    }

    public Task ReportAsync(string id, GalleryReportReason reason, CancellationToken cancellationToken = default)
    {
        Check();
        Reports.Add((id, reason));
        return Task.CompletedTask;
    }

    /// <summary>Its author changed it on their device and updated it in the gallery.</summary>
    public void AuthorUpdate(string id, Func<GalleryBuildContent, GalleryBuildContent> change)
    {
        var i = _builds.FindIndex(b => b.Build.Id == id);
        var old = _builds[i].Build;
        var later = DateTimeOffset.UtcNow > old.UpdatedAt.AddSeconds(2) ? DateTimeOffset.UtcNow : old.UpdatedAt.AddSeconds(5);
        _builds[i] = (old with { Build = change(old.Build), UpdatedAt = later }, _builds[i].Key);
    }

    /// <summary>Taken down from the admin dashboard.</summary>
    public void Hide(string id)
    {
        var i = _builds.FindIndex(b => b.Build.Id == id);
        _builds[i] = (_builds[i].Build with { Hidden = true }, _builds[i].Key);
    }
}
