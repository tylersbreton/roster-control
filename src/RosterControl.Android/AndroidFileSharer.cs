using Android.Content;
using RosterControl.UI.Services;
using Serilog;

namespace RosterControl.Android;

/// <summary>
/// Android's share sheet for files the app makes (backups, shared rosters, images, spreadsheets): Drive, Files, Gmail,
/// Quick Share, messaging apps and the rest. The file goes through the app's FileProvider, readable only by the app
/// the user picks.
/// </summary>
public sealed class AndroidFileSharer(Context context) : IFileSharer
{
    private const string Authority = "com.tylersbreton.rostercontrol.files";

    public bool IsSupported => true;

    public Task<bool> ShareFileAsync(string path, string title)
    {
        try
        {
            var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(context, Authority, new Java.IO.File(path));
            var send = new Intent(Intent.ActionSend);
            send.SetType(MimeType(path));
            send.PutExtra(Intent.ExtraStream, uri);
            send.PutExtra(Intent.ExtraTitle, title);
            send.AddFlags(ActivityFlags.GrantReadUriPermission);
            var chooser = Intent.CreateChooser(send, title)!;
            chooser.AddFlags(ActivityFlags.NewTask | ActivityFlags.GrantReadUriPermission);
            context.StartActivity(chooser);
            // Android doesn't say whether the file was sent: the sheet opening is as far as the app can tell.
            return Task.FromResult(true);
        }
        catch (Exception ex) when (ex is ActivityNotFoundException or Java.Lang.IllegalArgumentException)
        {
            Log.Warning(ex, "Couldn't share {Path}", path);
            return Task.FromResult(false);
        }
    }

    private static string MimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" => "application/json",
        ".png" => "image/png",
        ".csv" => "text/csv",
        ".txt" => "text/plain",
        _ => "application/octet-stream",
    };
}
