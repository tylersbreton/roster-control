using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Localization;
using RosterControl.Integrations;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The app's language: the device's by default (the closest translation, else US English), or the one chosen in
/// Settings. It decides the app's texts, dates and numbers, and the game data's language (Riot's translations of
/// champions, items and runes).
/// </summary>
public sealed partial class MainWindowViewModel
{
    public const string LanguageKey = "ui.language";

    /// <summary>The device's language when the app started, before the app's choice changed the culture.</summary>
    public static CultureInfo SystemCulture { get; } = CultureInfo.CurrentUICulture;

    /// <summary>The language the device's settings pick (shown on "System default").</summary>
    public static AppLanguage SystemLanguage => AppLanguages.ForCulture(SystemCulture);

    /// <summary>"" when following the device; else a language code.</summary>
    public string LanguageChoice { get; private set; } = "";

    /// <summary>Applies the saved choice at start-up, before anything is shown or loaded.</summary>
    private void LoadLanguage()
    {
        LanguageChoice = AppLanguages.Find(_preferences.Get<string?>(LanguageKey, null))?.Code ?? "";
        Apply(CurrentLanguage);
    }

    public AppLanguage CurrentLanguage => AppLanguages.Find(LanguageChoice) ?? SystemLanguage;

    private static void Apply(AppLanguage language)
    {
        GameDataClient.Locale = language.DataDragonLocale;
        GameDataClient.CommunityDragonLocale = language.CommunityDragonLocale;
        Localizer.Instance.Use(language);
    }

    /// <summary>Switches language (code, or "" for the device's): texts change at once, then the game data and pages reload.</summary>
    /// <remarks>
    /// Not async itself: the culture (dates, numbers) is set here, in the caller's context. Set inside an async method,
    /// it would be undone for the caller when the method returns.
    /// </remarks>
    public Task ChangeLanguageAsync(string choice)
    {
        var code = AppLanguages.Find(choice)?.Code ?? "";
        if (code == LanguageChoice) return Task.CompletedTask;
        var before = CurrentLanguage;
        LanguageChoice = code;
        _preferences.Set<string?>(LanguageKey, code.Length == 0 ? null : code);
        var language = CurrentLanguage;
        if (language == before) return Task.CompletedTask;
        Apply(language);
        OnPropertyChanged(nameof(CurrentLanguage));
        return _game is null ? Task.CompletedTask : ReloadInLanguageAsync(language);
    }

    private async Task ReloadInLanguageAsync(AppLanguage language)
    {
        var section = IsTransient(CurrentSection) ? Section.Settings : CurrentSection;
        IsLoading = true;
        try
        {
            LoadingText = L.T("Loading game data in your language…");
            _game = await _gameData.LoadAsync(false, new Progress<string>(t => LoadingText = t), CancellationToken.None);
            OnPropertyChanged(nameof(PatchText));
            CreatePages();
            IsLoading = false;
            PublishHomeWidgets();
            await NavigateAsync(section);
            ShowToast(L.F("Language: {0}", language.NativeName), ToastKind.Success);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Switching to {Language} failed", language.Code);
            IsLoading = false;
            // The texts are switched; the game data stays in the language it was loaded in until it can be downloaded.
            CreatePages();
            await NavigateAsync(section);
            ShowToast(L.T("Couldn't download the game data in this language; champions, items and runes stay as they were until it can be."), ToastKind.Warning);
        }
    }
}
