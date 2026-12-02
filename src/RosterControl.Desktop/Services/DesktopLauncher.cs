using System.Diagnostics;
using RosterControl.UI.Services;

namespace RosterControl.Desktop.Services;

/// <summary>Opens links, files and folders with Windows' default apps and Explorer.</summary>
public sealed class DesktopLauncher : ISystemLauncher
{
    public void OpenUrl(string url) => Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }, url);

    public void OpenFile(string path) => Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }, path);

    public void OpenFolder(string path) => Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }, path);

    public void RevealFile(string path) => Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }, path);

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
