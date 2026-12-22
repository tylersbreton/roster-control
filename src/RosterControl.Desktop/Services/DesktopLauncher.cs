using System.Diagnostics;
using RosterControl.UI.Services;

namespace RosterControl.Desktop.Services;

/// <summary>Opens links, files and folders with the system's default apps (Explorer on Windows, Finder on a Mac).</summary>
public sealed class DesktopLauncher : ISystemLauncher
{
    public void OpenUrl(string url) => Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }, url);

    public void OpenFile(string path) => Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }, path);

    public void OpenFolder(string path) => Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }, path);

    /// <summary>Shows the file selected in Explorer, or in Finder on a Mac.</summary>
    public void RevealFile(string path) => Start(OperatingSystem.IsMacOS()
        ? new ProcessStartInfo("open", ["-R", path]) { UseShellExecute = false }
        : new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }, path);

    private static void Start(ProcessStartInfo info, string target)
    {
        try
        {
            Process.Start(info);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Could not open {Target}", target);
        }
    }
}
