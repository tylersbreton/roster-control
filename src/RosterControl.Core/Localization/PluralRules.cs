namespace RosterControl.Core.Localization;

/// <summary>
/// Which plural form a language uses for a whole-number count: Unicode CLDR's categories ("one", "few", "many",
/// "other"), for the app's languages. A translation's plural is <c>{"one": "…", "few": "…", "other": "…"}</c> with the
/// forms its language has; "other" is always there and is the fallback.
/// </summary>
public static class PluralRules
{
    /// <summary>The category for <paramref name="count"/> in a language ("ru" or "ru-RU").</summary>
    public static string Category(string language, long count)
    {
        var n = Math.Abs(count);
        long mod10 = n % 10, mod100 = n % 100;
        var code = language.Length >= 2 ? language[..2].ToLowerInvariant() : language;
        return code switch
        {
            // No plural forms.
            "ko" or "zh" or "ja" or "vi" => "other",
            // "one" for 0 and 1.
            "fr" or "pt" => n is 0 or 1 ? "one" : "other",
            // 1, 21, 31… / 2–4, 22–24… / everything else (11–14 included).
            "ru" => mod10 == 1 && mod100 != 11 ? "one"
                : mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14 ? "few"
                : "many",
            // 1 / 2–4, 22–24… (not 12–14) / everything else.
            "pl" => n == 1 ? "one"
                : mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14 ? "few"
                : "many",
            // 1 / 2–4 / everything else ("many" is only for fractions).
            "cs" => n == 1 ? "one" : n is >= 2 and <= 4 ? "few" : "other",
            // 1 / 0 and anything ending in 01–19 / the rest ("20 de meciuri").
            "ro" => n == 1 ? "one" : n == 0 || mod100 is >= 1 and <= 19 ? "few" : "other",
            _ => n == 1 ? "one" : "other",
        };
    }
}
