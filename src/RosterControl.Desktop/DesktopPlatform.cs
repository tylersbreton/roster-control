using Microsoft.Extensions.DependencyInjection;
using RosterControl.Data;
using RosterControl.Desktop.Services;
using RosterControl.Desktop.Views;
using RosterControl.UI;
using RosterControl.UI.Services;

namespace RosterControl.Desktop;

/// <summary>What the desktop app (Windows and Mac) adds to the shared app: Velopack updates, Explorer or Finder, the League client (Draft sync, Windows) and the main window.</summary>
public static class DesktopPlatform
{
    public static IServiceCollection AddDesktopPlatform(this IServiceCollection services)
    {
        services.AddSingleton<IAppUpdater, AppUpdateService>();
        services.AddSingleton<ISystemLauncher, DesktopLauncher>();
        // Draft sync with the League client: Windows only for now (the Mac app comes without it; see the backlog).
        if (OperatingSystem.IsWindows()) services.AddSingleton<ILeagueClient, DesktopLeagueClient>();
        return services;
    }

    /// <summary>Makes the shared App open <see cref="MainWindow"/> at startup.</summary>
    public static void UseMainWindow() =>
        App.CreateMainWindow = (services, vm) => new MainWindow(services.GetRequiredService<PreferencesStore>()) { DataContext = vm };
}
