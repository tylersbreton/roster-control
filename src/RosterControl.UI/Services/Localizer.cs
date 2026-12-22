using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using RosterControl.Core.Localization;

// L (Core.Localization.L) is the short form for code: L.T, L.F, L.P.

namespace RosterControl.UI.Services;

/// <summary>
/// The app's translations. Every text is looked up by its US English wording (the code and the screens are written in
/// it), in <c>Strings/&lt;code&gt;.json</c> embedded in this assembly: <c>{"English": "translation"}</c>, or for a
/// plural <c>{"English other form": {"one": "…", "other": "…"}}</c>, plus "few" and "many" where the language has them.
/// Anything missing falls back to English, so a new text shows in English until it's translated (a unit test lists
/// what's missing).
/// <para>
/// Switching language updates every bound text at once (<see cref="Observe"/>, used by <see cref="Controls.Tr"/>); the
/// shell rebuilds its pages for texts made in code. Dates and numbers follow the language too (the current culture).
/// </para>
/// </summary>
public sealed class Localizer : INotifyPropertyChanged
{
    public static Localizer Instance { get; } = new();

    private Dictionary<string, JsonElement> _strings = [];
    /// <summary>Bound texts to update on a language change: weak, so screens that are gone can be collected.</summary>
    private readonly List<WeakReference<Projection.Forward>> _observers = [];

    private Localizer()
    {
        L.Translator = Translate;
        L.Pluralizer = Plural;
    }

    public AppLanguage Language { get; private set; } = AppLanguages.EnglishUs;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised after the language changed (texts made in code need rebuilding).</summary>
    public event EventHandler? LanguageChanged;

    /// <summary>Loads a language's texts and makes its culture current (dates, numbers) on this and new threads.</summary>
    public void Use(AppLanguage language)
    {
        _strings = Load(language.Code);
        Language = language;
        var culture = language.Culture;
        L.Culture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        Notify();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The translation of an English text (the text itself when there's none).</summary>
    public string this[string english] => Translate(english);

    /// <remarks>
    /// One English word that needs different translations by use takes a use after <c>||</c>: <c>"Games||page"</c> is
    /// the page's name and plain <c>"Games"</c> a count. The key is translated as a whole; English shows the part
    /// before <c>||</c>.
    /// </remarks>
    public string Translate(string english)
    {
        if (!DeviceInfo.IsMac) return Lookup(english);
        var text = Lookup(MacText.For(english));
        return !string.IsNullOrEmpty(text) ? MacShortcutText.Apply(english, text) : text;
    }

    private string Lookup(string english)
    {
        if (string.IsNullOrEmpty(english)) return english;
        if (!_strings.TryGetValue(english, out var value)) return English(english);
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? English(english),
            JsonValueKind.Object when value.TryGetProperty("other", out var other) => other.GetString() ?? English(english),
            _ => English(english),
        };
    }

    /// <summary>The English text of a key: without its <c>||use</c>, if it has one.</summary>
    public static string English(string key) => key.IndexOf("||", StringComparison.Ordinal) is var i and >= 0 ? key[..i] : key;

    /// <summary>
    /// The plural form for <paramref name="count"/>: the form the language's rules pick (<see cref="PluralRules"/>:
    /// "one", "few", "many"), else "other" (Korean, Chinese, Japanese and Vietnamese have only "other").
    /// </summary>
    public string Plural(string englishOne, string englishOther, long count)
    {
        if (_strings.TryGetValue(englishOther, out var value))
        {
            if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? englishOther;
            if (value.ValueKind == JsonValueKind.Object
                && (value.TryGetProperty(PluralRules.Category(Language.Code, count), out var form) || value.TryGetProperty("other", out form))
                && form.GetString() is { } text) return text;
        }
        return count == 1 ? englishOne : englishOther;
    }

    /// <summary>The translation now and after every language change (for bindings).</summary>
    public IObservable<object?> Observe(string english) => new Projection(this, english);

    private void Notify()
    {
        List<Projection.Forward> alive = [];
        lock (_observers)
        {
            _observers.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in _observers)
                if (w.TryGetTarget(out var o)) alive.Add(o);
        }
        foreach (var o in alive) o.Push();
    }

    private void Add(Projection.Forward observer)
    {
        lock (_observers) _observers.Add(new WeakReference<Projection.Forward>(observer));
    }

    private void Remove(Projection.Forward observer)
    {
        lock (_observers) _observers.RemoveAll(w => !w.TryGetTarget(out var o) || ReferenceEquals(o, observer));
    }

    /// <summary>The texts embedded for a language, by code ("ko-KR"); empty for US English, the source language.</summary>
    internal static Dictionary<string, JsonElement> Load(string code)
    {
        var stream = typeof(Localizer).Assembly.GetManifestResourceStream($"RosterControl.UI.Strings.{code}.json");
        if (stream is null) return [];
        using (stream)
        {
            using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
        }
    }

    /// <summary>One English text, observed: the translation on subscribing and after each language change.</summary>
    private sealed class Projection(Localizer owner, string english) : IObservable<object?>
    {
        public IDisposable Subscribe(IObserver<object?> observer)
        {
            var forward = new Forward(owner, english, observer);
            owner.Add(forward);
            forward.Push();
            return forward;
        }

        internal sealed class Forward(Localizer owner, string english, IObserver<object?> observer) : IDisposable
        {
            public void Push() => observer.OnNext(owner.Translate(english));
            public void Dispose() => owner.Remove(this);
        }
    }
}
