using Android.App;
using Android.Content;
using Android.Content.PM;
using Avalonia.Android;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using RosterControl.UI;
using RosterControl.UI.ViewModels;

namespace RosterControl.Android;

/// <summary>
/// The app's one window. It handles rotation, folding and unfolding, window resizing (split screen, desktop windows)
/// and theme changes itself (no restart), so the shared layout simply follows the new size.
/// </summary>
[Activity(
    Label = "Roster Control",
    Theme = "@style/RosterTheme",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher_round",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ResizeableActivity = true,
    WindowSoftInputMode = global::Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout
        | ConfigChanges.UiMode | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation
        | ConfigChanges.Locale | ConfigChanges.LayoutDirection)]
// A share code's QR code scanned with the camera (rostercontrol://share/CODE), as on iOS.
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "rostercontrol")]
// A backup (.json) or a shared roster (.rcroster) opened from Files, Downloads, Gmail or another app, or sent to the app from
// a share sheet. Android has no type for .rcroster, so other apps hand it over as a binary file (and a path pattern can't pick
// out the extension in a content:// link): the app is offered for binary files, reads what it gets and says so if it isn't
// a roster or backup.
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault, Intent.CategoryBrowsable], DataScheme = "content", DataMimeType = "application/json")]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataScheme = "content", DataMimeType = "application/octet-stream")]
[IntentFilter([Intent.ActionSend], Categories = [Intent.CategoryDefault], DataMimeTypes = ["application/json", "application/octet-stream"])]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>The activity on screen (Google Play's payment sheet opens over it); null while there's none.</summary>
    public static MainActivity? Current { get; private set; }

    protected override void OnCreate(global::Android.OS.Bundle? savedInstanceState)
    {
        Current = this;
        base.OnCreate(savedInstanceState);
        // The process may have started earlier for a widget, without the app's own start (App.StartWhenShown).
        App.StartIfWaiting();
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Current, this)) Current = null;
        base.OnDestroy();
    }

    /// <summary>Back in the app: the wallpaper, and with it Material You's colour, may have changed meanwhile.</summary>
    protected override void OnResume()
    {
        base.OnResume();
        Current = this;
        if (App.Host?.Services.GetService<MainWindowViewModel>() is { } vm) Dispatcher.UIThread.Post(vm.RefreshWallpaperAccent);
    }
}
