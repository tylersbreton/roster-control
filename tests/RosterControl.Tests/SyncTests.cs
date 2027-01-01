using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Model;
using RosterControl.Core.Sync;
using RosterControl.Data;

namespace RosterControl.Tests;

/// <summary>Sync between devices: the merge rules, the encrypted copy, and two real databases syncing through a fake server.</summary>
public class SyncTests
{
    // ── Merge rules ──────────────────────────────────────────────────────────────────────────────

    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static SyncState State(params (string Key, string? Json, long At)[] items)
    {
        var s = new SyncState();
        foreach (var (key, json, at) in items) s.Items[key] = new SyncStamp(json, at);
        return s;
    }

    [Test]
    public void Restamping_stamps_new_changed_and_deleted_items_and_keeps_the_rest()
    {
        var before = State(("a:1", "x", 10), ("a:2", "y", 20), ("a:3", "z", 30), ("a:4", null, 40));
        var after = before.Restamp(new Dictionary<string, string> { ["a:1"] = "x", ["a:2"] = "Y", ["a:5"] = "new" }, T0);
        var now = T0.ToUnixTimeMilliseconds();
        Assert.That(after.Items["a:1"], Is.EqualTo(new SyncStamp("x", 10)), "unchanged keeps its stamp");
        Assert.That(after.Items["a:2"], Is.EqualTo(new SyncStamp("Y", now)));
        Assert.That(after.Items["a:3"], Is.EqualTo(new SyncStamp(null, now)), "gone: a deletion");
        Assert.That(after.Items["a:5"], Is.EqualTo(new SyncStamp("new", now)));
        Assert.That(after.Items.ContainsKey("a:4"), Is.False, "deletions older than 180 days are forgotten");
        var recent = State(("a:9", null, now - 1000)).Restamp(new Dictionary<string, string>(), T0);
        Assert.That(recent.Items["a:9"].Json, Is.Null, "a recent deletion is kept");
    }

    [Test]
    public void Restamping_leaves_kinds_a_newer_version_syncs_alone()
    {
        var before = State(("roster:1", "r", 10), ("lp:7", "{}", 15));
        var after = before.Restamp(new Dictionary<string, string> { ["roster:1"] = "r" }, T0, k => k.StartsWith("roster:", StringComparison.Ordinal));
        Assert.That(after.Items["lp:7"], Is.EqualTo(new SyncStamp("{}", 15)));
    }

    [Test]
    public void Merging_keeps_each_items_newest_change()
    {
        var local = State(("a:1", "mine", 50), ("a:2", "old", 10), ("a:3", null, 60), ("a:4", "only here", 5));
        var remote = State(("a:1", "theirs", 40), ("a:2", "newer", 20), ("a:3", "edited before the delete", 55), ("a:5", "only there", 7));
        var m = SyncMerge.Merge(local, remote);
        Assert.That(m.State.Live(), Is.EqualTo(new Dictionary<string, string> { ["a:1"] = "mine", ["a:2"] = "newer", ["a:4"] = "only here", ["a:5"] = "only there" }));
        Assert.That(m.State.Items["a:3"].Json, Is.Null, "the newer deletion wins");
        Assert.That(m.Changes, Is.EqualTo(new Dictionary<string, string?> { ["a:2"] = "newer", ["a:5"] = "only there" }));
        Assert.That(m.Upload, Is.True);
        Assert.That(SyncMerge.Merge(m.State, m.State).Upload, Is.False, "nothing new: nothing to send");
        Assert.That(SyncMerge.Merge(State(("a:1", "b", 5)), State(("a:1", "a", 5))).State.Items["a:1"].Json, Is.EqualTo("b"), "same time: every device picks the same");
        Assert.That(SyncMerge.Merge(State(("a:1", "a", 5)), State(("a:1", "b", 5))).State.Items["a:1"].Json, Is.EqualTo("b"));
    }

