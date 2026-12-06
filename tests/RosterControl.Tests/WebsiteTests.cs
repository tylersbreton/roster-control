using System.Text.Json;
using System.Text.RegularExpressions;

namespace RosterControl.Tests;

/// <summary>
/// The GitHub Pages site (docs/): every page only shows screenshots that the release script keeps in docs/images, is
/// in the sitemap, and the randomizer's role data is complete.
/// </summary>
public partial class WebsiteTests
{
    private const string Site = "https://tylersbreton.github.io/roster-control/";

    private static string Repo(params string[] parts) =>
        Path.Combine([TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..", .. parts]);

    private static IEnumerable<string> Pages() =>
        Directory.EnumerateFiles(Repo("docs"), "*.html", SearchOption.AllDirectories);

    [GeneratedRegex(@"images/([\w.-]+)\.png")]
    private static partial Regex ImageRef();

    [GeneratedRegex(@"<loc>([^<]+)</loc>")]
    private static partial Regex SitemapLoc();

    [Test]
    public void Website_images_are_kept_by_the_screenshot_script()
    {
        var listed = File.ReadAllLines(Repo("tools", "readme-screenshots.txt"))
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet();
        Assert.That(Pages().Count(), Is.GreaterThanOrEqualTo(2), "home page and randomizer");
        foreach (var page in Pages())
        {
            var used = ImageRef().Matches(File.ReadAllText(page)).Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.That(used.Where(n => !listed.Contains(n)), Is.Empty, $"{page}: tools/update-readme-screenshots.ps1 deletes unlisted images");
        }
    }

    [Test]
    public void Every_page_is_in_the_sitemap_with_its_canonical_address()
    {
        var locs = SitemapLoc().Matches(File.ReadAllText(Repo("docs", "sitemap.xml"))).Select(m => m.Groups[1].Value).ToHashSet();
        foreach (var page in Pages())
        {
            var relative = Path.GetRelativePath(Repo("docs"), page).Replace('\\', '/');
            var url = Site + (relative == "index.html" ? "" : relative[..^"index.html".Length]);
            Assert.That(locs, Does.Contain(url), relative);
            Assert.That(File.ReadAllText(page), Does.Contain($"<link rel=\"canonical\" href=\"{url}\">"), relative);
        }
    }

    [Test]
    public void Randomizer_role_data_covers_the_champions_with_known_roles()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Repo("docs", "randomizer", "roles.json")));
        var roles = doc.RootElement.GetProperty("roles");
        var allowed = new HashSet<string> { "TOP", "JUNGLE", "MIDDLE", "BOTTOM", "SUPPORT" };
        Assert.That(roles.EnumerateObject().Count(), Is.GreaterThan(150));
        foreach (var champion in roles.EnumerateObject())
        {
            var list = champion.Value.EnumerateArray().Select(v => v.GetString()!).ToList();
            Assert.That(list, Is.Not.Empty, champion.Name);
            Assert.That(list.All(allowed.Contains), Is.True, champion.Name);
        }
        Assert.That(roles.GetProperty("MonkeyKing").EnumerateArray().Select(v => v.GetString()), Does.Contain("JUNGLE"), "Data Dragon ids, not names");
    }

    [GeneratedRegex(@"code: ""([^""]+)"", dir: ""([^""]*)""")]
    private static partial Regex GeneratorFolder();

    /// <summary>tools/site-i18n.mjs writes a copy of the site for every app language, in AppLanguage.WebsitePath.</summary>
    [Test]
    public void The_site_has_a_folder_for_every_app_language()
    {
        var folders = GeneratorFolder().Matches(File.ReadAllText(Repo("tools", "site-i18n.mjs")))
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        foreach (var language in RosterControl.Core.Localization.AppLanguages.All.Where(l => !l.IsEnglish))
        {
            Assert.That(folders.TryGetValue(language.Code, out var folder), Is.True, $"{language.Code} is missing from tools/site-i18n.mjs");
            Assert.That(folder, Is.EqualTo(language.WebsitePath), $"{language.Code}: the website folder differs from AppLanguages");
            Assert.That(File.Exists(Repo("docs", folder, "index.html")), Is.True, $"docs/{folder}/index.html");
            Assert.That(File.Exists(Repo("docs", folder, "randomizer", "index.html")), Is.True, $"docs/{folder}/randomizer/index.html");
        }
        Assert.That(RosterControl.Core.Localization.AppLanguages.All.Where(l => l.IsEnglish).Select(l => l.WebsitePath), Is.All.Empty,
            "English is the site's root");
    }

    /// <summary>Every English text is translated and the translated pages are current (an English edit needs a rerun).</summary>
    [Test]
    public void The_translated_pages_are_up_to_date()
    {
        var start = new System.Diagnostics.ProcessStartInfo("node", "tools/site-i18n.mjs --check")
        {
            WorkingDirectory = Repo(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        System.Diagnostics.Process? node;
        try { node = System.Diagnostics.Process.Start(start); }
        catch (System.ComponentModel.Win32Exception) { Assert.Ignore("Node isn't installed"); return; }
        var output = node!.StandardOutput.ReadToEndAsync();
        var errors = node.StandardError.ReadToEnd();
        node.WaitForExit();
        Assert.That(node.ExitCode, Is.Zero, errors + output.Result);
    }
}
