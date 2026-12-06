using RosterControl.Core.Localization;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

public class ChangelogTests
{
    private const string Sample = """
        # Changelog

        Intro text that isn't a version.

        ## 1.3.0 — 2026-11-26

        - **Several rosters**
        - Compare

        ## 1.2.0
        - Share codes

        ## 1.1.0
        - Quick search
        """;

    [Test]
    public void Sections_are_parsed_newest_first()
    {
        var entries = Changelog.Parse(Sample);
        Assert.That(entries.Select(e => e.Version.ToString()), Is.EqualTo(new[] { "1.3.0", "1.2.0", "1.1.0" }));
        Assert.That(entries[0].Body, Is.EqualTo("- **Several rosters**\n- Compare"));
    }

    [Test]
    public void Only_versions_since_the_last_one_seen_are_shown()
    {
        var entries = Changelog.Parse(Sample);
        Assert.That(Changelog.Between(entries, new Version(1, 1, 0), new Version(1, 3, 0)).Select(e => e.Version.ToString()), Is.EqualTo(new[] { "1.3.0", "1.2.0" }));
        Assert.That(Changelog.Between(entries, new Version(1, 3, 0), new Version(1, 3, 0)), Is.Empty);
        Assert.That(Changelog.Between(entries, null, new Version(1, 2, 0)), Has.Count.EqualTo(2), "nothing newer than the running version");
    }

    [TestCase("1.3.0", "1.3.0")]
    [TestCase("v1.3", "1.3.0")]
    [TestCase("1.3.0-beta.1+abc", "1.3.0")]
    public void Versions_are_parsed_leniently(string text, string expected)
    {
        Assert.That(Changelog.TryParseVersion(text, out var v), Is.True);
        Assert.That(v.ToString(3), Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("dev")]
    [TestCase("")]
    public void Non_versions_are_rejected(string? text) => Assert.That(Changelog.TryParseVersion(text, out _), Is.False);

    [Test]
    public void The_repository_changelog_parses_and_covers_the_current_version()
    {
        var path = Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..", "CHANGELOG.md");
        var entries = Changelog.Parse(File.ReadAllText(path));
        Assert.That(entries, Has.Count.GreaterThanOrEqualTo(4));
        Assert.That(entries.All(e => e.Body.Length > 0), Is.True);
        var props = File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "Directory.Build.props"));
        var version = System.Text.RegularExpressions.Regex.Match(props, "<Version>(.*?)</Version>").Groups[1].Value;
        Assert.That(entries.Select(e => e.Version.ToString(3)), Does.Contain(version), "add a CHANGELOG section for the version in Directory.Build.props");
    }

    [Test]
    public void Translated_notes_replace_the_english_ones_version_by_version()
    {
        var english = Changelog.Parse("## 1.2.0\n- Two\n\n## 1.1.0\n- One\n");
        var french = Changelog.Parse("## 1.2.0\n- Deux\n\n## 0.9.0\n- Ancienne\n");
        var notes = Changelog.Localize(english, french);
        Assert.That(notes.Select(e => e.Body), Is.EqualTo(new[] { "- Deux", "- One" }));
    }

    [TestCase("- **Share** — *Share…* in the menu", "- **Share** — Share… in the menu")]
    [TestCase("a code like `K7QM-4XPA` works", "a code like K7QM-4XPA works")]
    [TestCase("로스터 메뉴의 *공유…*에 **코드 받기**가", "로스터 메뉴의 공유…에 **코드 받기**가")]
    [TestCase("*設定 → 表示 → 言語*で変更", "設定 → 表示 → 言語で変更")]
    [TestCase("2 * 3 and 4 * 5", "2 * 3 and 4 * 5")]
    public void Italics_and_code_lose_their_markers_but_bold_stays(string body, string shown) =>
        Assert.That(Changelog.ForDisplay(body), Is.EqualTo(shown));

    /// <summary>Each release's notes are translated: every language has the newest version, with the same bullets.</summary>
    [Test]
    public void Every_language_has_the_newest_notes_with_the_same_bullets()
    {
        var root = Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..");
        var english = Changelog.Parse(File.ReadAllText(Path.Combine(root, "CHANGELOG.md")));
        foreach (var language in AppLanguages.All.Where(l => !l.Code.StartsWith("en", StringComparison.Ordinal)))
        {
            var path = Path.Combine(root, "src", "RosterControl.UI", "Strings", "Changelog", language.Code + ".md");
            Assert.That(File.Exists(path), Is.True, $"{language.Code}: no translated What's new notes");
            var translated = Changelog.Parse(File.ReadAllText(path));
            Assert.That(translated.Select(e => e.Version), Does.Contain(english[0].Version), $"{language.Code}: translate the {english[0].Version} notes");
            foreach (var entry in translated)
            {
                var source = english.FirstOrDefault(e => e.Version == entry.Version);
                Assert.That(source, Is.Not.Null, $"{language.Code}: {entry.Version} isn't in CHANGELOG.md");
                Assert.That(Bullets(entry.Body), Is.EqualTo(Bullets(source!.Body)), $"{language.Code} {entry.Version}: bullets differ from the English notes");
            }
        }

        static int Bullets(string body) => body.Split('\n').Count(l => l.TrimStart().StartsWith("- ", StringComparison.Ordinal));
    }
}
