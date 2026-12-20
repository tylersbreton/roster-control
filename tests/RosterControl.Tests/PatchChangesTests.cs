using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.Tests;

/// <summary>Champion changes between patches: the comparison, the file format, the app's client and the meta movement.</summary>
public class PatchChangesTests
{
    private const string Worker = "https://meta.example/";

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private string _root = "";
    private AppPaths _paths = null!;
    private FakeHttp _http = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "rostercontrol-patch-tests-" + Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(_root);
        _http = new FakeHttp();
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    // ---- PatchDiff ----

    private static AbilityFormula Formula(double[] values, params StatRatio[] ratios) => new(values, ratios, null, false, null);

    private static ChampionSnapshot Snap(
        Dictionary<string, double>? stats = null,
        Dictionary<char, IReadOnlyList<AbilityValue>>? values = null,
        Dictionary<char, SpellBasics>? basics = null) =>
        new(stats ?? [], values ?? [], basics ?? []);

    [Test]
    public void Same_numbers_are_no_change()
    {
        var snap = Snap(new() { ["armor"] = 21 }, new() { ['Q'] = [new("Total damage", "40/65/90")] }, new() { ['Q'] = new([7, 7], [55, 65]) });
        Assert.That(PatchDiff.Compare("Ahri", snap, snap), Is.Null);
    }

    [Test]
    public void Higher_stats_are_buffs_and_rounding_noise_is_ignored()
    {
        var change = PatchDiff.Compare("Ahri",
            Snap(new() { ["armor"] = 21, ["health"] = 590, ["attackRange"] = 550 }),
            Snap(new() { ["armor"] = 19, ["health"] = 600, ["attackRange"] = 550.0001 }))!;

        Assert.That(change.Lines.Select(l => (l.Label, l.Direction)), Is.EquivalentTo(new[]
        {
            ("health", ChangeDirection.Buff),
            ("armor", ChangeDirection.Nerf),
        }));
        Assert.That(change.Lines.All(l => l.Kind == PatchChangeKinds.Stat && l.Slot == ""));
        Assert.That(change.Overall, Is.EqualTo(ChangeDirection.Adjusted), "one buff and one nerf");
        var armor = change.Lines.Single(l => l.Label == "armor");
        Assert.That((armor.From, armor.To), Is.EqualTo((new[] { 21.0 }, new[] { 19.0 })).Using<(IReadOnlyList<double>?, IReadOnlyList<double>?)>(
            (a, b) => a.Item1!.SequenceEqual(b.Item1!) && a.Item2!.SequenceEqual(b.Item2!)));
    }

    [Test]
    public void A_stat_missing_on_one_patch_is_skipped()
    {
        Assert.That(PatchDiff.Compare("Ahri", Snap(new() { ["attackDamagePerLevel"] = 3 }), Snap()), Is.Null);
    }

    [Test]
    public void Lower_cooldowns_and_costs_are_buffs_and_mixed_ones_adjusted()
    {
        var change = PatchDiff.Compare("Annie",
            Snap(basics: new() { ['W'] = new([8, 8, 8, 8, 8], [70, 80, 90, 100, 110]), ['E'] = new([14, 13, 12], [0, 0, 0]), ['R'] = new([120, 100, 80], [100, 100, 100]) }),
            Snap(basics: new() { ['W'] = new([8, 7.5, 7, 6.5, 6], [70, 80, 90, 100, 110]), ['E'] = new([13, 13, 13], [0, 0, 0]), ['R'] = new([120, 100, 80], [100, 110, 120]) }))!;

        Assert.That(change.Lines.Select(l => (l.Slot, l.Kind, l.Direction)), Is.EqualTo(new[]
        {
            ("W", PatchChangeKinds.Cooldown, ChangeDirection.Buff),
            ("E", PatchChangeKinds.Cooldown, ChangeDirection.Adjusted),
            ("R", PatchChangeKinds.Cost, ChangeDirection.Nerf),
        }), "the E cost of 0 on both patches is no line");
        Assert.That(change.Lines[0].To, Is.EqualTo(new[] { 8, 7.5, 7, 6.5, 6 }));
    }

