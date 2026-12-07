using Microsoft.Extensions.DependencyInjection;
using RosterControl.Data;
using RosterControl.Desktop.Services;
using RosterControl.Desktop.Views;
using RosterControl.UI;
using RosterControl.UI.Services;

namespace RosterControl.Desktop;

/// <summary>What the Windows app adds to the shared app: Velopack updates, Explorer, the League client (Draft sync) and the main window.</summary>
public static class DesktopPlatform
{
    public static IServiceCollection AddDesktopPlatform(this IServiceCollection services)
    {
        services.AddSingleton<IAppUpdater, AppUpdateService>();
        services.AddSingleton<ISystemLauncher, DesktopLauncher>();
        services.AddSingleton<ILeagueClient, DesktopLeagueClient>();
        return services;
    }

    /// <summary>Makes the shared App open <see cref="MainWindow"/> at startup.</summary>
    public static void UseMainWindow() =>
        App.CreateMainWindow = (services, vm) => new MainWindow(services.GetRequiredService<PreferencesStore>()) { DataContext = vm };
}
