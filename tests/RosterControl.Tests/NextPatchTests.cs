using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.Tests;

/// <summary>The next-patch preview: text and item comparison, history across test builds, the file, the app's client and the job's downloads.</summary>
public class NextPatchTests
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
        _root = Path.Combine(Path.GetTempPath(), "rostercontrol-next-patch-tests-" + Guid.NewGuid().ToString("N"));
        _paths = new AppPaths(_root);
        _http = new FakeHttp();
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static readonly DateTimeOffset Day1 = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Day2 = Day1.AddDays(1);

    // ---- Words ----

    private static string Show(IEnumerable<WordPart> parts) => string.Concat(parts.Select(p => p.Kind switch
    {
        WordChange.Removed => $"[-{p.Text}]",
        WordChange.Added => $"[+{p.Text}]",
        _ => p.Text,
    }));

    [Test]
    public void Changed_words_are_grouped_removed_first_between_unchanged_ones()
    {
        Assert.That(Show(TextDiff.Words("Deals 50 magic damage.", "Deals 60 physical damage.")), Is.EqualTo("Deals [-50 magic][+60 physical] damage."));
        Assert.That(Show(TextDiff.Words("to the first enemy hit.", "to the first two enemies hit.")), Is.EqualTo("to the first [-enemy][+two enemies] hit."));
        Assert.That(Show(TextDiff.Words("Same text.", "Same text.")), Is.EqualTo("Same text."));
        Assert.That(Show(TextDiff.Words(null, "New.")), Is.EqualTo("[+New.]"));
        Assert.That(Show(TextDiff.Words("Gone.", null)), Is.EqualTo("[-Gone.]"));
    }

    [Test]
    public void Chinese_japanese_and_korean_text_is_compared_character_by_character()
    {
        Assert.That(Show(TextDiff.Words("造成50点魔法伤害", "造成60点物理伤害")), Is.EqualTo("造成[-50][+60]点[-魔法][+物理]伤害"));
        Assert.That(Show(TextDiff.Words("마법 피해를 입힙니다", "물리 피해를 입힙니다")), Is.EqualTo("[-마법][+물리] 피해를 입힙니다"));
    }

    [Test]
    public void Very_long_texts_are_shown_as_replaced()
    {
        var before = string.Join(" ", Enumerable.Repeat("a", TextDiff.MaxWords));
        var parts = TextDiff.Words(before, "b");
        Assert.That(parts.Select(p => p.Kind), Is.EqualTo(new[] { WordChange.Removed, WordChange.Added }));
    }

    [Test]
    public void Game_text_loses_its_markup_but_keeps_its_lines()
    {
        const string html = "<mainText><stats><attention>90</attention> Ability Power</stats><br><br><passive>Echo</passive>: deals&nbsp;100 <magicDamage>magic damage</magicDamage>.<li>One</li><li>Two</li></mainText>";
        Assert.That(NextPatchDiff.Plain(html, dropStats: true), Is.EqualTo("Echo: deals 100 magic damage.\n• One\n• Two"));
        Assert.That(NextPatchDiff.Plain(html, dropStats: false), Does.StartWith("90 Ability Power\n\nEcho"));
        Assert.That(NextPatchDiff.Plain(null, dropStats: false), Is.Empty);
    }

    // ---- Items, runes and spells ----

    private static string Desc(string stats, string text) => $"<mainText><stats>{stats}</stats><br><br>{text}</mainText>";

    [Test]
    public void An_items_stats_and_gold_are_numbers_and_the_rest_is_text()
    {
        var live = new ItemFacts("6655", "Luden's Echo", Desc("<attention>90</attention> Ability Power<br><attention>600</attention> Mana<br><attention>10%</attention> Move Speed", "Deals 100 damage."), 2750, null);
        var test = live with { Description = Desc("<attention>100</attention> Ability Power<br><attention>8%</attention> Move Speed<br><attention>20</attention> Ability Haste", "Deals 120 damage."), Gold = 2850 };
        var entry = NextPatchDiff.Item(live, test)!;
        Assert.That(entry.Status, Is.EqualTo(NextStatus.Changed));
        Assert.That(entry.Lines.Select(l => $"{l.Line.Label}: {l.Line.Before ?? "-"} → {l.Line.After ?? "-"} {l.Line.Direction}"), Is.EqualTo(new[]
        {
            "Ability Power: 90 → 100 Buff",
            "Mana: 600 → - Nerf",
            "Move Speed: 10% → 8% Nerf",
            "Ability Haste: - → 20 Buff",
            "gold: - → - Nerf",
        }));
        Assert.That(entry.Lines[^1].Line.Kind, Is.EqualTo(NextLineKinds.Gold));
        Assert.That((entry.Lines[^1].Line.From![0], entry.Lines[^1].Line.To![0]), Is.EqualTo((2750, 2850)));
        Assert.That((entry.Text!.Before, entry.Text.After), Is.EqualTo(("Deals 100 damage.", "Deals 120 damage.")), "stats left out of the text");
        Assert.That(entry.Overall, Is.EqualTo(ChangeDirection.Adjusted), "the text changed too");

        var cheaper = NextPatchDiff.Item(live, live with { Gold = 2700 })!;
        Assert.That((cheaper.Overall, cheaper.Text), Is.EqualTo((ChangeDirection.Buff, (NextText?)null)), "cheaper is better; same text isn't shown");
        Assert.That(NextPatchDiff.Item(live, live), Is.Null);
    }

    [Test]
    public void New_and_removed_items_are_listed_with_what_they_have()
    {
        var item = new ItemFacts("9001", "Lantern", Desc("<attention>60</attention> Ability Power", "Lights the way."), 2600, "https://icon");
        var added = NextPatchDiff.Item(null, item)!;
        Assert.That((added.Status, added.Icon, added.Text!.After), Is.EqualTo((NextStatus.New, "https://icon", "Lights the way.")));
        Assert.That(added.Lines.Select(l => (l.Line.Label, l.Line.After, l.Line.Direction)), Is.EqualTo(new[]
        {
            ("Ability Power", (string?)"60", ChangeDirection.Adjusted),
            ("gold", null, ChangeDirection.Adjusted),
        }));
        var removed = NextPatchDiff.Item(item, null)!;
        Assert.That((removed.Status, removed.Lines.Count, removed.Text!.Before), Is.EqualTo((NextStatus.Removed, 0, "Lights the way.")));
    }

    [Test]
    public void A_summoner_spells_cooldown_is_a_number()
    {
        var live = new TextFacts("SummonerFlash", "Flash", "Teleports a short distance.", 300, null);
        var entry = NextPatchDiff.Text(NextKind.Spell, live, live with { Cooldown = 280 })!;
        Assert.That(entry.Lines.Single().Line.Kind, Is.EqualTo(PatchChangeKinds.Cooldown));
        Assert.That((entry.Overall, entry.Text), Is.EqualTo((ChangeDirection.Buff, (NextText?)null)));
        Assert.That(NextPatchDiff.Text(NextKind.Spell, live, live), Is.Null);

        var reworded = NextPatchDiff.Text(NextKind.Rune, live, live with { Text = "Teleports a longer distance." })!;
        Assert.That((reworded.Overall, reworded.Text!.Changed), Is.EqualTo((ChangeDirection.Adjusted, true)));
    }

    [Test]
    public void Other_languages_take_their_names_and_text_and_keep_the_english_numbers()
    {
        var live = new ItemFacts("6655", "Luden's Echo", Desc("<attention>90</attention> Ability Power", "Deals 100 damage."), 2750, null);
        var english = NextPatchDiff.Item(live, live with { Description = Desc("<attention>100</attention> Ability Power", "Deals 120 damage.") })!;
        var korean = NextPatchDiff.Localize(english, "루덴의 메아리", Desc("<attention>90</attention> 주문력", "피해 100"), "루덴의 메아리", Desc("<attention>100</attention> 주문력", "피해 120"), dropStats: true);
        Assert.That((korean.Name, korean.Text!.Before, korean.Text.After), Is.EqualTo(("루덴의 메아리", "피해 100", "피해 120")));
        Assert.That(korean.Lines, Is.SameAs(english.Lines));
    }

    // ---- History across test builds ----

    private static NextLine Stat(string label, double from, double to) =>
        new(new PatchChangeLine("", PatchChangeKinds.Stat, label, null, null, [from], [to], to > from ? ChangeDirection.Buff : ChangeDirection.Nerf));

    private static NextPatch Preview(DateTimeOffset at, params NextEntry[] entries) =>
        new("17.1", "16.24", "17.1.1", "16.24.1", at, at, entries);

    private static NextEntry Champion(string id, params NextLine[] lines) =>
        new(NextKind.Champion, id, id, null, NextStatus.Changed, ChangeDirection.Adjusted, lines);

    [Test]
    public void Each_change_remembers_when_it_last_changed_and_what_it_was()
    {
        var first = NextPatchDiff.Merge(Preview(Day1,
            Champion("Ahri", Stat("health", 590, 570), Stat("armor", 21, 19)),
            Champion("Garen", Stat("armorPerLevel", 4.2, 4.5))), null, Day1);
        Assert.That(first.ChangedAt, Is.EqualTo(Day1));
        Assert.That(first.Find(NextKind.Champion, "Ahri")!.Lines.All(l => l.Updated is null), Is.True, "the first build has no history");

        // The next build: Ahri's health changes again, armor stays, a new line; Garen goes back to live.
        var second = NextPatchDiff.Merge(Preview(Day2,
            Champion("Ahri", Stat("health", 590, 580), Stat("armor", 21, 19), Stat("moveSpeed", 330, 335))), first, Day2);
        var ahri = second.Find(NextKind.Champion, "Ahri")!;
        Assert.That(ahri.Lines.Select(l => (l.Line.Label, l.Updated, l.WasTo?.Single())), Is.EqualTo(new[]
        {
            ("health", (DateTimeOffset?)Day2, (double?)570),
            ("armor", null, null),
            ("moveSpeed", Day2, null),
        }));
        var garen = second.Find(NextKind.Champion, "Garen")!;
        Assert.That(NextPatchDiff.IsReverted(garen), Is.True);
        Assert.That((garen.Lines.Single().Line.To!.Single(), garen.Lines.Single().WasTo!.Single()), Is.EqualTo((4.2, 4.5)), "back to live, and what the test server had");
        Assert.That(second.ChangedAt, Is.EqualTo(Day2));

        // A build that changes nothing keeps when the preview last changed.
        var third = NextPatchDiff.Merge(Preview(Day2.AddDays(1),
            Champion("Ahri", Stat("health", 590, 580), Stat("armor", 21, 19), Stat("moveSpeed", 330, 335))), second, Day2.AddDays(1));
        Assert.That(third.ChangedAt, Is.EqualTo(Day2));
        Assert.That(third.Find(NextKind.Champion, "Garen"), Is.Not.Null, "still listed as back to live");
        Assert.That(third.Find(NextKind.Champion, "Ahri")!.Lines[0].Updated, Is.EqualTo(Day2));

        // A new patch on the test server starts again.
        var next = NextPatchDiff.Merge(Preview(Day2) with { Patch = "17.2" }, third, Day2.AddDays(2));
        Assert.That((next.Entries.Count, next.ChangedAt), Is.EqualTo((0, Day2.AddDays(2))));
    }

    [Test]
    public void Text_changes_and_reverts_are_remembered_too()
    {
        NextEntry Rune(string? after) => new(NextKind.Rune, "8112", "Electrocute", null, NextStatus.Changed, ChangeDirection.Adjusted, [],
            after is null ? null : new NextText("Deals damage.", after));
        var first = NextPatchDiff.Merge(Preview(Day1, Rune("Deals more damage.")), null, Day1);
        var second = NextPatchDiff.Merge(Preview(Day2, Rune("Deals much more damage.")), first, Day2);
        Assert.That((second.Entries.Single().Text!.Updated, second.Entries.Single().Text!.Was), Is.EqualTo(((DateTimeOffset?)Day2, "Deals more damage.")));

        var third = NextPatchDiff.Merge(Preview(Day2.AddDays(1)), second, Day2.AddDays(1));
        var reverted = third.Entries.Single();
        Assert.That(NextPatchDiff.IsReverted(reverted), Is.True);
        Assert.That((reverted.Text!.After, reverted.Text.Was), Is.EqualTo(("Deals damage.", "Deals much more damage.")));
    }

    // ---- The file ----

    [Test]
    public void The_preview_file_reads_back_as_written()
    {
        var preview = NextPatchDiff.Merge(Preview(Day1,
            Champion("Ahri", Stat("health", 590, 570)),
            new NextEntry(NextKind.Item, "9001", "Lantern", "https://icon", NextStatus.New, ChangeDirection.Adjusted,
                [new NextLine(new PatchChangeLine("", NextLineKinds.Gold, "gold", null, null, null, [2600], ChangeDirection.Adjusted))],
                new NextText(null, "Lights the way."))), null, Day1);
        var second = NextPatchDiff.Merge(Preview(Day2, Champion("Ahri", Stat("health", 590, 580))), preview, Day2);
        var read = NextPatchJson.Read(Encoding.UTF8.GetBytes(NextPatchJson.Serialize(second)))!;
        Assert.That((read.Patch, read.Live, read.Build, read.LiveBuild, read.ChangedAt), Is.EqualTo(("17.1", "16.24", "17.1.1", "16.24.1", Day2)));
        var ahri = read.Find(NextKind.Champion, "Ahri")!;
        Assert.That((ahri.Lines[0].Updated, ahri.Lines[0].WasTo!.Single(), ahri.Lines[0].Line.Direction), Is.EqualTo(((DateTimeOffset?)Day2, 570.0, ChangeDirection.Nerf)));
        Assert.That(read.Entries, Has.Count.EqualTo(1), "a new item that left the test server is dropped");

        var withItem = NextPatchJson.Read(Encoding.UTF8.GetBytes(NextPatchJson.Serialize(preview)))!;
        var lantern = withItem.Find(NextKind.Item, "9001")!;
        Assert.That((lantern.Status, lantern.Icon, lantern.Text!.Before, lantern.Text.After), Is.EqualTo((NextStatus.New, "https://icon", (string?)null, "Lights the way.")));
    }

    [Test]
    public void An_unreadable_or_partial_file_is_tolerated()
    {
        Assert.That(NextPatchJson.Read("{}"u8.ToArray()), Is.Null);
        Assert.That(NextPatchJson.Read("not json"u8.ToArray()), Is.Null);
        var read = NextPatchJson.Read("""{"format":1,"patch":"17.1","live":"16.24","entries":[{"kind":"champion","id":"Ahri","name":"Ahri","status":"changed","lines":[{"label":"x"}]},{"kind":"wat"},null]}"""u8.ToArray());
        Assert.That(read!.Entries.Select(e => e.Id), Is.EqualTo(new[] { "Ahri" }));
    }

    // ---- The app's client ----

    private NextPatchClient Client(Clock clock, string locale = "default") =>
        new(new HttpClient(_http), _paths, NullLogger<NextPatchClient>.Instance, clock, Worker) { Locale = () => locale };

    private string Body => NextPatchJson.Serialize(Preview(Day1, Champion("Ahri", Stat("health", 590, 570))));

    [Test]
    public async Task The_client_sends_its_etag_and_an_unchanged_preview_costs_a_304()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var url = Worker + "v1/next-patch?lang=ko_kr";
        var tags = new List<string?>();
        _http.Routes[url] = request =>
        {
            tags.Add(request.Headers.IfNoneMatch.FirstOrDefault()?.Tag);
            if (request.Headers.IfNoneMatch.Any(t => t.Tag == "\"b1\"")) return new HttpResponseMessage(HttpStatusCode.NotModified);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) };
            response.Headers.ETag = new EntityTagHeaderValue("\"b1\"");
            return response;
        };

        var client = Client(clock, "ko_kr");
        Assert.That((await client.GetAsync(false, CancellationToken.None))!.Patch, Is.EqualTo("17.1"));
        Assert.That(File.Exists(Path.Combine(_paths.CacheDirectory, "next-patch", "ko_kr.json")));

        Assert.That(await client.GetAsync(false, CancellationToken.None), Is.Not.Null);
        Assert.That(tags, Has.Count.EqualTo(1), "asked again only after 3 hours");

        clock.Now += NextPatchClient.Fresh;
        Assert.That((await client.GetAsync(false, CancellationToken.None))!.Patch, Is.EqualTo("17.1"), "304: the saved copy");
        Assert.That(tags, Is.EqualTo(new[] { null, "\"b1\"" }));

        // Another run of the app starts from the saved copy and its ETag.
        Assert.That(await Client(clock, "ko_kr").GetAsync(false, CancellationToken.None), Is.Not.Null);
        Assert.That(tags[^1], Is.EqualTo("\"b1\""));

        // Offline: the saved copy still shows.
        _http.Offline = true;
        Assert.That(await Client(clock, "ko_kr").GetAsync(true, CancellationToken.None), Is.Not.Null);
    }

    [Test]
    public async Task No_next_patch_clears_the_saved_one()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        var url = Worker + "v1/next-patch?lang=default";
        _http.Json(url, Body);
        var client = Client(clock);
        Assert.That(await client.GetAsync(false, CancellationToken.None), Is.Not.Null);

        _http.Routes.Remove(url); // 404: the patch went live and the test server has nothing newer yet
        Assert.That(await client.GetAsync(true, CancellationToken.None), Is.Null);
        Assert.That(File.Exists(Path.Combine(_paths.CacheDirectory, "next-patch", "default.json")), Is.False);
    }

    [Test]
    public async Task An_odd_language_asks_for_english()
    {
        _http.Json(Worker + "v1/next-patch?lang=default", Body);
        Assert.That(await Client(new Clock(DateTimeOffset.UtcNow), "../x").GetAsync(false, CancellationToken.None), Is.Not.Null);
        Assert.That(_http.Count("lang=default"), Is.EqualTo(1));
    }

    // ---- The job's downloads and the game files ----

    [Test]
    public async Task A_file_that_has_not_changed_comes_from_the_folder()
    {
        var url = new Uri("https://raw.communitydragon.org/pbe/game/data/characters/ahri/ahri.bin.json");
        _http.Routes[url.ToString()] = request =>
        {
            if (request.Headers.IfNoneMatch.Any(t => t.Tag == "\"v1\"")) return new HttpResponseMessage(HttpStatusCode.NotModified);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"a":1}""") };
            response.Headers.ETag = new EntityTagHeaderValue("\"v1\"");
            return response;
        };
        var folder = Path.Combine(_root, "files");
        var first = new ConditionalFiles(new HttpClient(_http), folder);
        using (var doc = await first.GetJsonAsync(url, CancellationToken.None)) Assert.That(doc!.RootElement.GetProperty("a").GetInt32(), Is.EqualTo(1));
        Assert.That(first.Counts, Is.EqualTo((1, 0)));

        var second = new ConditionalFiles(new HttpClient(_http), folder);
        using (var doc = await second.GetJsonAsync(url, CancellationToken.None)) Assert.That(doc!.RootElement.GetProperty("a").GetInt32(), Is.EqualTo(1));
        Assert.That(second.Counts, Is.EqualTo((0, 1)));

        Assert.That(await second.GetAsync(new Uri("https://raw.communitydragon.org/pbe/missing.json"), CancellationToken.None), Is.Null);
        Assert.That(ConditionalFiles.Name(url), Does.EndWith("-ahri.bin.json"));
        Assert.That(ConditionalFiles.Name(url), Is.Not.EqualTo(ConditionalFiles.Name(new Uri("https://raw.communitydragon.org/latest/game/data/characters/ahri/ahri.bin.json"))));
    }

    [Test]
    public void Base_stats_come_from_the_champions_game_file()
    {
        using var bin = Fixtures.Load(Path.Combine("cdragon", "ahri.bin.json"));
        var stats = NextPatchBuilder.Snapshot(bin.RootElement, null).Stats;
        Assert.That(stats["health"], Is.EqualTo(590));
        Assert.That(stats["healthRegen"], Is.EqualTo(2.5), "per second in the file, per 5 seconds for players");
        Assert.That(stats["attackDamage"], Is.EqualTo(53));
        Assert.That(stats["attackRange"], Is.EqualTo(550));
        Assert.That(stats["moveSpeed"], Is.EqualTo(330));
        Assert.That((stats["mana"], stats["manaPerLevel"], stats["manaRegen"]), Is.EqualTo((418, 25, 8)));
    }

    [Test]
    public void Patches_compare_by_number_and_icons_point_at_the_right_server()
    {
        Assert.That(NextPatchBuilder.Compare("17.1", "16.24"), Is.GreaterThan(0));
        Assert.That(NextPatchBuilder.Compare("16.10", "16.9"), Is.GreaterThan(0));
        Assert.That(NextPatchBuilder.Compare("16.24", "16.24"), Is.Zero);
        Assert.That(NextPatchBuilder.Asset("pbe", "/lol-game-data/assets/ASSETS/Items/Icons2D/1054.png"),
            Is.EqualTo("https://raw.communitydragon.org/pbe/plugins/rcp-be-lol-game-data/global/default/assets/items/icons2d/1054.png"));
        Assert.That(NextPatchBuilder.Asset("pbe", "elsewhere.png"), Is.Null);
    }
}