    [Test]
    public void Ability_numbers_go_by_their_formula()
    {
        const int ap = 2;
        var change = PatchDiff.Compare("Ahri",
            Snap(values: new()
            {
                ['Q'] = [new("Total damage", "40/65/90 (+45% AP)", Formula([40, 65, 90], new StatRatio(ap, 0, [0.45])))],
                ['W'] = [new("Damage", "50/75", Formula([50, 75]))],
                ['E'] = [new("Cooldown reduction", "5", Formula([5]))],
            }),
            Snap(values: new()
            {
                ['Q'] = [new("Total damage", "35/60/85 (+45% AP)", Formula([35, 60, 85], new StatRatio(ap, 0, [0.45])))],
                ['W'] = [new("Damage", "50/75 (+30% AP)", Formula([50, 75], new StatRatio(ap, 0, [0.3])))],
                ['E'] = [new("Cooldown reduction", "4", Formula([4]))],
            }))!;

        Assert.That(change.Lines.Select(l => (l.Slot, l.Label, l.Direction)), Is.EqualTo(new[]
        {
            ("Q", "Total damage", ChangeDirection.Nerf),
            ("W", "Damage", ChangeDirection.Buff), // a new ratio
            ("E", "Cooldown reduction", ChangeDirection.Nerf), // "reduction": better higher, though it says cooldown
        }));
        Assert.That((change.Lines[0].Before, change.Lines[0].After), Is.EqualTo(("40/65/90 (+45% AP)", "35/60/85 (+45% AP)")));
    }

    [Test]
    public void Lower_is_better_labels_flip_the_direction()
    {
        Assert.That(PatchDiff.IsLowerBetter("Cast time"), Is.True);
        Assert.That(PatchDiff.IsLowerBetter("Self damage"), Is.True);
        Assert.That(PatchDiff.IsLowerBetter("Recharge time"), Is.True);
        Assert.That(PatchDiff.IsLowerBetter("Total damage"), Is.False);
        Assert.That(PatchDiff.IsLowerBetter("Cooldown reduction"), Is.False);
        Assert.That(PatchDiff.IsLowerBetter("Mana refund"), Is.False);

        Assert.That(PatchDiff.Direction(Formula([1.0]), Formula([0.75]), lowerIsBetter: true), Is.EqualTo(ChangeDirection.Buff));
        Assert.That(PatchDiff.Direction(Formula([1.0]), Formula([0.75]), lowerIsBetter: false), Is.EqualTo(ChangeDirection.Nerf));
    }

    [Test]
    public void Changes_both_ways_or_without_formulas_are_adjusted()
    {
        Assert.That(PatchDiff.Direction(Formula([40, 60]), Formula([50, 55]), false), Is.EqualTo(ChangeDirection.Adjusted));
        Assert.That(PatchDiff.Direction(null, Formula([50]), false), Is.EqualTo(ChangeDirection.Adjusted));
        Assert.That(PatchDiff.Direction(Formula([50]), Formula([50]), false), Is.EqualTo(ChangeDirection.Adjusted), "only the text changed");
        Assert.That(PatchDiff.Direction(Formula([50], new StatRatio(2, 0, [0.3])), Formula([50]), false), Is.EqualTo(ChangeDirection.Nerf), "a ratio removed");
        Assert.That(PatchDiff.Direction(new AbilityFormula([0.1], [], null, true, null), Formula([0.1]), false), Is.EqualTo(ChangeDirection.Adjusted), "percent became flat");
    }

    [Test]
    public void New_and_removed_numbers_are_adjusted_and_renames_skipped()
    {
        var change = PatchDiff.Compare("Zed",
            Snap(values: new()
            {
                ['E'] = [new("Slow", "20%"), new("Bonus damage", "65/90")],
                ['R'] = [new("Old name", "25% AD")],
            }),
            Snap(values: new()
            {
                ['E'] = [new("Slow", "20%"), new("Shadow damage", "10")],
                ['R'] = [new("New name", "25% AD")],
            }))!;

        Assert.That(change.Lines.Select(l => (l.Slot, l.Label, l.Before, l.After, l.Direction)), Is.EquivalentTo(new (string, string, string?, string?, ChangeDirection)[]
        {
            ("E", "Shadow damage", null, "10", ChangeDirection.Adjusted),
            ("E", "Bonus damage", "65/90", null, ChangeDirection.Adjusted),
        }));
    }

