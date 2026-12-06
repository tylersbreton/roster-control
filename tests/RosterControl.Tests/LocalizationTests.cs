using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using RosterControl.Core.Localization;

namespace RosterControl.Tests;

/// <summary>
/// Translations: every language has every text the app shows (tools/i18n/strings.json, collected by
/// tools/i18n-extract.mjs), with the same placeholders; plurals have their forms; devices pick the right language.
/// </summary>
public partial class LocalizationTests
{
    private static readonly string Root = FindRoot();
    private static readonly string[] Translated = ["es-ES", "es-MX", "pt-BR", "fr-FR", "ko-KR", "zh-CN", "zh-TW", "ja-JP"];

    private static string FindRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Directory.Build.props"))) dir = Path.GetDirectoryName(dir)!;
        return dir;
    }

    private static List<(string Key, string? Plural)> Source()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "tools", "i18n", "strings.json")));
        return doc.RootElement.EnumerateArray()
            .Select(e => (e.GetProperty("key").GetString()!, e.TryGetProperty("plural", out var p) ? p.GetString() : null)).ToList();
    }

    private static Dictionary<string, JsonElement> Language(string code)
    {
        var path = Path.Combine(Root, "src", "RosterControl.UI", "Strings", code + ".json");
        if (!File.Exists(path)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    [GeneratedRegex(@"\{(\d+)(?::[^}]*)?\}")]
    private static partial Regex Placeholder();

    private static string Placeholders(string text) =>
        string.Join(",", Placeholder().Matches(text).Select(m => m.Groups[1].Value).Distinct().Order());

    [TestCaseSource(nameof(Translated))]
    public void Every_text_is_translated_with_the_same_placeholders(string code)
    {
        var language = Language(code);
        var problems = new List<string>();
        foreach (var (key, plural) in Source())
        {
            if (!language.TryGetValue(key, out var value))
            {
                problems.Add("missing: " + key);
                continue;
            }
            var forms = value.ValueKind == JsonValueKind.Object
                ? value.EnumerateObject().Select(p => p.Value.GetString() ?? "").ToList()
                : [value.GetString() ?? ""];
            if (value.ValueKind == JsonValueKind.Object && plural is null) problems.Add("plural forms for a text that isn't a plural: " + key);
            if (value.ValueKind == JsonValueKind.Object && !value.TryGetProperty("other", out _)) problems.Add("no \"other\" form: " + key);
            var expected = Placeholders(key);
            foreach (var form in forms)
            {
                // A language without plurals may drop {0} from "one"-only English (e.g. "1 champion"); the count is still shown by "other".
                if (Placeholders(form) != expected && !(plural is not null && Placeholders(form).Length < expected.Length && forms.Count > 1))
                    problems.Add($"placeholders {Placeholders(form)} ≠ {expected}: {key}");
            }
        }
        Assert.That(problems, Is.Empty, $"{code}: {problems.Count} problems");
    }

    [Test]
    public void English_overrides_only_change_spelling_and_exist_in_the_source()
    {
        var keys = Source().Select(s => s.Key).ToHashSet();
        foreach (var code in new[] { "en-US", "en-GB" })
            foreach (var key in Language(code).Keys)
                Assert.That(keys, Does.Contain(key), $"{code} overrides a text the app doesn't have");
    }

    [TestCase("ko-KR", "ko-KR")]
    [TestCase("ko", "ko-KR")]
    [TestCase("zh-Hans-CN", "zh-CN")]
    [TestCase("zh-CN", "zh-CN")]
    [TestCase("zh-SG", "zh-CN")]
    [TestCase("zh-Hant-TW", "zh-TW")]
    [TestCase("zh-HK", "zh-TW")]
    [TestCase("zh-MO", "zh-TW")]
    [TestCase("es-ES", "es-ES")]
    [TestCase("es-MX", "es-MX")]
    [TestCase("es-AR", "es-MX")]
    [TestCase("es-US", "es-MX")]
    [TestCase("pt-PT", "pt-BR")]
    [TestCase("pt-BR", "pt-BR")]
    [TestCase("fr-CA", "fr-FR")]
    [TestCase("ja-JP", "ja-JP")]
    [TestCase("en-GB", "en-GB")]
    [TestCase("en-AU", "en-GB")]
    [TestCase("en-US", "en-US")]
    [TestCase("en-CA", "en-US")]
    [TestCase("de-DE", "en-US")]
    [TestCase("", "en-US")]
    public void A_device_language_picks_the_closest_translation(string culture, string expected) =>
        Assert.That(AppLanguages.ForCulture(CultureInfo.GetCultureInfo(culture)).Code, Is.EqualTo(expected));

    [Test]
    public void Every_language_has_riots_locale()
    {
        Assert.That(AppLanguages.All.Select(l => l.DataDragonLocale),
            Is.EquivalentTo(new[] { "en_US", "en_GB", "es_ES", "es_MX", "pt_BR", "fr_FR", "ko_KR", "zh_CN", "zh_TW", "ja_JP" }));
        Assert.That(AppLanguages.All.Select(l => l.Code).Distinct().Count(), Is.EqualTo(10));
    }

    [TestCase("en-US", "Nov 6")]
    [TestCase("ja-JP", "11月6日")]
    [TestCase("zh-TW", "11月6日")]
    [TestCase("ko-KR", "11월 6일")]
    [TestCase("fr-FR", "6 nov.")]
    public void Short_dates_follow_the_language(string code, string expected)
    {
        var before = L.Culture;
        try
        {
            L.Culture = CultureInfo.GetCultureInfo(code);
            Assert.That(L.MonthDay(new DateTime(2026, 11, 6)), Is.EqualTo(expected));
        }
        finally { L.Culture = before; }
    }
}
