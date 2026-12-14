using System.Runtime.InteropServices;
using Foundation;
using RosterControl.UI.Services;

namespace RosterControl.iOS;

/// <summary>
/// The Home Screen and Lock Screen widgets (RosterControl.iOS.Widgets): what they show goes to the App Group's container,
/// which the extension reads, then WidgetKit is asked to redraw them. Nothing leaves the device. Without the App Group
/// (a device build before the extension had its own profile) there are no widgets and nothing is written.
/// </summary>
public sealed class IosHomeWidgets : IHomeWidgets
{
    private const string AppGroup = "group.com.tylersbreton.rostercontrol";
    private const string FileName = "widgets/home.json";

    private readonly string? _folder = NSFileManager.DefaultManager.GetContainerUrl(AppGroup)?.Path;

    public bool IsSupported => _folder is not null && OperatingSystem.IsIOSVersionAtLeast(17);

    public void Publish(string json)
    {
        if (_folder is null) return;
        var path = Path.Combine(_folder, FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Written whole, then swapped in: the widget never reads half a file.
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
        try
        {
            ReloadAllTimelines();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // A build without the bridge: the widgets catch up on their own at midnight.
        }
    }

    [DllImport("@rpath/RosterWidgetCenter.framework/RosterWidgetCenter", EntryPoint = "rc_widgets_reload")]
    private static extern void ReloadAllTimelines();
}
