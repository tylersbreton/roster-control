using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Model;
using RosterControl.Data;

namespace RosterControl.Tests;

/// <summary>Runs against a real SQLite file (migrations included) in a temporary folder.</summary>
public class RepositoryTests
{
    private string _root = "";
    private RosterRepository _repo = null!;
    private AppPaths _paths = null!;

    private sealed class Factory(string path) : IDbContextFactory<RosterDbContext>
    {
        public RosterDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<RosterDbContext>().UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()).Options);
    }

    [SetUp]
    public async Task SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rostercontrol-tests-" + Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(_root);
        _repo = new RosterRepository(new Factory(_paths.DatabasePath), NullLogger<RosterRepository>.Instance);
        await _repo.InitializeAsync();
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Test]
    public async Task First_run_creates_one_group_per_role()
    {
        var groups = await _repo.GetGroupsAsync();
        Assert.That(groups.Select(g => g.Name), Is.EqualTo(new[] { "Top", "Jungle", "Middle", "Bottom", "Support" }));
        Assert.That(groups.Select(g => g.Role), Is.EqualTo(PositionInfo.All.Cast<Position?>()));
    }

    [Test]
    public async Task New_role_groups_are_named_in_the_apps_language()
    {
        var before = RosterControl.Core.Localization.L.Translator;
        RosterControl.Core.Localization.L.Translator = s => s switch { "Top" => "탑", "Middle" => "미드", _ => s };
        try
        {
            var roster = await _repo.AddRosterAsync("Clash", RosterTemplate.Roles);
            var groups = await _repo.GetGroupsAsync(roster.Id);
            Assert.That(groups.Select(g => g.Name).Take(3), Is.EqualTo(new[] { "탑", "Jungle", "미드" }));
        }
        finally { RosterControl.Core.Localization.L.Translator = before; }
    }

    [Test]
    public async Task Default_groups_are_not_recreated_after_the_user_deletes_them()
    {
        foreach (var g in await _repo.GetGroupsAsync()) await _repo.DeleteGroupAsync(g.Id);
        var again = new RosterRepository(new Factory(_paths.DatabasePath), NullLogger<RosterRepository>.Instance);
        await again.InitializeAsync();
        Assert.That(await again.GetGroupsAsync(), Is.Empty);
    }

    [Test]
    public async Task Entries_are_unique_per_group_and_can_move_between_groups()
    {
        var groups = await _repo.GetGroupsAsync();
        var top = groups[0];
        var mid = groups[2];
        var darius = await _repo.AddEntryAsync(top.Id, "Darius", 5, ChampionPriority.Main);
        var garen = await _repo.AddEntryAsync(top.Id, "Garen", 3, ChampionPriority.Secondary);
        var duplicate = await _repo.AddEntryAsync(top.Id, "Darius", 1, ChampionPriority.Learning);
        Assert.That(duplicate.Id, Is.EqualTo(darius.Id));

        // Move Garen to Middle (drag & drop) and reorder Top.
        await _repo.SetGroupOrderAsync(mid.Id, [garen.Id]);
        await _repo.SetGroupOrderAsync(top.Id, [darius.Id]);
        groups = await _repo.GetGroupsAsync();
        Assert.That(groups[0].Entries.Select(e => e.ChampionId), Is.EqualTo(new[] { "Darius" }));
        Assert.That(groups[2].Entries.Select(e => e.ChampionId), Is.EqualTo(new[] { "Garen" }));

        await _repo.UpdateEntryAsync(darius.Id, 9, ChampionPriority.Pocket);
        var updated = (await _repo.GetGroupsAsync())[0].Entries.Single();
        Assert.That(updated.Proficiency, Is.EqualTo(5), "clamped to 0-5");
        Assert.That(updated.Priority, Is.EqualTo(ChampionPriority.Pocket));
    }

    [Test]
    public async Task Deleting_a_group_removes_its_entries_but_keeps_builds()
    {
        var top = (await _repo.GetGroupsAsync())[0];
        await _repo.AddEntryAsync(top.Id, "Darius", 5, ChampionPriority.Main);
        await _repo.SaveBuildAsync(new Build { ChampionId = "Darius", Name = "Standard" });
        await _repo.DeleteGroupAsync(top.Id);
        Assert.That((await _repo.GetGroupsAsync()).SelectMany(g => g.Entries), Is.Empty);
        Assert.That(await _repo.GetBuildsAsync("Darius"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Builds_round_trip_runes_items_spells_and_skills()
    {
        var build = new Build
        {
            ChampionId = "Ahri",
            Name = "Standard",
            Role = Position.Middle,
            GameVersion = "16.23.1",
            Runes = new RunePageData { PrimaryStyleId = 8100, SubStyleId = 8200, PrimaryPerks = [8112, 8139, 8140, 8135], SubPerks = [8226, 8237], Shards = [5008, 5008, 5011] },
            Items = new ItemSetData { Blocks = [new ItemBlockData { Name = "Start", Items = ["1056", "2003", "2003"] }] },
            SummonerSpells = ["SummonerFlash", "SummonerDot"],
            SkillOrder = "QWEQQRQWQWRWWEEREE",
            Notes = "notes",
        };
        build.Id = await _repo.SaveBuildAsync(build);
        Assert.That(build.Id, Is.GreaterThan(0));

        build.Name = "Renamed";
        build.Items.Blocks[0].Items.Add("1001");
        await _repo.SaveBuildAsync(build);

        var loaded = (await _repo.GetBuildsAsync("Ahri")).Single();
        Assert.That(loaded.Name, Is.EqualTo("Renamed"));
        Assert.That(loaded.Runes.PrimaryPerks, Is.EqualTo(build.Runes.PrimaryPerks));
        Assert.That(loaded.Runes.SubPerks, Is.EqualTo(build.Runes.SubPerks));
        Assert.That(loaded.Runes.Shards, Is.EqualTo(build.Runes.Shards));
        Assert.That(loaded.Items.Blocks.Single().Items, Is.EqualTo(new[] { "1056", "2003", "2003", "1001" }));
        Assert.That(loaded.SummonerSpells, Is.EqualTo(build.SummonerSpells));
        Assert.That(loaded.SkillOrder, Is.EqualTo(build.SkillOrder));
        Assert.That(loaded.Role, Is.EqualTo(Position.Middle));
    }

    [Test]
    public async Task One_matchup_per_pair_is_kept_and_counts_are_reported()
    {
        var first = await _repo.SetMatchupAsync("Ahri", "Fizz", MatchupKind.GoodAgainst, "first");
        var second = await _repo.SetMatchupAsync("Ahri", "Fizz", MatchupKind.WeakAgainst);
        Assert.That(second.Id, Is.EqualTo(first.Id));
        var stored = (await _repo.GetMatchupsAsync("Ahri")).Single();
        Assert.That(stored.Kind, Is.EqualTo(MatchupKind.WeakAgainst));
        Assert.That(stored.Note, Is.EqualTo("first"), "note kept when not supplied");

        await _repo.SaveBuildAsync(new Build { ChampionId = "Ahri" });
        var counts = await _repo.GetChampionCountsAsync();
        Assert.That(counts["Ahri"], Is.EqualTo((1, 1)));
    }

    [Test]
    public async Task Backup_export_and_import_round_trip()
    {
        var groups = await _repo.GetGroupsAsync();
        await _repo.AddEntryAsync(groups[2].Id, "Ahri", 5, ChampionPriority.Main);
        await _repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Standard", SkillOrder = "QWE" });
        await _repo.SetMatchupAsync("Ahri", "Veigar", MatchupKind.GoodAgainst, "cage");
        await _repo.SaveProfileAsync("Ahri", "charm from fog", ["Pick", "Roam", "pick"]);

        var service = new BackupService(_repo, _paths, NullLogger<BackupService>.Instance);
        using var ms = new MemoryStream();
        await service.ExportAsync(ms, "16.23.1");

        // Wipe and change things, then import.
        foreach (var g in await _repo.GetGroupsAsync()) await _repo.DeleteGroupAsync(g.Id);
        await _repo.SetMatchupAsync("Zed", "Lux", MatchupKind.GoodAgainst);

        ms.Position = 0;
        var backup = await BackupService.ReadAsync(ms);
        await service.ImportAsync(backup, "16.23.1");

        var restored = await _repo.GetGroupsAsync();
        Assert.That(restored.Select(g => g.Name), Is.EqualTo(new[] { "Top", "Jungle", "Middle", "Bottom", "Support" }));
        Assert.That(restored[2].Entries.Single().ChampionId, Is.EqualTo("Ahri"));
        Assert.That((await _repo.GetBuildsAsync("Ahri")).Single().SkillOrder, Is.EqualTo("QWE"));
        Assert.That((await _repo.GetMatchupsAsync()).Select(m => m.OpponentId), Is.EqualTo(new[] { "Veigar" }));
        var profile = await _repo.GetProfileAsync("Ahri");
        Assert.That(profile.Tags, Is.EqualTo(new[] { "Pick", "Roam" }), "tags de-duplicated case-insensitively");
        Assert.That(Directory.EnumerateFiles(_paths.BackupDirectory, "before-import-*.json"), Is.Not.Empty, "safety backup written");
    }

    [Test]
    public async Task One_default_build_per_champion_and_role()
    {
        var mid1 = await _repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Mid A", Role = Position.Middle });
        var mid2 = await _repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Mid B", Role = Position.Middle });
        var any = await _repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Any", Role = null });
        var lux = await _repo.SaveBuildAsync(new Build { ChampionId = "Lux", Name = "Lux mid", Role = Position.Middle });
        await _repo.SetDefaultBuildAsync(mid1, true);
        await _repo.SetDefaultBuildAsync(any, true);
        await _repo.SetDefaultBuildAsync(lux, true);
        await _repo.SetDefaultBuildAsync(mid2, true);

        var ahri = (await _repo.GetBuildsAsync("Ahri")).ToDictionary(b => b.Id);
        Assert.That(ahri[mid1].IsDefault, Is.False, "replaced by Mid B");
        Assert.That(ahri[mid2].IsDefault, Is.True);
        Assert.That(ahri[any].IsDefault, Is.True, "the any-role default is separate");
        Assert.That((await _repo.GetBuildsAsync("Lux")).Single().IsDefault, Is.True, "other champions are untouched");

        await _repo.SetDefaultBuildAsync(mid2, false);
        Assert.That((await _repo.GetBuildsAsync("Ahri")).Count(b => b.IsDefault), Is.EqualTo(1));
        Assert.That(await _repo.GetAllBuildsAsync(), Has.Count.EqualTo(4));

        var backup = await _repo.ExportAsync("16.23.1");
        await _repo.ImportAsync(backup);
        Assert.That((await _repo.GetBuildsAsync("Ahri")).Single(b => b.IsDefault).Name, Is.EqualTo("Any"), "kept through backup and restore");
    }

    [Test]
    public async Task Matchups_are_kept_per_role()
    {
        var any = await _repo.SetMatchupAsync("Pantheon", "Darius", MatchupKind.GoodAgainst, "general");
        var top = await _repo.SetMatchupAsync("Pantheon", "Darius", MatchupKind.WeakAgainst, "top", Position.Top);
        Assert.That(top.Id, Is.Not.EqualTo(any.Id));
        var again = await _repo.SetMatchupAsync("Pantheon", "Darius", MatchupKind.WeakAgainst, null, Position.Top);
        Assert.That(again.Id, Is.EqualTo(top.Id));
        Assert.That((await _repo.GetMatchupsAsync("Pantheon")).Select(m => (m.Role, m.Note)), Is.EquivalentTo(new (Position?, string)[] { (null, "general"), (Position.Top, "top") }));

        Assert.That(await _repo.SetMatchupRoleAsync(top.Id, null), Is.False, "all-roles matchup already exists");
        Assert.That(await _repo.SetMatchupRoleAsync(top.Id, Position.Support), Is.True);
        Assert.That((await _repo.GetMatchupsAsync("Pantheon")).Single(m => m.Id == top.Id).Role, Is.EqualTo(Position.Support));
    }

    [Test]
    public async Task Reading_a_file_that_is_not_a_backup_fails_clearly()
    {
        using var ms = new MemoryStream("{\"hello\": 1}"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.ReadAsync(ms));
        using var bad = new MemoryStream("not json"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => BackupService.ReadAsync(bad));
    }

    [Test]
    public async Task Automatic_backups_run_at_most_daily()
    {
        var service = new BackupService(_repo, _paths, NullLogger<BackupService>.Instance);
        Assert.That(await service.RunAutomaticBackupAsync("16.23.1"), Is.Not.Null);
        Assert.That(await service.RunAutomaticBackupAsync("16.23.1"), Is.Null);
    }

    [Test]
    public async Task Shared_roster_imports_as_a_new_roster_or_merges_without_duplicates()
    {
        // Mine: Ahri in Middle with a build.
        var groups = await _repo.GetGroupsAsync();
        await _repo.AddEntryAsync(groups.Single(g => g.Role == Position.Middle).Id, "Ahri", 3, ChampionPriority.Secondary);
        await _repo.SaveBuildAsync(new Build { ChampionId = "Ahri", Name = "Standard", SkillOrder = "QWE" });

        var shared = new Core.Rules.SharedRosterFile
        {
            FileKind = Core.Rules.SharedRosterFile.Kind,
            Name = "Clash",
            IncludesRatings = true,
            Groups =
            [
                new() { Name = "Middle", Role = Position.Middle, Entries = [new() { ChampionId = "ahri", Proficiency = 5, Priority = ChampionPriority.Main }, new() { ChampionId = "Syndra", Proficiency = 4 }] },
                new() { Name = "Fun picks", Entries = [new() { ChampionId = "Teemo" }, new() { ChampionId = "NotAChampion" }] },
            ],
            Builds =
            [
                new Build { ChampionId = "Ahri", Name = "Standard", SkillOrder = "QWE" }, // same as mine
                new Build { ChampionId = "Ahri", Name = "vs AD", SkillOrder = "QEW" },
            ],
        };
        var known = new[] { "Ahri", "Syndra", "Teemo" };
        string? Canonical(string id) => known.FirstOrDefault(k => string.Equals(k, id, StringComparison.OrdinalIgnoreCase));

        // As a new roster.
        var result = await _repo.ImportSharedRosterAsync(shared, null, "Clash", includeBuilds: true, Canonical);
        Assert.That((await _repo.GetRostersAsync()).Select(r => r.Name), Is.EqualTo(new[] { RosterRepository.DefaultRosterName, "Clash" }));
        var clash = await _repo.GetGroupsAsync(result.RosterId);
        Assert.That(clash.Select(g => g.Name), Is.EqualTo(new[] { "Middle", "Fun picks" }));
        var ahri = clash[0].Entries.First();
        Assert.That((ahri.ChampionId, ahri.Proficiency, ahri.Priority), Is.EqualTo(("Ahri", 5, ChampionPriority.Main)), "ids fixed to the patch's spelling; ratings kept");
        Assert.That(clash[0].Entries[1].Priority, Is.EqualTo(ChampionPriority.Secondary), "missing priority: Secondary");
        Assert.That(result.ChampionsSkipped, Is.EqualTo(1));
        Assert.That(result.BuildsAdded, Is.EqualTo(1));
        Assert.That(result.BuildsAlreadyThere, Is.EqualTo(1));
        var builds = await _repo.GetBuildsAsync("Ahri");
        Assert.That(builds.Select(b => b.Name), Is.EqualTo(new[] { "Standard", "vs AD" }));
        Assert.That(builds.Any(b => b.IsDefault), Is.False);

        // Merged into my roster: Middle gets Syndra (Ahri is already there), "Fun picks" is new; builds aren't added twice.
        var mine = (await _repo.GetRostersAsync())[0].Id;
        var merged = await _repo.ImportSharedRosterAsync(shared, mine, "ignored", includeBuilds: true, Canonical);
        Assert.That(merged.RosterId, Is.EqualTo(mine));
        Assert.That(merged.PlacementsAdded, Is.EqualTo(2), "Syndra and Teemo");
        Assert.That(merged.GroupsAdded, Is.EqualTo(1));
        Assert.That(merged.BuildsAdded, Is.EqualTo(0));
        var middle = (await _repo.GetGroupsAsync(mine)).Single(g => g.Name == "Middle");
        Assert.That(middle.Entries.Select(e => e.ChampionId), Is.EqualTo(new[] { "Ahri", "Syndra" }));
        Assert.That(middle.Entries[0].Proficiency, Is.EqualTo(3), "my existing placement isn't changed");
        Assert.That((await _repo.GetRostersAsync()).Count, Is.EqualTo(2), "no new roster when merging");
    }

    [Test]
    public async Task Backups_carry_my_history_and_restoring_replaces_it()
    {
        var prefs = new PreferencesStore(new Factory(_paths.DatabasePath), _repo, NullLogger<PreferencesStore>.Instance);
        var service = new BackupService(_repo, _paths, NullLogger<BackupService>.Instance, prefs);
        var me = new RosterControl.Core.GameData.RiotAccount("euw1", "puuid-me", "Me", "EUW");
        var t = new DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
        prefs.Set<RosterControl.Core.GameData.RiotAccount?>("riot.account", me);
        prefs.Set("riot.region", "euw1");
        prefs.Set("riot.rankHistory", new List<RosterControl.Core.Rules.RankSnapshot>
        {
            new("puuid-me", "RANKED_SOLO_5x5", "GOLD", "II", 40, 10, 8, t),
            new("puuid-me", "RANKED_SOLO_5x5", "GOLD", "II", 62, 11, 8, t.AddHours(1)),
        });
        prefs.Set("ui.language", "fr-FR");
        using var ms = new MemoryStream();
        await service.ExportAsync(ms, "16.23.1");
        ms.Position = 0;
        var backup = await BackupService.ReadAsync(ms);
        Assert.That(backup.History!.Keys, Is.EquivalentTo(new[] { "riot.account", "riot.region", "riot.rankHistory" }), "no goals set; settings stay out");
        Assert.That(BackupService.HistorySummary(backup), Is.EqualTo(("Me#EUW", 2, 0)));

        // Another account, its history and goals, and a different language on the device: restoring replaces the
        // history (goals the backup doesn't have go too) and leaves the settings alone.
        prefs.Set<RosterControl.Core.GameData.RiotAccount?>("riot.account", new("na1", "puuid-other", "Other", "NA1"));
        prefs.Set("riot.region", "na1");
        prefs.Set("riot.rankHistory", new List<RosterControl.Core.Rules.RankSnapshot> { new("puuid-other", "RANKED_SOLO_5x5", "IRON", "IV", 0, 1, 1, t) });
        prefs.SetJson("riot.goals", "[{\"Puuid\":\"puuid-other\"}]");
        prefs.Set("ui.language", "ko-KR");
        await service.ImportAsync(backup, "16.23.1");

        Assert.That(prefs.Get<RosterControl.Core.GameData.RiotAccount?>("riot.account", null), Is.EqualTo(me));
        Assert.That(prefs.Get("riot.region", ""), Is.EqualTo("euw1"));
        Assert.That(prefs.Get("riot.rankHistory", new List<RosterControl.Core.Rules.RankSnapshot>()).Select(s => s.Lp), Is.EqualTo(new[] { 40, 62 }));
        Assert.That(prefs.GetJson("riot.goals"), Is.Null);
        Assert.That(prefs.Get("ui.language", ""), Is.EqualTo("ko-KR"));

        // Saved to the database, not only in memory: a fresh store reads the same.
        var reread = new PreferencesStore(new Factory(_paths.DatabasePath), _repo, NullLogger<PreferencesStore>.Instance);
        Assert.That((reread.GetJson("riot.goals"), reread.Get("riot.region", "")), Is.EqualTo(((string?)null, "euw1")));
    }

    [Test]
    public async Task A_backup_without_my_history_leaves_the_devices_alone()
    {
        var prefs = new PreferencesStore(new Factory(_paths.DatabasePath), _repo, NullLogger<PreferencesStore>.Instance);
        var service = new BackupService(_repo, _paths, NullLogger<BackupService>.Instance, prefs);
        // Made with no Riot account linked: no history in it.
        using var ms = new MemoryStream();
        await service.ExportAsync(ms, "16.23.1");
        ms.Position = 0;
        var backup = await BackupService.ReadAsync(ms);
        Assert.That((backup.History, BackupService.HistorySummary(backup)), Is.EqualTo(((Dictionary<string, System.Text.Json.JsonElement>?)null, ((string, int, int)?)null)));

        prefs.Set("riot.region", "kr");
        prefs.SetJson("riot.rankHistory", "[]");
        await service.ImportAsync(backup, "16.23.1");
        Assert.That((prefs.Get("riot.region", ""), prefs.GetJson("riot.rankHistory")), Is.EqualTo(("kr", "[]")));

        // Backups from before 1.17 (no "history"), and ones with members this version doesn't know, still read: the
        // same rule lets versions before 1.17 read backups that have My history.
        var json = """{"application":"Roster Control","schemaVersion":1,"exportedAt":"2026-01-01T00:00:00Z","groups":[],"profiles":[],"matchups":[],"builds":[],"somethingNewer":{"a":1}}""";
        var old = await BackupService.ReadAsync(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.That(old.History, Is.Null);
    }

    [Test]
    public async Task Tier_lists_save_rank_each_champion_once_and_come_back_in_order()
    {
        Assert.That(await _repo.GetTierListsAsync(), Is.Empty, "none until the user makes one");
        var mid = await _repo.AddTierListAsync("Mid tiers", Position.Middle);
        var fun = await _repo.AddTierListAsync("  ", null);
        Assert.That(mid.Tiers.Select(t => t.Name), Is.EqualTo(new[] { "S", "A", "B", "C", "D" }));
        Assert.That(fun.Name, Is.EqualTo("Tier list"), "a blank name gets the default");

        mid.Tiers[0].Champions.AddRange(["Ahri", "Syndra"]);
        mid.Tiers[1].Champions.AddRange(["ahri", "Orianna", ""]); // Ahri is already in S
        mid.Tiers[2].Name = new string('B', 100);
        mid.Tiers[3].Color = "red";
        mid.Tiers.Add(new TierData { Name = "F", Color = "#B98CFF", Champions = ["Teemo"] });
        Assert.That(await _repo.SaveTierListAsync(mid), Is.True);
        Assert.That(await _repo.SaveTierListAsync(new TierList { Id = 999 }), Is.False, "a deleted list isn't recreated");

        var lists = await _repo.GetTierListsAsync();
        Assert.That(lists.Select(l => l.Name), Is.EqualTo(new[] { "Mid tiers", "Tier list" }));
        var saved = lists[0];
        Assert.That(saved.Role, Is.EqualTo(Position.Middle));
        Assert.That(saved.Tiers.Select(t => t.Champions.Count), Is.EqualTo(new[] { 2, 1, 0, 0, 0, 1 }));
        Assert.That(saved.Tiers[1].Champions, Is.EqualTo(new[] { "Orianna" }), "each champion once: the first placement wins");
        Assert.That(saved.Tiers[2].Name, Has.Length.EqualTo(RosterRepository.TierNameLength));
        Assert.That(saved.Tiers[3].Color, Is.EqualTo("#8C99AD"), "colours must be #RRGGBB");

        await _repo.ReorderTierListsAsync([fun.Id, mid.Id]);
        Assert.That((await _repo.GetTierListsAsync()).Select(l => l.Id), Is.EqualTo(new[] { fun.Id, mid.Id }));

        // Delete and undo: back in its old place, with its tiers.
        Assert.That(await _repo.DeleteTierListAsync(fun.Id), Is.True);
        var restored = await _repo.RestoreTierListAsync(new TierList { Name = "Tier list", Tiers = [new TierData { Name = "S", Color = "#EE5A6F", Champions = ["Lux"] }] }, 0);
        lists = await _repo.GetTierListsAsync();
        Assert.That(lists.Select(l => l.Id), Is.EqualTo(new[] { restored.Id, mid.Id }));
        Assert.That(lists[0].Tiers.Single().Champions, Is.EqualTo(new[] { "Lux" }));
    }

    [Test]
    public async Task Tier_lists_are_in_backups_and_older_backups_leave_them_alone()
    {
        var list = await _repo.AddTierListAsync("Fun picks", null);
        list.Tiers[0].Champions.Add("Teemo");
        await _repo.SaveTierListAsync(list);
        var service = new BackupService(_repo, _paths, NullLogger<BackupService>.Instance);
        using var ms = new MemoryStream();
        await service.ExportAsync(ms, "16.24.1");
        ms.Position = 0;
        var backup = await BackupService.ReadAsync(ms);
        Assert.That(backup.SchemaVersion, Is.EqualTo(1), "older versions still read it (they skip the tier lists)");

        await _repo.DeleteTierListAsync(list.Id);
        await _repo.AddTierListAsync("Made after the backup", Position.Top);
        await service.ImportAsync(backup, "16.24.1");
        var lists = await _repo.GetTierListsAsync();
        Assert.That(lists.Select(l => l.Name), Is.EqualTo(new[] { "Fun picks" }), "restoring replaces them");
        Assert.That(lists[0].Tiers[0].Champions, Is.EqualTo(new[] { "Teemo" }));

        // A backup from before tier lists (no "tierLists" at all) keeps the device's.
        backup.TierLists = null;
        await service.ImportAsync(backup, "16.24.1");
        Assert.That((await _repo.GetTierListsAsync()).Select(l => l.Name), Is.EqualTo(new[] { "Fun picks" }));
        // An empty list clears them.
        backup.TierLists = [];
        await service.ImportAsync(backup, "16.24.1");
        Assert.That(await _repo.GetTierListsAsync(), Is.Empty);
    }

    [Test]
    public async Task Counter_plan_answers_keep_their_order_notes_and_come_back_in_place()
    {
        var malphite = await _repo.AddCounterAnswerAsync(Position.Top, "Darius", "Malphite");
        var vayne = await _repo.AddCounterAnswerAsync(Position.Top, "Darius", "Vayne", "  Kite him  ");
        var ornn = await _repo.AddCounterAnswerAsync(Position.Top, "Darius", "Ornn");
        await _repo.AddCounterAnswerAsync(Position.Middle, "Darius", "Malphite");
        Assert.That((await _repo.AddCounterAnswerAsync(Position.Top, "Darius", "Malphite")).Id, Is.EqualTo(malphite.Id), "already there: the same one");

        var top = await _repo.GetCounterAnswersAsync(Position.Top);
        Assert.That(top.Select(a => a.ChampionId), Is.EqualTo(new[] { "Malphite", "Vayne", "Ornn" }), "added last");
        Assert.That(top[1].Note, Is.EqualTo("Kite him"), "trimmed");
        Assert.That((await _repo.GetCounterAnswersAsync()).Count, Is.EqualTo(4), "one per role");

        await _repo.ReorderCounterAnswersAsync([ornn.Id, malphite.Id, vayne.Id]);
        Assert.That(await _repo.UpdateCounterNoteAsync(ornn.Id, new string('x', 600)), Is.True);
        Assert.That(await _repo.UpdateCounterNoteAsync(ornn.Id, new string('x', 600)), Is.False, "no change, no write");
        top = await _repo.GetCounterAnswersAsync(Position.Top);
        Assert.That(top.Select(a => a.ChampionId), Is.EqualTo(new[] { "Ornn", "Malphite", "Vayne" }));
        Assert.That(top[0].Note, Has.Length.EqualTo(RosterRepository.CounterNoteLength));

        // Remove and undo: back at its old place with its note.
        Assert.That(await _repo.DeleteCounterAnswerAsync(malphite.Id), Is.True);
        await _repo.AddCounterAnswerAsync(Position.Top, "Darius", "Malphite", "Rush Thornmail", index: 1);
        top = await _repo.GetCounterAnswersAsync(Position.Top);
        Assert.That(top.Select(a => (a.ChampionId, a.SortOrder)), Is.EqualTo(new[] { ("Ornn", 0), ("Malphite", 1), ("Vayne", 2) }));
        Assert.That(top[1].Note, Is.EqualTo("Rush Thornmail"));
        Assert.That(await _repo.HasOwnDataAsync(), Is.True);
    }

    [Test]
    public async Task The_counter_plan_is_in_backups_and_older_backups_leave_it_alone()
    {
        await _repo.AddCounterAnswerAsync(Position.Top, "Darius", "Vayne", "Kite him");
        await _repo.AddCounterAnswerAsync(Position.Top, "Darius", "Malphite");
        var service = new BackupService(_repo, _paths, NullLogger<BackupService>.Instance);
        using var ms = new MemoryStream();
        await service.ExportAsync(ms, "16.24.1");
        ms.Position = 0;
        var backup = await BackupService.ReadAsync(ms);
        Assert.That(backup.SchemaVersion, Is.EqualTo(1), "older versions still read it (they skip the plan)");
        Assert.That(backup.CounterPlan!.Select(a => a.ChampionId), Is.EqualTo(new[] { "Vayne", "Malphite" }));

        await _repo.AddCounterAnswerAsync(Position.Support, "Lux", "Blitzcrank");
        await service.ImportAsync(backup, "16.24.1");
        var plan = await _repo.GetCounterAnswersAsync();
        Assert.That(plan.Select(a => (a.Role, a.EnemyId, a.ChampionId, a.Note)),
            Is.EqualTo(new[] { (Position.Top, "Darius", "Vayne", "Kite him"), (Position.Top, "Darius", "Malphite", "") }), "restoring replaces it");

        backup.CounterPlan = null;
        await service.ImportAsync(backup, "16.24.1");
        Assert.That((await _repo.GetCounterAnswersAsync()).Count, Is.EqualTo(2), "a backup from before the plan keeps the device's");
        backup.CounterPlan = [];
        await service.ImportAsync(backup, "16.24.1");
        Assert.That(await _repo.GetCounterAnswersAsync(), Is.Empty, "an empty plan clears it");
    }
}