    [Test]
    public void The_synced_copy_is_encrypted_and_only_opens_with_its_secret()
    {
        var space = SyncSpace.New();
        Assert.That(SyncSpace.IsSecret(space.Secret), Is.True);
        Assert.That((space.Id.Length, space.Token.Length), Is.EqualTo((32, 64)));
        Assert.That(space.Id, Is.EqualTo(new SyncSpace(space.Secret).Id), "every device works out the same id");
        var state = State(("build:1", "{\"Name\":\"Electrocute Ahri\"}", 5));
        var sealedData = space.Seal(state);
        Assert.That(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(sealedData)), Does.Not.Contain("Electrocute"));
        Assert.That(space.Open(sealedData).SameAs(state), Is.True);
        Assert.Throws<InvalidDataException>(() => SyncSpace.New().Open(sealedData));
        var bytes = Convert.FromBase64String(sealedData);
        bytes[20] ^= 1;
        Assert.Throws<InvalidDataException>(() => space.Open(Convert.ToBase64String(bytes)), "a changed copy is refused");
        Assert.Throws<SyncFormatException>(() => SyncState.FromJson("{\"f\":99,\"i\":{}}"));
    }

    // ── Two devices ──────────────────────────────────────────────────────────────────────────────

    /// <summary>The Worker's rules: one copy per space, replaced only at the version the device last saw.</summary>
    private sealed class FakeServer : ISyncServer
    {
        public readonly Dictionary<string, (string Token, long Version, string Data)> Spaces = [];
        public readonly HashSet<string> Locked = [];
        public int Puts;
        /// <summary>Runs before a put that locks a space (another device syncing at that moment).</summary>
        public Action? BeforeLock;

        public Task<SyncDownload?> GetAsync(string spaceId, string token, long knownVersion, CancellationToken cancellationToken = default)
        {
            if (!Spaces.TryGetValue(spaceId, out var s)) return Task.FromResult<SyncDownload?>(null);
            if (s.Token != token) throw new SyncServerException(SyncFailure.Unauthorized, "No.");
            return Task.FromResult<SyncDownload?>(new SyncDownload(s.Version, s.Version == knownVersion ? null : s.Data));
        }

        public Task<long> PutAsync(string spaceId, string token, long expectedVersion, string data, CancellationToken cancellationToken = default, bool lockAfter = false)
        {
            var current = Spaces.TryGetValue(spaceId, out var s) ? s.Version : 0;
            if (current > 0 && s.Token != token) throw new SyncServerException(SyncFailure.Unauthorized, "No.");
            if (lockAfter && BeforeLock is { } before)
            {
                BeforeLock = null;
                before();
                current = Spaces[spaceId].Version;
            }
            if (current != expectedVersion || Locked.Contains(spaceId)) throw new SyncServerException(SyncFailure.Conflict, "Newer copy.");
            if (lockAfter) Locked.Add(spaceId);
            Spaces[spaceId] = (token, current + 1, data);
            Puts++;
            return Task.FromResult(current + 1);
        }

        public Task DeleteAsync(string spaceId, string token, CancellationToken cancellationToken = default)
        {
            if (Locked.Contains(spaceId)) return Task.CompletedTask;
            Spaces.Remove(spaceId);
            return Task.CompletedTask;
        }
    }

    private sealed class Factory(string path) : IDbContextFactory<RosterDbContext>
    {
        public RosterDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<RosterDbContext>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()).Options);
    }

    private sealed record Device(RosterRepository Repo, SyncEngine Sync);

    private string _root = "";
    private FakeServer _server = null!;
    private DateTimeOffset _now;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rostercontrol-sync-" + Guid.NewGuid().ToString("N"));
        _server = new FakeServer();
        _now = T0;
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private async Task<Device> NewDevice(string name, string kind = "Windows PC")
    {
        var paths = new AppPaths(Path.Combine(_root, name));
        var repo = new RosterRepository(new Factory(paths.DatabasePath), NullLogger<RosterRepository>.Instance);
        await repo.InitializeAsync();
        return new Device(repo, new SyncEngine(repo, _server, Path.Combine(paths.Root, "sync.json"), () => _now = _now.AddSeconds(1)) { DeviceKind = kind });
    }

    [Test]
    public void A_secret_handed_to_one_devices_key_opens_only_with_that_device()
    {
        var phone = SyncDeviceKeys.New();
        var other = SyncDeviceKeys.New();
        var secret = SyncSpace.New().Secret;
        var wrapped = SyncDeviceKeys.Wrap(secret, phone.Public);
        Assert.That(SyncDeviceKeys.PublicOf(phone.Private), Is.EqualTo(phone.Public));
        Assert.That(SyncDeviceKeys.Unwrap(wrapped, phone.Private), Is.EqualTo(secret));
        Assert.That(SyncDeviceKeys.Unwrap(wrapped, other.Private), Is.Null, "another device's key");
        var bytes = Convert.FromBase64String(wrapped);
        bytes[^40] ^= 1;
        Assert.That(SyncDeviceKeys.Unwrap(Convert.ToBase64String(bytes), phone.Private), Is.Null, "changed on the way");
        Assert.That(SyncDeviceKeys.Unwrap("not base64!", phone.Private), Is.Null);
        Assert.That(SyncDeviceKeys.Wrap(secret, phone.Public), Is.Not.EqualTo(wrapped), "a new ephemeral key each time");
    }

    [Test]
    public async Task Devices_list_themselves_can_be_renamed_and_a_new_one_is_announced_once()
    {
        var pc = await NewDevice("pc");
        await pc.Sync.StartAsync();
        Assert.That(pc.Sync.Devices.Select(d => (d.Name, d.Kind, d.IsThis)), Is.EqualTo(new[] { ("Windows PC", "Windows PC", true) }));

        var phone = await NewDevice("phone", "iPhone");
        var joined = await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);
        Assert.That(joined.Joined, Is.Null, "the device joining isn't told about the others");
        Assert.That(phone.Sync.Devices.Select(d => (d.Name, d.IsThis)), Is.EqualTo(new[] { ("iPhone", true), ("Windows PC", false) }));
        var told = await pc.Sync.SyncAsync();
        Assert.That(told.Joined, Is.EqualTo(new[] { "iPhone" }));
        Assert.That((await pc.Sync.SyncAsync()).Joined, Is.Null, "once");
        Assert.That(pc.Sync.Devices.Select(d => d.Name), Is.EqualTo(new[] { "Windows PC", "iPhone" }));
        Assert.That((await pc.Sync.SyncAsync()).Sent, Is.False, "listing itself doesn't send on every sync");

        // Renamed on the PC: the phone's entry changes everywhere, and the phone keeps the name.
        var phoneId = phone.Sync.DeviceId!;
        await pc.Sync.RenameDeviceAsync(phoneId, "  Sam's phone  ");
        Assert.That(pc.Sync.Devices.Single(d => d.Id == phoneId).Name, Is.EqualTo("Sam's phone"), "renamed here");
        await phone.Sync.SyncAsync();
        Assert.That(phone.Sync.Devices.First(d => d.IsThis).Name, Is.EqualTo("Sam's phone"));
        _now = _now.AddDays(1);
        await phone.Sync.SyncAsync();
        await pc.Sync.SyncAsync();
        var seen = pc.Sync.Devices.Single(d => d.Id == phoneId);
        Assert.That((seen.Name, seen.LastSeen > T0.AddHours(20)), Is.EqualTo(("Sam's phone", true)), "a day later it says it synced, name kept");
    }

    [Test]
    public async Task Removing_a_device_moves_the_others_to_a_new_secret_and_the_removed_one_stops_with_its_data()
    {
        var pc = await NewDevice("pc");
        await pc.Repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Standard" });
        await pc.Sync.StartAsync();
        var phone = await NewDevice("phone", "iPhone");
        await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);
        var tablet = await NewDevice("tablet", "iPad");
        await tablet.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);
        await pc.Sync.SyncAsync();
        var oldSecret = pc.Sync.Secret!;

        // The tablet syncs a change just as the PC moves: it isn't lost.
        _server.BeforeLock = () =>
        {
            var b = Builds(tablet).GetAwaiter().GetResult().Single();
            b.Name = "Standard (tablet)";
            tablet.Repo.SaveBuildAsync(b).GetAwaiter().GetResult();
            tablet.Sync.SyncAsync().GetAwaiter().GetResult();
        };
        await pc.Sync.RemoveDeviceAsync(phone.Sync.DeviceId!);
        Assert.That(pc.Sync.Secret, Is.Not.EqualTo(oldSecret));
        Assert.That(pc.Sync.Devices.Select(d => d.Name), Is.EqualTo(new[] { "Windows PC", "iPad" }));
        Assert.That((await Builds(pc)).Single().Name, Is.EqualTo("Standard (tablet)"));
        Assert.That(_server.Locked, Does.Contain(new SyncSpace(oldSecret).Id));

        // The tablet follows on its next sync; changes go both ways on the new secret.
        await tablet.Sync.SyncAsync();
        Assert.That((tablet.Sync.IsOn, tablet.Sync.Secret), Is.EqualTo((true, pc.Sync.Secret)));
        await pc.Repo.SaveBuildAsync(new Build { ChampionId = "Zed", Name = "Lethality" });
        await pc.Sync.SyncAsync();
        Assert.That((await tablet.Sync.SyncAsync()).Received, Is.EqualTo(1));

        // The phone finds it was removed: sync off, its data kept, and it can't undo the move.
        var phoneBuilds = (await Builds(phone)).Count;
        var outcome = await phone.Sync.SyncAsync();
        Assert.That((outcome.Stopped, outcome.Removed, phone.Sync.IsOn), Is.EqualTo((true, true, false)));
        Assert.That((await Builds(phone)).Count, Is.EqualTo(phoneBuilds));
        var old = new SyncSpace(oldSecret);
        Assert.That(() => _server.PutAsync(old.Id, old.Token, _server.Spaces[old.Id].Version, old.Seal(new SyncState())),
            Throws.InstanceOf<SyncServerException>());
        await _server.DeleteAsync(old.Id, old.Token);
        Assert.That(_server.Spaces.ContainsKey(old.Id), Is.True, "the note can't be deleted either");

        // An old code's secret can't join anymore.
        var late = await NewDevice("late", "Mac");
        Assert.That(() => late.Sync.JoinAsync(oldSecret, SyncJoin.Merge), Throws.InstanceOf<SyncServerException>());
    }


    private static Task<IReadOnlyList<Build>> Builds(Device d) => d.Repo.GetAllBuildsAsync();

    private static async Task<List<RosterGroup>> AllGroups(Device d)
    {
        var all = new List<RosterGroup>();
        foreach (var r in await d.Repo.GetRostersAsync()) all.AddRange(await d.Repo.GetGroupsAsync(r.Id));
        return all;
    }

    [Test]
    public async Task A_new_device_takes_the_synced_data_and_changes_go_both_ways()
    {
        var pc = await NewDevice("pc");
        var top = (await pc.Repo.GetGroupsAsync()).First(g => g.Role == Position.Top);
        await pc.Repo.AddEntryAsync(top.Id, "Darius", 5, ChampionPriority.Main);
        await pc.Repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Standard", SkillOrder = "QWE" });
        await pc.Repo.SaveProfileAsync("Ahri", "Look for picks", ["Pick"]);
        var started = await pc.Sync.StartAsync();
        Assert.That((started.Sent, pc.Sync.IsOn), Is.EqualTo((true, true)));

        var phone = await NewDevice("phone");
        Assert.That(await phone.Repo.HasOwnDataAsync(), Is.False, "only the first-run roster");
        await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);
        Assert.That((await phone.Repo.GetRostersAsync()).Count, Is.EqualTo(1), "the phone's own first-run roster made way");
        Assert.That((await phone.Repo.GetGroupsAsync()).First(g => g.Role == Position.Top).Entries.Single().ChampionId, Is.EqualTo("Darius"));
        Assert.That((await Builds(phone)).Single().Name, Is.EqualTo("Standard"));
        Assert.That((await phone.Repo.GetProfileAsync("Ahri")).Notes, Is.EqualTo("Look for picks"));
        Assert.That(await phone.Repo.GetSyncItemsAsync(), Is.EqualTo(await pc.Repo.GetSyncItemsAsync()), "the same data, item for item");

        // Different items changed on each: both changes survive.
        var phoneBuild = (await Builds(phone)).Single();
        phoneBuild.Name = "Standard (phone)";
        await phone.Repo.SaveBuildAsync(phoneBuild);
        await pc.Repo.SaveProfileAsync("Ahri", "Look for picks from fog", ["Pick"]);
        await phone.Sync.SyncAsync();
        var back = await pc.Sync.SyncAsync();
        Assert.That((back.Received, back.Sent), Is.EqualTo((1, true)));
        await phone.Sync.SyncAsync();
        Assert.That((await Builds(pc)).Single().Name, Is.EqualTo("Standard (phone)"));
        Assert.That((await phone.Repo.GetProfileAsync("Ahri")).Notes, Is.EqualTo("Look for picks from fog"));

        // The same item on both: the newer edit wins. Deletions travel.
        var a = (await Builds(pc)).Single();
        a.SkillOrder = "QEW";
        await pc.Repo.SaveBuildAsync(a);
        await pc.Sync.StampAsync();
        var b = (await Builds(phone)).Single();
        b.SkillOrder = "QQQ";
        await phone.Repo.SaveBuildAsync(b);
        await phone.Sync.StampAsync();
        await pc.Sync.SyncAsync();
        await phone.Sync.SyncAsync();
        await pc.Sync.SyncAsync();
        Assert.That(((await Builds(pc)).Single().SkillOrder, (await Builds(phone)).Single().SkillOrder), Is.EqualTo(("QQQ", "QQQ")), "the phone's change was later");

        var darius = (await pc.Repo.GetGroupsAsync()).SelectMany(g => g.Entries).Single();
        await pc.Repo.DeleteEntryAsync(darius.Id);
        await pc.Sync.SyncAsync();
        var gone = await phone.Sync.SyncAsync();
        Assert.That(gone.Received, Is.EqualTo(1));
        Assert.That((await phone.Repo.GetGroupsAsync()).SelectMany(g => g.Entries), Is.Empty);
        Assert.That((await phone.Sync.SyncAsync()).Sent, Is.False, "nothing left to send: no ping-pong");
        Assert.That((await pc.Sync.SyncAsync()).Sent, Is.False);
    }

    [Test]
    public async Task The_counter_plan_syncs_and_the_same_answer_added_on_both_becomes_one()
    {
        var pc = await NewDevice("pc");
        await pc.Repo.AddCounterAnswerAsync(Position.Top, "Darius", "Vayne", "Kite him");
        await pc.Sync.StartAsync();
        var phone = await NewDevice("phone");
        await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);
        var synced = (await phone.Repo.GetCounterAnswersAsync()).Single();
        Assert.That((synced.Role, synced.EnemyId, synced.ChampionId, synced.Note), Is.EqualTo((Position.Top, "Darius", "Vayne", "Kite him")));

        // Both add Malphite against Darius before syncing: one answer stays.
        await pc.Repo.AddCounterAnswerAsync(Position.Top, "Darius", "Malphite");
        await pc.Sync.StampAsync();
        await phone.Repo.AddCounterAnswerAsync(Position.Top, "Darius", "Malphite", "Armor first");
        await phone.Sync.StampAsync();
        await pc.Sync.SyncAsync();
        await phone.Sync.SyncAsync();
        await pc.Sync.SyncAsync();
        foreach (var device in new[] { pc, phone })
            Assert.That((await device.Repo.GetCounterAnswersAsync()).Select(a => a.ChampionId).Order(), Is.EqualTo(new[] { "Malphite", "Vayne" }));
        Assert.That(await phone.Repo.GetSyncItemsAsync(), Is.EqualTo(await pc.Repo.GetSyncItemsAsync()), "the same plan, item for item");

        // A removal travels.
        var vayne = (await pc.Repo.GetCounterAnswersAsync()).Single(a => a.ChampionId == "Vayne");
        await pc.Repo.DeleteCounterAnswerAsync(vayne.Id);
        await pc.Sync.SyncAsync();
        await phone.Sync.SyncAsync();
        Assert.That((await phone.Repo.GetCounterAnswersAsync()).Select(a => a.ChampionId), Is.EqualTo(new[] { "Malphite" }));
    }

    private static GalleryBuildContent Content(string skills, params string[] core) => new(
        new RunePageData { PrimaryStyleId = 8100, SubStyleId = 8200, PrimaryPerks = [8112, 8139, 8138, 8135], SubPerks = [8226, 8210], Shards = [5008, 5008, 5001] },
        new ItemSetData { Blocks = [new ItemBlockData { Name = "Core Build", Items = [.. core] }] }, ["SummonerFlash", "SummonerDot"], skills);

    [Test]
    public void Gallery_changes_name_what_the_author_changed()
    {
        var old = Content("QWE", "6655", "3020", "4645");
        Assert.That(GalleryBuildContent.FromJson(old.ToJson())!.SameAs(old), Is.True, "stored and read back unchanged");
        Assert.That(GalleryBuildContent.FromJson("not json"), Is.Null);
        Assert.That(GalleryChanges.Between(old, old).Any, Is.False);

        var now = Content("QEW", "6655", "4645", "3089") with { SummonerSpells = ["SummonerFlash", "SummonerTeleport"] };
        now.Runes.PrimaryPerks[0] = 8128;
        var c = GalleryChanges.Between(old, now);
        Assert.That((c.Runes, c.OldKeystone, c.NewKeystone, c.Spells, c.Skills), Is.EqualTo((true, 8112, 8128, true, true)));
        Assert.That((c.AddedItems, c.RemovedItems), Is.EqualTo((new[] { "3089" }, new[] { "3020" })));
        var reordered = GalleryChanges.Between(old, Content("QWE", "3020", "6655", "4645"));
        Assert.That((reordered.ItemOrder, reordered.AddedItems.Count, reordered.Runes), Is.EqualTo((true, 0, false)));
        Assert.That(GalleryChanges.Between(null, old).Any, Is.True, "nothing stored: everything counts as changed");

        var build = new Build { ChampionId = "Ahri", Name = "Mine", Notes = "my notes", Role = Position.Middle };
        now.ApplyTo(build);
        Assert.That((build.SkillOrder, build.Name, build.Notes, build.Role), Is.EqualTo(("QEW", "Mine", "my notes", Position.Middle)), "name, notes and role stay");
        Assert.That(GalleryBuildContent.Of(build).SameAs(now), Is.True);
        build.Runes.PrimaryPerks[1] = 8143;
        Assert.That(now.Runes.PrimaryPerks[1], Is.EqualTo(8139), "the build gets its own copy");
    }

    [Test]
    public async Task A_gallery_copys_link_survives_saves_sync_and_backups_and_plain_builds_sync_as_before()
    {
        var pc = await NewDevice("pc");
        var content = Content("QWE", "6655", "3020");
        var at = new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
        var copy = new Build { ChampionId = "Ahri", Name = "Electrocute roams", CopiedFromId = "abcdefghij", CopiedVersion = at, CopiedContent = content.ToJson() };
        content.ApplyTo(copy);
        copy.Id = await pc.Repo.SaveBuildAsync(copy);
        var plain = new Build { ChampionId = "Ahri", Name = "Standard" };
        plain.Id = await pc.Repo.SaveBuildAsync(plain);

        // An editor's older object without the link doesn't drop it; only SetBuildCopiedAsync changes it.
        var edited = new Build { Id = copy.Id, ChampionId = "Ahri", Name = "Electrocute roams (mine)", SkillOrder = "QEW" };
        await pc.Repo.SaveBuildAsync(edited);
        var stored = (await Builds(pc)).Single(b => b.Id == copy.Id);
        Assert.That((stored.Name, stored.CopiedFromId, stored.CopiedVersion, stored.CopiedContent), Is.EqualTo(("Electrocute roams (mine)", "abcdefghij", at, content.ToJson())));

        // Plain builds sync exactly as before (no new fields in their JSON), copies carry the link.
        var items = await pc.Repo.GetSyncItemsAsync();
        Assert.That(items.Where(i => i.Key.StartsWith("build:", StringComparison.Ordinal)).Select(i => i.Value.Contains("copied", StringComparison.OrdinalIgnoreCase)),
            Is.EquivalentTo(new[] { true, false }));
        await pc.Sync.StartAsync();
        var phone = await NewDevice("phone");
        await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);
        var there = (await Builds(phone)).Single(b => b.Name.StartsWith("Electrocute", StringComparison.Ordinal));
        Assert.That((there.CopiedFromId, there.CopiedVersion, there.CopiedContent), Is.EqualTo(("abcdefghij", at, content.ToJson())));
        Assert.That((await Builds(phone)).Single(b => b.Name == "Standard").CopiedFromId, Is.Null);

        // Unlinked on one device: the other follows.
        await phone.Repo.SetBuildCopiedAsync(there.Id, null, null, null);
        await phone.Sync.SyncAsync();
        await pc.Sync.SyncAsync();
        Assert.That((await Builds(pc)).Single(b => b.Id == copy.Id).CopiedFromId, Is.Null);

        // Backups keep the link.
        await pc.Repo.SetBuildCopiedAsync(copy.Id, "abcdefghij", at, content.ToJson());
        var backup = await pc.Repo.ExportAsync("16.24.1");
        var fresh = await NewDevice("restored");
        await fresh.Repo.ImportAsync(backup);
        Assert.That((await Builds(fresh)).Single(b => b.Name.StartsWith("Electrocute", StringComparison.Ordinal)).CopiedFromId, Is.EqualTo("abcdefghij"));
    }

    [Test]
    public async Task Joining_with_merge_keeps_both_and_the_same_champion_twice_becomes_one()
    {
        var pc = await NewDevice("pc");
        var pcTop = (await pc.Repo.GetGroupsAsync()).First(g => g.Role == Position.Top);
        await pc.Repo.AddEntryAsync(pcTop.Id, "Darius", 5, ChampionPriority.Main);
        await pc.Repo.SetMatchupAsync("Ahri", "Zed", MatchupKind.WeakAgainst, "Hold E");
        await pc.Sync.StartAsync();

        var laptop = await NewDevice("laptop");
        await laptop.Repo.SaveBuildAsync(new Build { ChampionId = "Lux", Name = "Support" });
        var laptopTop = (await laptop.Repo.GetGroupsAsync()).First(g => g.Role == Position.Top);
        await laptop.Repo.AddEntryAsync(laptopTop.Id, "Jax", 4, ChampionPriority.Main);
        await laptop.Repo.AddEntryAsync(laptopTop.Id, "Darius", 2, ChampionPriority.Secondary);
        await laptop.Repo.AddRosterAsync("Clash", RosterTemplate.Roles);
        await laptop.Repo.SetMatchupAsync("Ahri", "Zed", MatchupKind.WeakAgainst, "My own note");
        Assert.That(await laptop.Repo.HasOwnDataAsync(), Is.True);
        await laptop.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Merge);
        await pc.Sync.SyncAsync();

        foreach (var d in new[] { pc, laptop })
        {
            Assert.That((await Builds(d)).Single().ChampionId, Is.EqualTo("Lux"), "the laptop's build is added");
            Assert.That((await d.Repo.GetRostersAsync()).Select(x => x.Name), Is.EquivalentTo(new[] { "My roster", "Clash" }),
                "the laptop's first roster and the PC's have the same name: one roster; its other roster is added");
            var top = (await AllGroups(d)).Where(g => g.Role == Position.Top && g.Entries.Count > 0).ToList();
            Assert.That(top.Single().Entries.Select(e => e.ChampionId), Is.EquivalentTo(new[] { "Darius", "Jax" }),
                "one Top group with both devices' champions, Darius once (the synced placement)");
            Assert.That(top.Single().Entries.Single(e => e.ChampionId == "Darius").Proficiency, Is.EqualTo(5));
            var zed = (await d.Repo.GetMatchupsAsync("Ahri")).Single();
            Assert.That(zed.Note, Is.EqualTo("Hold E"), "one matchup, the synced one's note (it was there first)");
        }
        Assert.That(await laptop.Repo.GetSyncItemsAsync(), Is.EqualTo(await pc.Repo.GetSyncItemsAsync()));

        // Both add the same champion to the same group before syncing: one placement, not an error.
        var shared = (await AllGroups(pc)).First(g => g.Entries.Any(e => e.ChampionId == "Darius"));
        var laptopShared = (await AllGroups(laptop)).First(g => g.SyncId == shared.SyncId);
        await pc.Repo.AddEntryAsync(shared.Id, "Garen", 3, ChampionPriority.Secondary);
        await laptop.Repo.AddEntryAsync(laptopShared.Id, "Garen", 4, ChampionPriority.Main);
        await pc.Sync.SyncAsync();
        await laptop.Sync.SyncAsync();
        await pc.Sync.SyncAsync();
        await laptop.Sync.SyncAsync();
        foreach (var d in new[] { pc, laptop })
            Assert.That((await AllGroups(d)).SelectMany(g => g.Entries).Count(e => e.ChampionId == "Garen"), Is.EqualTo(1));
        Assert.That(await laptop.Repo.GetSyncItemsAsync(), Is.EqualTo(await pc.Repo.GetSyncItemsAsync()));
    }

    [Test]
    public async Task Joining_with_merge_folds_a_single_roster_into_the_synced_one_whatever_its_name()
    {
        var pc = await NewDevice("pc");
        await pc.Sync.StartAsync();
        var phone = await NewDevice("phone", "iPhone");
        var roster = (await phone.Repo.GetRostersAsync()).Single();
        await phone.Repo.RenameRosterAsync(roster.Id, "내 로스터");
        var support = (await phone.Repo.GetGroupsAsync()).First(g => g.Role == Position.Support);
        await phone.Repo.AddEntryAsync(support.Id, "Lulu", 3, ChampionPriority.Main);
        await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Merge);
        await pc.Sync.SyncAsync();
        foreach (var d in new[] { pc, phone })
        {
            Assert.That((await d.Repo.GetRostersAsync()).Single().Name, Is.EqualTo("My roster"), "one roster each, the synced one's name");
            Assert.That((await AllGroups(d)).Count(g => g.Role == Position.Support), Is.EqualTo(1));
            Assert.That((await AllGroups(d)).Single(g => g.Role == Position.Support).Entries.Single().ChampionId, Is.EqualTo("Lulu"));
        }
    }

    [Test]
    public async Task A_sync_that_brings_nothing_is_not_a_change()
    {
        var pc = await NewDevice("pc");
        await pc.Sync.StartAsync();
        var phone = await NewDevice("phone", "iPhone");
        await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);
        await pc.Sync.SyncAsync();
        var written = 0;
        pc.Repo.Written += (_, _) => written++;
        await pc.Sync.SyncAsync();
        await pc.Sync.SyncAsync();
        Assert.That(written, Is.Zero, "the app syncs again after each change: a sync raising it would sync forever");
        var top = (await phone.Repo.GetGroupsAsync()).First(g => g.Role == Position.Top);
        await phone.Repo.AddEntryAsync(top.Id, "Garen", 3, ChampionPriority.Main);
        await phone.Sync.SyncAsync();
        await pc.Sync.SyncAsync();
        Assert.That(written, Is.EqualTo(1), "a sync that brought something is");
    }

    [Test]
    public async Task Another_device_syncing_first_is_merged_not_overwritten()
    {
        var pc = await NewDevice("pc");
        await pc.Sync.StartAsync();
        var phone = await NewDevice("phone");
        await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);

        await phone.Repo.SaveBuildAsync(new Build { ChampionId = "Jinx", Name = "Crit" });
        await phone.Sync.SyncAsync();
        // The pc hasn't seen the phone's copy yet: its upload conflicts, it merges and tries again.
        await pc.Repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Burst" });
        var outcome = await pc.Sync.SyncAsync();
        Assert.That((outcome.Received, outcome.Sent), Is.EqualTo((1, true)));
        await phone.Sync.SyncAsync();
        foreach (var d in new[] { pc, phone })
            Assert.That((await Builds(d)).Select(b => b.Name).Order(), Is.EqualTo(new[] { "Burst", "Crit" }));
    }

    [Test]
    public async Task Stopping_with_the_server_copy_deleted_stops_every_device()
    {
        var pc = await NewDevice("pc");
        await pc.Sync.StartAsync();
        var phone = await NewDevice("phone");
        await phone.Sync.JoinAsync(pc.Sync.Secret!, SyncJoin.Replace);
        await pc.Sync.StopAsync(deleteServerCopy: true);
        Assert.That((pc.Sync.IsOn, _server.Spaces.Count), Is.EqualTo((false, 0)));
        var outcome = await phone.Sync.SyncAsync();
        Assert.That((outcome.Stopped, phone.Sync.IsOn), Is.EqualTo((true, false)));
        Assert.That((await phone.Repo.GetRostersAsync()).Count, Is.EqualTo(1), "its data stays");
        Assert.That(async () => await new SyncEngine(phone.Repo, _server, Path.Combine(_root, "x.json")).JoinAsync(SyncSpace.New().Secret, SyncJoin.Replace), Throws.TypeOf<SyncServerException>(), "no such sync");
    }

    [Test]
    public async Task Items_from_a_newer_version_are_kept_and_sent_back_untouched()
    {
        var pc = await NewDevice("pc");
        await pc.Sync.StartAsync();
        // A newer app adds a kind this version doesn't know.
        var spaceId = _server.Spaces.Keys.Single();
        var space = new SyncSpace(pc.Sync.Secret!);
        var copy = space.Open(_server.Spaces[spaceId].Data);
        copy.Items["goal:1"] = new SyncStamp("{\"Rank\":\"Gold\"}", 99);
        await _server.PutAsync(spaceId, space.Token, _server.Spaces[spaceId].Version, space.Seal(copy));

        await pc.Repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Burst" });
        await pc.Sync.SyncAsync();
        await pc.Sync.SyncAsync();
        var after = space.Open(_server.Spaces[spaceId].Data);
        Assert.That(after.Items["goal:1"], Is.EqualTo(new SyncStamp("{\"Rank\":\"Gold\"}", 99)));
        Assert.That(after.Live().Keys.Count(k => k.StartsWith("build:", StringComparison.Ordinal)), Is.EqualTo(1));
    }
}
