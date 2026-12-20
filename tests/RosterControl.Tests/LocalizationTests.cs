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
    private static readonly string[] Translated =
    [
        "es-ES", "es-MX", "pt-BR", "fr-FR", "de-DE", "it-IT", "pl-PL", "cs-CZ", "hu-HU", "ro-RO", "el-GR", "ru-RU", "tr-TR",
        "ko-KR", "zh-CN", "zh-TW", "ja-JP", "vi-VN",
    ];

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
    [TestCase("de-DE", "de-DE")]
    [TestCase("de-AT", "de-DE")]
    [TestCase("de-CH", "de-DE")]
    [TestCase("it-CH", "it-IT")]
    [TestCase("ru-KZ", "ru-RU")]
    [TestCase("ro-MD", "ro-RO")]
    [TestCase("el-CY", "el-GR")]
    [TestCase("tr-TR", "tr-TR")]
    [TestCase("vi-VN", "vi-VN")]
    [TestCase("nl-NL", "en-US")]
    [TestCase("", "en-US")]
    public void A_device_language_picks_the_closest_translation(string culture, string expected) =>
        Assert.That(AppLanguages.ForCulture(CultureInfo.GetCultureInfo(culture)).Code, Is.EqualTo(expected));

    [Test]
    public void Every_language_has_riots_locale()
    {
        Assert.That(AppLanguages.All.Select(l => l.DataDragonLocale),
            Is.EquivalentTo(new[]
            {
                "en_US", "en_GB", "es_ES", "es_MX", "pt_BR", "fr_FR", "de_DE", "it_IT", "pl_PL", "cs_CZ", "hu_HU", "ro_RO", "el_GR",
                "ru_RU", "tr_TR", "ko_KR", "zh_CN", "zh_TW", "ja_JP", "vi_VN",
            }));
        Assert.That(AppLanguages.All.Select(l => l.Code).Distinct().Count(), Is.EqualTo(20));
        Assert.That(AppLanguages.All.Where(l => !l.IsEnglish).Select(l => l.WebsitePath).Distinct().Count(), Is.EqualTo(18), "a website folder each");
    }

    [TestCase("en-US", "Nov 6")]
    [TestCase("ja-JP", "11月6日")]
    [TestCase("zh-TW", "11月6日")]
    [TestCase("ko-KR", "11월 6일")]
    [TestCase("fr-FR", "6 nov.")]
    [TestCase("de-DE", "6. Nov.")]
    [TestCase("hu-HU", "nov. 6.")]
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

    [Test]
    public void The_worker_serves_the_next_patch_preview_in_every_language()
    {
        var worker = File.ReadAllText(Path.Combine(Root, "cloud", "src", "worker.js"));
        var set = Regex.Match(worker, @"NEXT_PATCH_LOCALES = new Set\(\[(.*?)\]\)", RegexOptions.Singleline).Groups[1].Value;
        var locales = Regex.Matches(set, "\"([a-z_]+)\"").Select(m => m.Groups[1].Value);
        Assert.That(locales, Is.EquivalentTo(AppLanguages.All.Select(l => l.CommunityDragonLocale).Distinct()));
    }

    [TestCase("el-GR", "Κυριαρχία", "ΚΥΡΙΑΡΧΙΑ")]
    [TestCase("el-GR", "Άρι", "ΑΡΙ")]
    [TestCase("el-GR", "προϊόν", "ΠΡΟΪΟΝ")]
    [TestCase("tr-TR", "kilit", "KİLİT")]
    [TestCase("de-DE", "größe", "GRÖSSE")]
    [TestCase("en-US", "main", "MAIN")]
    public void Capitals_follow_the_language(string code, string text, string expected)
    {
        var before = L.Culture;
        try
        {
            L.Culture = CultureInfo.GetCultureInfo(code);
            Assert.That(text.ToUpperDisplay(), Is.EqualTo(expected));
        }
        finally { L.Culture = before; }
    }

    // Unicode CLDR's plural categories for whole numbers.
    [TestCase("en-US", 1, "one"), TestCase("en-US", 0, "other"), TestCase("de-DE", 2, "other")]
    [TestCase("fr-FR", 0, "one"), TestCase("pt-BR", 1, "one"), TestCase("fr-FR", 2, "other")]
    [TestCase("ja-JP", 1, "other"), TestCase("vi-VN", 1, "other"), TestCase("ko-KR", 3, "other")]
    [TestCase("ru-RU", 1, "one"), TestCase("ru-RU", 21, "one"), TestCase("ru-RU", 11, "many"), TestCase("ru-RU", 2, "few")]
    [TestCase("ru-RU", 24, "few"), TestCase("ru-RU", 12, "many"), TestCase("ru-RU", 5, "many"), TestCase("ru-RU", 0, "many")]
    [TestCase("pl-PL", 1, "one"), TestCase("pl-PL", 21, "many"), TestCase("pl-PL", 22, "few"), TestCase("pl-PL", 13, "many")]
    [TestCase("cs-CZ", 1, "one"), TestCase("cs-CZ", 4, "few"), TestCase("cs-CZ", 5, "other"), TestCase("cs-CZ", 0, "other")]
    [TestCase("ro-RO", 1, "one"), TestCase("ro-RO", 0, "few"), TestCase("ro-RO", 19, "few"), TestCase("ro-RO", 20, "other")]
    [TestCase("ro-RO", 101, "few"), TestCase("ro-RO", 120, "other"), TestCase("tr-TR", 1, "one"), TestCase("hu-HU", 2, "other")]
    public void Plural_forms_follow_the_languages_rules(string code, long count, string expected) =>
        Assert.That(PluralRules.Category(code, count), Is.EqualTo(expected));

    [TestCaseSource(nameof(Translated))]
    public void Plurals_have_every_form_the_language_uses(string code)
    {
        var forms = Enumerable.Range(0, 200).Select(n => PluralRules.Category(code, n)).Append("other").Distinct().ToList();
        var language = Language(code);
        var problems = new List<string>();
        foreach (var (key, plural) in Source())
        {
            if (plural is null || !language.TryGetValue(key, out var value) || value.ValueKind != JsonValueKind.Object) continue;
            foreach (var form in forms)
                if (!value.TryGetProperty(form, out _)) problems.Add($"no \"{form}\" form: {key}");
        }
        Assert.That(problems, Is.Empty, $"{code}: {problems.Count} problems");
    }
}
