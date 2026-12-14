using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RosterControl.Core.Abstractions;
using RosterControl.Data;
using RosterControl.UI.Services;
using RosterControl.UI.ViewModels;
using RosterControl.Integrations;
using Serilog;

namespace RosterControl.UI;

public static class AppHost
{
    /// <param name="configure">
    /// The platform's services (<see cref="IAppUpdater"/>, <see cref="ISystemLauncher"/>, <see cref="IFileSharer"/>) and test overrides; anything not
    /// registered falls back to a version that does nothing.
    /// </param>
    public static IHost Build(IAppPaths paths, Action<IServiceCollection>? configure = null)
    {
        // DisableDefaults: no appsettings.json or environment config files — zero configuration.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, ApplicationName = "RosterControl" });
        builder.Services.AddSerilog();
        if (OperatingSystem.IsIOS()) ClientIdentity.Platform = DeviceInfo.IsPhone ? "iPhone" : "iPad";
        builder.Services.AddSingleton(paths);
        builder.Services.AddRosterIntegrations();
        builder.Services.AddRosterData();
        builder.Services.AddSingleton<AssetImageService>();
        builder.Services.AddSingleton<SaveCoordinator>();
        builder.Services.AddSingleton<MainWindowViewModel>();
        configure?.Invoke(builder.Services);
        builder.Services.TryAddSingleton<IAppUpdater, NoAppUpdater>();
        builder.Services.TryAddSingleton<ISystemLauncher, NoSystemLauncher>();
        builder.Services.TryAddSingleton<IFileSharer, NoFileSharer>();
        builder.Services.TryAddSingleton<ITipJar, NoTipJar>();
        builder.Services.TryAddSingleton<IHomeWidgets, NoHomeWidgets>();
        builder.Services.TryAddSingleton<ILeagueClient, NoLeagueClient>();
        return builder.Build();
    }
}
