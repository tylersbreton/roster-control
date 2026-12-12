using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>Light/dark theme and accent colour (Settings → Display). Applied instantly; stored as preferences.</summary>
public sealed partial class MainWindowViewModel
{
    public const string ThemeKey = "ui.theme";
    public const string AccentKey = "ui.accent";

    private bool _themeLoaded;

    /// <summary>Dark (default), Light, or follow Windows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDarkTheme), nameof(IsLightTheme), nameof(IsSystemTheme))]
    private ThemeMode _theme;

    /// <summary>Accent colour as #RRGGBB (gold by default).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomAccentColor), nameof(AccentText))]
    private string _accent = AppTheme.DefaultAccent;

    public bool IsDarkTheme { get => Theme == ThemeMode.Dark; set { if (value) Theme = ThemeMode.Dark; } }
    public bool IsLightTheme { get => Theme == ThemeMode.Light; set { if (value) Theme = ThemeMode.Light; } }
    public bool IsSystemTheme { get => Theme == ThemeMode.System; set { if (value) Theme = ThemeMode.System; } }

    /// <summary>The presets, after "Match my wallpaper" where Android offers it (Material You).</summary>
    public IReadOnlyList<AccentChoice> AccentChoices { get; } =
    [
        .. AppTheme.HasWallpaperAccent ? [new AccentChoice(L.N("Match my wallpaper"), AppTheme.WallpaperAccent)] : Array.Empty<AccentChoice>(),
        .. AppTheme.Presets.Select(p => new AccentChoice(p.Name, p.Hex)),
    ];

    public string AccentText => AccentChoices.FirstOrDefault(c => c.Hex == Accent)?.Name ?? L.F("Custom {0}", Accent);

    /// <summary>
    /// Android: back in the app, the wallpaper may have changed (and with it Material You's colour): follow it if chosen.
    /// </summary>
    public void RefreshWallpaperAccent()
    {
        foreach (var c in AccentChoices.Where(c => c.IsWallpaper)) c.Refresh();
        if (_themeLoaded && Accent == AppTheme.WallpaperAccent && AppTheme.Resolve(Accent) != AppTheme.Accent)
        {
            ApplyTheme();
            OnPropertyChanged(nameof(CustomAccentColor));
        }
    }

    /// <summary>For the colour picker (any colour).</summary>
    public Color CustomAccentColor
    {
        get => AppTheme.Resolve(Accent);
        set => Accent = AppTheme.Normalize($"#{value.R:X2}{value.G:X2}{value.B:X2}");
    }

    private void LoadTheme()
    {
        // Applied by App at startup; here only the settings shown in Settings.
        var theme = _preferences.Get(ThemeKey, ThemeMode.Dark);
        Theme = Enum.IsDefined(theme) ? theme : ThemeMode.Dark;
        Accent = AppTheme.Normalize(_preferences.Get(AccentKey, AppTheme.DefaultAccent));
        foreach (var c in AccentChoices) c.IsSelected = c.Hex == Accent;
        _themeLoaded = true;
    }

    partial void OnThemeChanged(ThemeMode value)
    {
        if (!_themeLoaded) return;
        _preferences.Set(ThemeKey, value);
        ApplyTheme();
    }

    partial void OnAccentChanged(string value)
    {
        if (!_themeLoaded) return;
        var normalized = AppTheme.Normalize(value);
        if (normalized != value)
        {
            Accent = normalized;
            return;
        }
        _preferences.Set(AccentKey, value);
        foreach (var c in AccentChoices) c.IsSelected = c.Hex == value;
        ApplyTheme();
    }

    [RelayCommand]
    private void SetAccent(string hex) => Accent = AppTheme.Normalize(hex);

    [RelayCommand]
    private void SetTheme(ThemeMode mode) => Theme = mode;

    private void ApplyTheme()
    {
        if (Application.Current is { } app) AppTheme.Apply(app, Theme, Accent);
    }
}

/// <summary>An accent preset in Settings (or "Match my wallpaper", whose colour comes from Android).</summary>
public sealed partial class AccentChoice(string name, string hex) : ObservableObject
{
    /// <summary>Translated when shown (the choices are made before the language is applied).</summary>
    public string Name => L.T(name);
    public string Hex { get; } = hex;
    public bool IsWallpaper => Hex == AppTheme.WallpaperAccent;
    public IBrush Brush => new SolidColorBrush(AppTheme.Resolve(Hex)).ToImmutable();

    public void Refresh() => OnPropertyChanged(nameof(Brush));

    [ObservableProperty]
    private bool _isSelected;
}
