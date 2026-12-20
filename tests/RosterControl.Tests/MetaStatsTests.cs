using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Model;
using RosterControl.Integrations;

namespace RosterControl.Tests;

/// <summary>The app's daily OP.GG stats: download once per day, backfill 30 days, update re-collected days, work offline.</summary>
public class MetaStatsTests
{
    private const string Base = "https://meta.example/";
    private string _root = "";
    private AppPaths _paths = null!;
    private FakeHttp _http = null!;
    private Clock _clock = null!;
    private readonly Dictionary<string, string> _updated = [];

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rostercontrol-meta-tests-" + Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(_root);
        _http = new FakeHttp();
        _clock = new Clock(new DateTimeOffset(2026, 11, 30, 18, 0, 0, TimeSpan.Zero)); // 1 PM in New York
        _updated.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private MetaStatsClient Client(string? baseUrl = Base) => new(new HttpClient(_http), _paths, NullLogger<MetaStatsClient>.Instance, _clock, baseUrl);

    /// <summary>The server has these days (newest first in the index, like the Worker).</summary>
    private void Serve(params string[] days)
    {
        foreach (var d in days) _updated.TryAdd(d, $"{d}T05:01:00Z");
        var index = new { tier = "emerald_plus", days = days.OrderDescending().Select(d => new { day = d, updatedAt = _updated[d], patch = "16.23", rows = 2 }) };
        _http.Json(Base + "v1/days?tier=emerald_plus", JsonSerializer.Serialize(index));
        foreach (var d in days)
            _http.Json($"{Base}v1/day/{d}?tier=emerald_plus&v={Uri.EscapeDataString(_updated[d])}", DayJson(d, _updated[d], games: 1000 + int.Parse(d[^2..])));
    }

    private static string DayJson(string day, string updatedAt, int games) => JsonSerializer.Serialize(new
    {
        day, tier = "emerald_plus", patch = "16.23", updatedAt,
        stats = new object[]
        {
            new { champion = "Ahri", position = "MIDDLE", games, winRate = 0.514, pickRate = 0.11, banRate = 0.04, roleRate = 0.96, kda = 2.5, opTier = 1, opRank = 1 },
            new { champion = "Ahri", position = "NOWHERE", games, winRate = 0.5 },
        },
        estimatedStats = new object[]
        {
            new { champion = "Ahri", position = "JUNGLE", games = 2200, winRate = 0.477, roleRate = 0.5 },
        },
        matchupColumns = new[] { "champion", "position", "opponent", "games", "wins" },
        matchups = new object[]
        {
            new object[] { "Ahri", "MIDDLE", "Annie", 5096, 2458 },
            new object[] { "Ahri", "MIDDLE", "Smolder", 345, 209 },
            new object[] { "Ahri", "NOWHERE", "Zed", 10, 5 },
            new object[] { "Ahri", "MIDDLE" },
        },
    });

    private int DayRequests => _http.Count("/v1/day/");
    private int IndexRequests => _http.Count("/v1/days");

    [Test]
    public void Not_configured_without_an_address()
    {
        var client = Client(baseUrl: "");
        Assert.That(client.IsConfigured, Is.False);
        Assert.That(client.GetHistoryAsync(false, CancellationToken.None).Result.Days, Is.Empty);
        Assert.That(_http.Requests, Is.Empty);
    }

    [Test]
    public async Task Backfills_up_to_30_days_and_reads_them_oldest_first()
    {
        var days = Enumerable.Range(0, 40).Select(i => new DateOnly(2026, 11, 30).AddDays(-i).ToString("yyyy-MM-dd")).ToArray();
        Serve(days);
        var history = await Client().GetHistoryAsync(false, CancellationToken.None);

        Assert.That(history.Error, Is.Null);
        Assert.That(history.Days, Has.Count.EqualTo(30));
        Assert.That(DayRequests, Is.EqualTo(30), "days older than 30 aren't downloaded");
        Assert.That(history.Days[0].Day, Is.EqualTo(new DateOnly(2026, 11, 1)));
        Assert.That(history.Days[^1].Day, Is.EqualTo(new DateOnly(2026, 11, 30)));
        var ahri = history.Days[^1].Stats.Single(s => !s.Estimated);
        Assert.That(ahri.Position, Is.EqualTo(Position.Middle), "unknown positions are dropped");
        var jungle = history.Days[^1].Stats.Single(s => s.Estimated);
        Assert.That(jungle.Position, Is.EqualTo(Position.Jungle));
        Assert.That(jungle.Games, Is.EqualTo(2200));
        Assert.That(jungle.RoleRate, Is.Null, "an estimated role has no role share");
        Assert.That(ahri.Games, Is.EqualTo(1030));
        Assert.That(history.Days[^1].Matchups.Select(m => m.Opponent), Is.EqualTo(new[] { "Annie", "Smolder" }), "bad rows are skipped");
        Assert.That(history.Days[^1].Matchups.Single(m => m.Opponent == "Annie").WinRate, Is.EqualTo(2458.0 / 5096).Within(1e-9));
    }

