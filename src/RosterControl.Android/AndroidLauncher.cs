using Android.Content;
using RosterControl.UI.Services;
using Serilog;

namespace RosterControl.Android;

/// <summary>Opens links in the browser (or the app that handles them). Android has no file manager to open a folder in.</summary>
public sealed class AndroidLauncher(Context context) : ISystemLauncher
{
    public bool CanOpenFolders => false;

    public void OpenUrl(string url)
    {
        try
        {
            var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url));
            intent.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
        }
        catch (ActivityNotFoundException ex)
        {
            Log.Warning(ex, "Nothing on this device opens {Url}", url);
        }
    }

    /// <summary>Not used: files the app saves on Android go to the share sheet instead.</summary>
    public void OpenFile(string path) => Log.Information("Opening files isn't supported on Android: {Path}", path);

    public void OpenFolder(string path) => Log.Information("Opening folders isn't supported on Android: {Path}", path);

    public void RevealFile(string path) => Log.Information("Showing files isn't supported on Android: {Path}", path);
}
