using System.Globalization;

namespace RosterControl.Core.Localization;

/// <summary>
/// Translating texts made in code, everywhere (Core included): <c>L.T("Saved")</c>, <c>L.F("{0} selected", n)</c>,
/// <c>L.P("{0} champion", "{0} champions", n)</c>. Texts are written in US English, which is also the lookup key; the
/// app's translator (UI <c>Localizer</c>) plugs in here. Without it (tests of Core alone) texts stay English.
/// </summary>
public static class L
{
    /// <summary>English text → translation. Set by the app's translator.</summary>
    public static Func<string, string> Translator { get; set; } = s => s;

    /// <summary>(English one, English other, count) → the translated form for the count. Set by the app's translator.</summary>
    public static Func<string, string, long, string> Pluralizer { get; set; } = (one, other, n) => n == 1 ? one : other;

    /// <summary>
    /// Marks English kept as is and translated later, where it's shown (lists made once, at start-up): the text is
    /// collected for translation but returned unchanged.
    /// </summary>
    public static string N(string english) => english;

    /// <summary>The translation of an English text.</summary>
    public static string T(string english) => Translator(english);

    /// <summary>
    /// The app language's culture, for numbers and dates. Set with the language; used instead of CurrentCulture,
    /// which tasks started before a language change keep (it flows with the async context).
    /// </summary>
    public static CultureInfo Culture { get; set; } = CultureInfo.CurrentCulture;

    /// <summary>A translated format string filled in (<c>{0}</c>, <c>{1}</c>…; numbers and dates in the language's style).</summary>
    public static string F(string english, params object?[] args) => string.Format(Culture, T(english), args);

    /// <summary>A translated plural, filled in: <c>{0}</c> is the count, <c>{1}</c>… the extra arguments.</summary>
    public static string P(string one, string other, long count, params object?[] more) =>
        string.Format(Culture, Pluralizer(one, other, count), [count, .. more]);

    /// <inheritdoc cref="MonthDay(DateTime)"/>
    public static string MonthDay(DateOnly day) => MonthDay(day.ToDateTime(TimeOnly.MinValue));

    /// <summary>A short day and month in the language's order: "Nov 6", "6 nov.", "11月6日", "11월 6일".</summary>
    public static string MonthDay(DateTime day) => day.ToString(Culture.TwoLetterISOLanguageName switch
    {
        "en" when Culture.Name == "en-US" => "MMM d",
        "en" => "d MMM",
        "ja" or "zh" => "M月d日",
        "ko" => "M월 d일",
        "pt" => "d 'de' MMM",
        "de" or "cs" => "d. MMM",
        "hu" => "MMM d.",
        _ => "d MMM",
    }, Culture);
}
