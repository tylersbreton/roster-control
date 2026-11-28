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
}