    [Test]
    public async Task A_day_already_on_disk_is_not_downloaded_again()
    {
        Serve("2026-11-29", "2026-11-30");
        await Client().GetHistoryAsync(false, CancellationToken.None);
        Assert.That(DayRequests, Is.EqualTo(2));

        // Same session, within the hour: nothing at all.
        var client = Client();
        await client.GetHistoryAsync(false, CancellationToken.None);
        Assert.That(IndexRequests, Is.EqualTo(1), "the day list is checked at most hourly, also after a restart");

        // Two hours later: the list is checked again, but both days are on disk.
        _clock.Now = _clock.Now.AddHours(2);
        var history = await client.GetHistoryAsync(false, CancellationToken.None);
        Assert.That(IndexRequests, Is.EqualTo(2));
        Assert.That(DayRequests, Is.EqualTo(2));
        Assert.That(history.Days, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Only_new_days_are_fetched_the_next_day()
    {
        Serve("2026-11-30");
        await Client().GetHistoryAsync(false, CancellationToken.None);
        _clock.Now = _clock.Now.AddDays(1);
        Serve("2026-11-30", "2026-12-01");
        var history = await Client().GetHistoryAsync(false, CancellationToken.None);
        Assert.That(DayRequests, Is.EqualTo(2), "only 2026-12-01 is new");
        Assert.That(history.Days.Select(d => d.Day.Day), Is.EqualTo(new[] { 30, 1 }));
    }

    [Test]
    public async Task A_day_collected_again_is_downloaded_again()
    {
        Serve("2026-11-30");
        var client = Client();
        await client.GetHistoryAsync(false, CancellationToken.None);

        _updated["2026-11-30"] = "2026-11-30T17:30:00Z"; // a manual re-run the same day
        Serve("2026-11-30");
        _http.Json($"{Base}v1/day/2026-11-30?tier=emerald_plus&v={Uri.EscapeDataString("2026-11-30T17:30:00Z")}", DayJson("2026-11-30", "2026-11-30T17:30:00Z", games: 5555));
        var history = await client.GetHistoryAsync(forceRefresh: true, CancellationToken.None);
        Assert.That(DayRequests, Is.EqualTo(2));
        Assert.That(history.Days.Single().Stats.Single(s => !s.Estimated).Games, Is.EqualTo(5555));
    }

    [Test]
    public async Task Offline_uses_the_days_on_disk_and_says_why()
    {
        Serve("2026-11-29", "2026-11-30");
        await Client().GetHistoryAsync(false, CancellationToken.None);
        _http.Offline = true;
        _clock.Now = _clock.Now.AddHours(2);
        var history = await Client().GetHistoryAsync(false, CancellationToken.None);
        Assert.That(history.Days, Has.Count.EqualTo(2));
        Assert.That(history.Error, Does.Contain("internet connection"));
    }

    [Test]
    public async Task Offline_with_nothing_on_disk_is_empty_with_an_error()
    {
        _http.Offline = true;
        var history = await Client().GetHistoryAsync(false, CancellationToken.None);
        Assert.That(history.Days, Is.Empty);
        Assert.That(history.Error, Is.Not.Null);
    }

    [Test]
    public async Task Old_days_are_deleted_from_disk()
    {
        var dir = Path.Combine(_paths.CacheDirectory, "meta", "2", "emerald_plus");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "2026-09-01.json"), DayJson("2026-09-01", "x", 1));
        File.WriteAllText(Path.Combine(dir, "2026-11-10.json"), DayJson("2026-11-10", "x", 1));
        Serve("2026-11-30");
        var history = await Client().GetHistoryAsync(false, CancellationToken.None);
        Assert.That(File.Exists(Path.Combine(dir, "2026-09-01.json")), Is.False);
        Assert.That(File.Exists(Path.Combine(dir, "2026-11-10.json")), Is.True, "kept for 45 days");
        Assert.That(history.Days.Select(d => d.Day.Day), Is.EqualTo(new[] { 10, 30 }), "days on disk show even if the server no longer lists them");
    }

    [Test]
    public async Task Clearing_the_cache_downloads_every_day_again()
    {
        Serve("2026-11-29", "2026-11-30");
        var client = Client();
        await client.GetHistoryAsync(false, CancellationToken.None);
        Assert.That(DayRequests, Is.EqualTo(2));

        await client.ClearCacheAsync(CancellationToken.None);
        Assert.That(Directory.Exists(client.CacheFolder), Is.False);
        var history = await client.GetHistoryAsync(false, CancellationToken.None);
        Assert.That(IndexRequests, Is.EqualTo(2), "no hour-long wait after clearing");
        Assert.That(DayRequests, Is.EqualTo(4));
        Assert.That(history.Days, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Days_saved_by_1_9_0_are_replaced()
    {
        var old = Path.Combine(_paths.CacheDirectory, "meta", "emerald_plus");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "2026-11-30.json"), DayJson("2026-11-30", "2026-11-30T05:01:00Z", 1));
        Serve("2026-11-30");
        var history = await Client().GetHistoryAsync(false, CancellationToken.None);
        Assert.That(Directory.Exists(old), Is.False);
        Assert.That(DayRequests, Is.EqualTo(1), "downloaded again, with the estimated roles");
        Assert.That(history.Days.Single().Stats.Any(s => s.Estimated), Is.True);
    }

