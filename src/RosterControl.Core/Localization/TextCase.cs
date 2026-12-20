using System.Globalization;
using System.Text;

namespace RosterControl.Core.Localization;

/// <summary>Capitals for display text (headings, labels): in the app's language, and the way that language writes them.</summary>
public static class TextCase
{
    /// <summary>
    /// The text in capitals for the current language (<see cref="L.Culture"/>): Turkish dotted İ, German SS for ß,
    /// and Greek without its accent marks (ΚΥΡΙΑΡΧΙΑ, not ΚΥΡΙΑΡΧΊΑ), as Greek typography writes all caps.
    /// </summary>
    public static string ToUpperDisplay(this string text)
    {
        var upper = text.ToUpper(L.Culture);
        if (L.Culture.TwoLetterISOLanguageName == "de") return upper.Replace("ß", "SS", StringComparison.Ordinal);
        if (L.Culture.TwoLetterISOLanguageName != "el") return upper;
        var decomposed = upper.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (c is not '\u0301' and not '\u0341') sb.Append(c); // tonos (acute); the diaeresis stays
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
