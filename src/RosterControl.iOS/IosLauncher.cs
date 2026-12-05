using Foundation;
using RosterControl.UI.Services;
using Serilog;
using UIKit;

namespace RosterControl.iOS;

/// <summary>Opens links in Safari and folders in the Files app (only folders it shows: the app's Documents).</summary>
public sealed class IosLauncher : ISystemLauncher
{
    public bool CanOpenFolders => true;

    public void OpenUrl(string url)
    {
        if (NSUrl.FromString(url) is { } nsUrl) Open(nsUrl);
    }

    /// <summary>Files' own URL scheme opens it at a folder.</summary>
    public void OpenFolder(string path)
    {
        var fileUrl = NSUrl.FromFilename(path.EndsWith('/') ? path : path + "/");
        if (fileUrl.AbsoluteString is { } text && NSUrl.FromString("shareddocuments" + text[text.IndexOf(':')..]) is { } filesUrl)
            Open(filesUrl);
    }

    public void RevealFile(string path)
    {
        if (Path.GetDirectoryName(path) is { } dir) OpenFolder(dir);
    }

    /// <summary>Not used: files the app saves on iOS go to the share sheet instead.</summary>
    public void OpenFile(string path) => Log.Information("Opening files isn't supported on iOS: {Path}", path);

    private static void Open(NSUrl url) =>
        UIApplication.SharedApplication.OpenUrl(url, new UIApplicationOpenUrlOptions(), ok =>
        {
            if (!ok) Log.Warning("iOS couldn't open {Url}", url.AbsoluteString);
        });
}