    [Test]
    public async Task The_newest_day_is_the_history_s_last_day()
    {
        Serve("2026-11-28", "2026-11-29", "2026-11-30");
        var client = Client();
        var newest = await client.GetNewestDayAsync(false, CancellationToken.None);
        Assert.That(newest?.Day, Is.EqualTo(new DateOnly(2026, 11, 30)));
        Assert.That(DayRequests, Is.EqualTo(3), "the missing days are still downloaded");

        var history = await client.GetHistoryAsync(false, CancellationToken.None);
        Assert.That(history.Days.Select(d => d.Day), Is.EqualTo(new[] { new DateOnly(2026, 11, 28), new DateOnly(2026, 11, 29), new DateOnly(2026, 11, 30) }));
        Assert.That(newest!.Stats, Is.EqualTo(history.Days[^1].Stats));
        Assert.That(newest.Matchups, Is.EqualTo(history.Days[^1].Matchups));
        Assert.That(IndexRequests, Is.EqualTo(1), "one check serves both");

        // Unreadable newest file: the day before, as the history's last day would be.
        _clock.Now = _clock.Now.AddHours(2);
        _http.Offline = true;
        File.WriteAllText(Path.Combine(client.CacheFolder, "2", "emerald_plus", "2026-11-30.json"), "{ not json");
        var fallback = await Client().GetNewestDayAsync(false, CancellationToken.None);
        Assert.That(fallback?.Day, Is.EqualTo(new DateOnly(2026, 11, 29)));
    }

    [Test]
    public async Task A_day_changed_on_disk_is_read_again()
    {
        Serve("2026-11-30");
        var client = Client();
        Assert.That((await client.GetHistoryAsync(false, CancellationToken.None)).Days.Single().Stats.First().Games, Is.EqualTo(1030));

        var file = Path.Combine(client.CacheFolder, "2", "emerald_plus", "2026-11-30.json");
        var before = File.GetLastWriteTimeUtc(file);
        File.WriteAllText(file, DayJson("2026-11-30", _updated["2026-11-30"], games: 7777));
        // Same length as before: a write in the same clock tick would look unchanged, and a real change comes later.
        File.SetLastWriteTimeUtc(file, before.AddSeconds(2));
        _clock.Now = _clock.Now.AddHours(2);
        var history = await client.GetHistoryAsync(false, CancellationToken.None);
        Assert.That(DayRequests, Is.EqualTo(1), "same updatedAt: not downloaded again");
        Assert.That(history.Days.Single().Stats.First().Games, Is.EqualTo(7777));
    }

    [TestCase("{\"day\":\"2026-11-30\",\"updatedAt\":\"x\",\"matchups\":[[1,2],[\"a\"]]}", true, "x")]
    [TestCase("{\"UPDATEDAT\":\"x\"}", true, "x")]
    [TestCase("{\"updatedAt\":null}", true, null)]
    [TestCase("{\"updatedAt\":\"x\",\"updatedAt\":\"y\"}", true, "y")]
    [TestCase("{\"stats\":{\"updatedAt\":\"x\"}}", false, null)]
    [TestCase("{\"updatedAt\":5}", false, null)]
    [TestCase("[]", false, null)]
    public void Updated_at_is_read_from_the_top_level(string json, bool found, string? updatedAt)
    {
        Assert.That(MetaStatsClient.ReadUpdatedAt(System.Text.Encoding.UTF8.GetBytes(json)), Is.EqualTo((found, updatedAt)));
    }

    [Test]
    public void New_York_date_follows_daylight_saving()
    {
        Assert.That(MetaStatsClient.NewYorkDate(new DateTimeOffset(2026, 12, 1, 4, 59, 0, TimeSpan.Zero)), Is.EqualTo(new DateOnly(2026, 11, 30)));
        Assert.That(MetaStatsClient.NewYorkDate(new DateTimeOffset(2026, 12, 1, 5, 0, 0, TimeSpan.Zero)), Is.EqualTo(new DateOnly(2026, 12, 1)));
        Assert.That(MetaStatsClient.NewYorkDate(new DateTimeOffset(2026, 7, 1, 4, 0, 0, TimeSpan.Zero)), Is.EqualTo(new DateOnly(2026, 7, 1)));
    }
}