    [Test]
    public void Overall_is_a_buff_or_nerf_only_when_every_line_agrees()
    {
        var buff = PatchDiff.Compare("Annie", Snap(new() { ["health"] = 1, ["armor"] = 1 }), Snap(new() { ["health"] = 2, ["armor"] = 2 }))!;
        var nerf = PatchDiff.Compare("Annie", Snap(new() { ["health"] = 2, ["armor"] = 2 }), Snap(new() { ["health"] = 1, ["armor"] = 1 }))!;
        Assert.That((buff.Overall, nerf.Overall), Is.EqualTo((ChangeDirection.Buff, ChangeDirection.Nerf)));
    }

    [Test]
    public void Series_text()
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        Assert.That(PatchDiff.Series([7, 7, 7], c), Is.EqualTo("7"));
        Assert.That(PatchDiff.Series([8, 7.5, 7.125], c), Is.EqualTo("8/7.5/7.13"));
    }

    // ---- Game files ----

    [Test]
    public void Cooldowns_and_costs_come_from_the_game_files_starting_at_rank_one()
    {
        using var doc = Fixtures.Load(Path.Combine("cdragon", "Ahri.bin.json"));
        var basics = AbilityCalculations.Basics(doc.RootElement);

        Assert.That(basics.Keys, Is.EquivalentTo(new[] { 'Q', 'W', 'E', 'R' }));
        Assert.That(basics['Q'].Cooldown, Has.Count.EqualTo(5).And.All.GreaterThan(0));
        Assert.That(basics['Q'].Cost, Has.Count.EqualTo(5).And.All.GreaterThan(0));
        Assert.That(basics['R'].Cooldown, Has.Count.EqualTo(3).And.Ordered.Descending);
    }

    [Test]
    public void Nulls_where_numbers_belong_do_not_stop_the_parse()
    {
        using var doc = Fixtures.Load(Path.Combine("cdragon", "Ahri.bin.json"));
        var text = doc.RootElement.GetRawText();
        // Real game files sometimes hold null for a number (e.g. "mCeiling": null).
        var withNulls = System.Text.RegularExpressions.Regex.Replace(text, "\"mCoefficient\":\\s*[0-9.eE+-]+", "\"mCoefficient\": null", default, TimeSpan.FromSeconds(5));
        withNulls = System.Text.RegularExpressions.Regex.Replace(withNulls, "(\"cooldownTime\":\\s*\\[)\\s*[0-9.eE+-]+", "$1null", default, TimeSpan.FromSeconds(5));
        Assert.That(withNulls, Is.Not.EqualTo(text), "the fixture has numbers to replace");
        using var broken = JsonDocument.Parse(withNulls);

        Assert.DoesNotThrow(() => AbilityCalculations.Parse(broken.RootElement));
        Assert.DoesNotThrow(() => AbilityCalculations.Basics(broken.RootElement));
        Assert.That(AbilityCalculations.Parse(broken.RootElement)['Q'], Is.Not.Empty);
    }

    // ---- File format ----

    private static PatchChanges Sample(string patch = "16.24") => new(patch, "16.23", new DateTimeOffset(2026, 12, 10, 3, 0, 0, TimeSpan.Zero),
    [
        new("Ahri", ChangeDirection.Nerf,
        [
            new("", PatchChangeKinds.Stat, "armor", null, null, [21], [19], ChangeDirection.Nerf),
            new("Q", PatchChangeKinds.Value, "Total damage", "40/65", "35/60", null, null, ChangeDirection.Nerf),
        ]),
        new("Annie", ChangeDirection.Buff, [new("W", PatchChangeKinds.Cooldown, PatchChangeKinds.Cooldown, null, null, [8, 8], [8, 7], ChangeDirection.Buff)]),
    ]);

    [Test]
    public void The_file_format_round_trips()
    {
        var sample = Sample();
        var read = PatchChangesJson.Read(Encoding.UTF8.GetBytes(PatchChangesJson.Serialize(sample)))!;

        Assert.That((read.Patch, read.Previous, read.WrittenAt), Is.EqualTo((sample.Patch, sample.Previous, sample.WrittenAt)));
        Assert.That(read.Champions.Select(c => (c.Champion, c.Overall, c.Lines.Count)), Is.EqualTo(sample.Champions.Select(c => (c.Champion, c.Overall, c.Lines.Count))));
        var armor = read.For("ahri")!.Lines[0];
        Assert.That((armor.Slot, armor.Kind, armor.Label, armor.From![0], armor.To![0], armor.Before), Is.EqualTo(("", "stat", "armor", 21.0, 19.0, (string?)null)));
        Assert.That(read.For("Annie")!.Lines[0].To, Is.EqualTo(new[] { 8.0, 7.0 }));
        Assert.That(PatchChangesJson.Champion(sample.Champions[0]), Does.Contain("\"overall\":\"nerf\"").And.Not.Contain("\"before\":null"));
    }

    [Test]
    public void The_file_format_tolerates_unknown_and_missing_parts()
    {
        const string json = """
            {"format":9,"patch":"16.24","previous":"16.23","writtenAt":"not a date","extra":true,
             "champions":[
               {"champion":"Ahri","overall":"sideways","lines":[{"slot":"Q","kind":"value","label":"Damage","direction":"later"},{"kind":"value"}]},
               {"champion":"Annie","lines":[]},
               {"overall":"buff","lines":[{"kind":"stat","label":"armor"}]},
               null
             ]}
            """;
        var read = PatchChangesJson.Read(Encoding.UTF8.GetBytes(json))!;

        Assert.That(read.Champions.Select(c => c.Champion), Is.EqualTo(new[] { "Ahri" }), "no name or no lines: left out");
        Assert.That(read.Champions[0].Overall, Is.EqualTo(ChangeDirection.Adjusted));
        Assert.That(read.Champions[0].Lines.Single().Direction, Is.EqualTo(ChangeDirection.Adjusted));
        Assert.That(read.WrittenAt, Is.EqualTo(DateTimeOffset.MinValue));
        Assert.That(PatchChangesJson.Read("{}"u8), Is.Null);
    }

    // ---- The app's client ----

    private PatchChangesClient Client(Clock clock) =>
        new(new HttpClient(_http), _paths, NullLogger<PatchChangesClient>.Instance, clock, Worker);

    private const string Url = Worker + "v1/patch-changes?patch=16.24";

    [Test]
    public async Task The_client_caches_a_patch_and_reads_it_back_offline()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        _http.Json(Url, PatchChangesJson.Serialize(Sample()));

        var first = await Client(clock).GetAsync("16.24", false, CancellationToken.None);
        Assert.That(first!.Champions, Has.Count.EqualTo(2));
        Assert.That(File.Exists(Path.Combine(_paths.CacheDirectory, "patch-changes", "16.24.json")));

        var client = Client(clock);
        _http.Offline = true;
        var again = await client.GetAsync("16.24", false, CancellationToken.None);
        Assert.That(again!.Champions, Has.Count.EqualTo(2), "a fresh saved file is used without asking");
        Assert.That(_http.Count("patch-changes"), Is.EqualTo(1));

        var forced = await client.GetAsync("16.24", true, CancellationToken.None);
        Assert.That(forced!.Champions, Has.Count.EqualTo(2), "offline: the saved file still counts");
    }

    [Test]
    public async Task Item_rune_and_spell_changes_come_in_the_app_language_and_are_kept_on_disk()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        _http.Json(Url, PatchChangesJson.Serialize(Sample()));
        var others = new NextPatch("16.24", "16.23", "16.24", "16.23", clock.GetUtcNow(), clock.GetUtcNow(),
            [new NextEntry(NextKind.Item, "6662", "Gantelet de glace éternelle", null, NextStatus.Changed, ChangeDirection.Buff, [])]);
        _http.Json(Worker + "v1/patch-items?patch=16.24&lang=fr_fr", NextPatchJson.Serialize(others));

        var client = Client(clock);
        client.Locale = () => "fr_fr";
        var changes = await client.GetAsync("16.24", false, CancellationToken.None);
        Assert.That(changes!.Others!.Entries.Single().Name, Is.EqualTo("Gantelet de glace éternelle"));
        Assert.That(changes.Champions, Has.Count.EqualTo(2));
        Assert.That(File.Exists(Path.Combine(_paths.CacheDirectory, "patch-changes", "16.24.fr_fr.items.json")));

        _http.Offline = true;
        var again = Client(clock);
        again.Locale = () => "fr_fr";
        Assert.That((await again.GetAsync("16.24", false, CancellationToken.None))!.Others!.Entries, Has.Count.EqualTo(1), "read back from disk");
        again.Locale = () => "ko_kr";
        var korean = await again.GetAsync("16.24", false, CancellationToken.None);
        Assert.That((korean!.Champions.Count, korean.Others), Is.EqualTo((2, (NextPatch?)null)), "another language isn't saved: champions only");
    }

    [Test]
    public async Task A_patch_the_server_does_not_have_is_asked_again_after_half_an_hour()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var client = Client(clock);

        Assert.That(await client.GetAsync("16.24", false, CancellationToken.None), Is.Null);
        Assert.That(await client.GetAsync("16.24", false, CancellationToken.None), Is.Null);
        Assert.That(_http.Count("patch-changes"), Is.EqualTo(1));

        clock.Now += TimeSpan.FromMinutes(31);
        _http.Json(Url, PatchChangesJson.Serialize(Sample()));
        Assert.That(await client.GetAsync("16.24", false, CancellationToken.None), Is.Not.Null);
        Assert.That(_http.Count("patch-changes"), Is.EqualTo(2));
    }

    [Test]
    public async Task Known_changes_are_kept_for_twelve_hours()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var client = Client(clock);
        _http.Json(Url, PatchChangesJson.Serialize(Sample()));

        await client.GetAsync("16.24", false, CancellationToken.None);
        clock.Now += TimeSpan.FromHours(11);
        await client.GetAsync("16.24", false, CancellationToken.None);
        Assert.That(_http.Count("patch-changes"), Is.EqualTo(1));

        clock.Now += TimeSpan.FromHours(2);
        File.SetLastWriteTimeUtc(Path.Combine(_paths.CacheDirectory, "patch-changes", "16.24.json"), DateTime.UtcNow.AddHours(-13));
        await client.GetAsync("16.24", false, CancellationToken.None);
        Assert.That(_http.Count("patch-changes"), Is.EqualTo(2));
    }

    [Test]
    public async Task Bad_patch_names_and_answers_for_another_patch_are_refused()
    {
        var client = Client(new Clock(DateTimeOffset.UtcNow));
        Assert.That(await client.GetAsync("../x", false, CancellationToken.None), Is.Null);
        Assert.That(await client.GetAsync("latest", false, CancellationToken.None), Is.Null);
        Assert.That(_http.Requests, Is.Empty);

        _http.Json(Url, PatchChangesJson.Serialize(Sample("16.23")));
        Assert.That(await client.GetAsync("16.24", false, CancellationToken.None), Is.Null);
        Assert.That(Directory.Exists(Path.Combine(_paths.CacheDirectory, "patch-changes")), Is.False);

        Assert.That(PatchChangesClient.IsPatch("16.24"), Is.True);
        Assert.That(PatchChangesClient.IsPatch("16.24.1"), Is.False);
    }

    // ---- Finding the patches ----

    private void Versions(string contentVersion, params string[] versions)
    {
        _http.Json(PatchChangesBuilder.CommunityDragon + "latest/content-metadata.json", JsonSerializer.Serialize(new { version = contentVersion }));
        _http.Json(PatchChangesBuilder.DataDragon + "api/versions.json", JsonSerializer.Serialize(versions));
    }

    [Test]
    public async Task The_newest_patch_and_the_one_before_it()
    {
        Versions("16.24.8418428+branch.releases-16-24.content.release", "16.24.2", "16.24.1", "16.23.1", "16.22.1");
        var patches = await new PatchChangesBuilder(new HttpClient(_http)).FindPatchesAsync(CancellationToken.None);
        Assert.That(patches, Is.EqualTo(new PatchChangesBuilder.Patches("16.24", "16.24.2", "16.23", "16.23.1")));
    }

    [Test]
    public async Task Nothing_while_Data_Dragon_has_not_caught_up()
    {
        Versions("16.25.1+branch.releases-16-25.content.release", "16.24.1", "16.23.1");
        Assert.That(await new PatchChangesBuilder(new HttpClient(_http)).FindPatchesAsync(CancellationToken.None), Is.Null);

        Versions("16.24.1+branch", "16.24.1");
        Assert.That(await new PatchChangesBuilder(new HttpClient(_http)).FindPatchesAsync(CancellationToken.None), Is.Null, "no earlier patch");
    }

    // ---- OP.GG movement ----

    private static MetaStat Stat(string champion, Position position, int games, double win, bool estimated = false) =>
        new(champion, position, games, win, 0.05, 0.02, 0.9, estimated);

    private static MetaDay Day(int day, string patch, params MetaStat[] stats) =>
        new(new DateOnly(2026, 12, day), patch, DateTimeOffset.UnixEpoch, stats, []);

    [Test]
    public void Meta_compares_the_last_day_of_the_previous_patch_with_the_newest_day()
    {
        var history = new MetaHistory(
        [
            Day(1, "16.23", Stat("Ahri", Position.Middle, 9000, 0.53)),
            Day(2, "16.23", Stat("Ahri", Position.Middle, 10000, 0.52), Stat("Ahri", Position.Support, 50, 0.4, estimated: true)),
            Day(3, "16.24", Stat("Ahri", Position.Middle, 500, 0.40)),
        ], null);

        Assert.That(PatchMeta.For(history, "16.24", "16.23"), Is.Null, "one day of the new patch is too early");
        Assert.That(PatchMeta.DaysOf(history, "16.24"), Is.EqualTo(1));

        history = new MetaHistory([.. history.Days, Day(4, "16.24", Stat("Ahri", Position.Middle, 4000, 0.50), Stat("Ahri", Position.Top, 900, 0.45))], null);
        var meta = PatchMeta.For(history, "16.24", "16.23")!;
        var move = meta.For("ahri", Position.Middle)!;

        Assert.That((meta.Days, move.Before.WinRate, move.After.WinRate), Is.EqualTo((2, 0.52, 0.50)));
        Assert.That(move.WinChange, Is.EqualTo(-0.02).Within(1e-9));
        Assert.That(move.IsBigDrop, Is.True);
        Assert.That(meta.For("Ahri", Position.Support), Is.Null, "estimated numbers are left out");
        Assert.That(meta.For("Ahri", Position.Top), Is.Null, "no numbers on the previous patch");
        Assert.That(meta.MainRole("Ahri"), Is.EqualTo(Position.Middle));
        Assert.That(PatchMeta.For(history, "16.24", "16.22"), Is.Null, "no day of the previous patch");
    }

    [Test]
    public void Small_drops_and_few_games_are_not_flagged()
    {
        MetaMove Move(double before, double after, int games) =>
            new(Position.Middle, Stat("Ahri", Position.Middle, 10000, before), Stat("Ahri", Position.Middle, games, after));

        Assert.That(Move(0.52, 0.505, 5000).IsBigDrop, Is.True, "exactly 1.5 points");
        Assert.That(Move(0.52, 0.51, 5000).IsBigDrop, Is.False);
        Assert.That(Move(0.52, 0.45, MetaMove.MinGamesToFlag - 1).IsBigDrop, Is.False);
        Assert.That(Move(0.50, 0.55, 5000).IsBigDrop, Is.False);
    }
}
