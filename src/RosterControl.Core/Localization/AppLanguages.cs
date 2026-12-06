using System.Globalization;

namespace RosterControl.Core.Localization;

/// <summary>A language the app is translated into, with Riot's matching locales for the game data.</summary>
/// <param name="Code">The app's code (a .NET culture name), e.g. "ko-KR".</param>
/// <param name="NativeName">Its own name, as shown in the language list ("한국어").</param>
/// <param name="DataDragonLocale">Data Dragon's locale for champion, item and rune text ("ko_KR").</param>
/// <param name="CommunityDragonLocale">Community Dragon's folder for rune page text ("ko_kr"; "default" is English).</param>
/// <param name="WebsitePath">The website's folder for this language ("" for English at the root, else e.g. "ko").</param>
public sealed record AppLanguage(string Code, string NativeName, string DataDragonLocale, string CommunityDragonLocale, string WebsitePath)
{
    public CultureInfo Culture => CultureInfo.GetCultureInfo(Code);
    public bool IsEnglish => Code.StartsWith("en", StringComparison.Ordinal);
}

/// <summary>
/// The languages Roster Control is translated into, and how a device's language picks one: the same language and
/// region if there is one, else the closest variant (any Spanish outside Spain gets Latin American Spanish, any
/// Portuguese gets Brazilian, Chinese by script: Hong Kong, Macau and Taiwan get Traditional), else US English.
/// </summary>
public static class AppLanguages
{
    public static readonly AppLanguage EnglishUs = new("en-US", "English (US)", "en_US", "default", "");

    public static IReadOnlyList<AppLanguage> All { get; } =
    [
        EnglishUs,
        new("en-GB", "English (UK)", "en_GB", "default", ""),
        new("es-ES", "Español (España)", "es_ES", "es_es", "es-es"),
        new("es-MX", "Español (Latinoamérica)", "es_MX", "es_mx", "es"),
        new("pt-BR", "Português (Brasil)", "pt_BR", "pt_br", "pt-br"),
        new("fr-FR", "Français", "fr_FR", "fr_fr", "fr"),
        new("ko-KR", "한국어", "ko_KR", "ko_kr", "ko"),
        new("zh-CN", "简体中文", "zh_CN", "zh_cn", "zh-cn"),
        new("zh-TW", "繁體中文", "zh_TW", "zh_tw", "zh-tw"),
        new("ja-JP", "日本語", "ja_JP", "ja_jp", "ja"),
    ];

    public static AppLanguage? Find(string? code) =>
        string.IsNullOrEmpty(code) ? null : All.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));

    /// <summary>The app language for a device language (e.g. CultureInfo.CurrentUICulture at start-up).</summary>
    public static AppLanguage ForCulture(CultureInfo culture)
    {
        var name = culture.Name;
        if (Find(name) is { } exact) return exact;
        var language = culture.TwoLetterISOLanguageName;
        string Region()
        {
            // "es-419" or "zh-Hant-HK": the last part that's a region.
            var parts = name.Split('-');
            return parts.Length > 1 ? parts[^1].ToUpperInvariant() : "";
        }
        return language switch
        {
            "en" => Region() is "GB" or "IE" or "AU" or "NZ" or "IN" or "ZA" or "SG" or "HK" or "MT" ? Find("en-GB")! : EnglishUs,
            "es" => Region() == "ES" ? Find("es-ES")! : Find("es-MX")!,
            "pt" => Find("pt-BR")!,
            "fr" => Find("fr-FR")!,
            "ko" => Find("ko-KR")!,
            "ja" => Find("ja-JP")!,
            "zh" => IsTraditionalChinese(name) ? Find("zh-TW")! : Find("zh-CN")!,
            _ => EnglishUs,
        };
    }

    private static bool IsTraditionalChinese(string name)
    {
        var n = name.ToUpperInvariant();
        return n.Contains("HANT", StringComparison.Ordinal) || n.EndsWith("-TW", StringComparison.Ordinal) || n.EndsWith("-HK", StringComparison.Ordinal)
               || n.EndsWith("-MO", StringComparison.Ordinal) || n == "ZH-CHT";
    }
}
