using Avalonia;
using Avalonia.iOS;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RosterControl.Core.Abstractions;
using RosterControl.UI;
using RosterControl.UI.Services;
using Serilog;
using Serilog.Events;
using UIKit;

namespace RosterControl.iOS;

/// <summary>
/// Starts the shared app: builds the services (database, game data, preferences) before Avalonia creates
/// <see cref="App"/>, which then shows <see cref="UI.Views.MainView"/> full screen.
/// </summary>
[Register("AppDelegate")]
#pragma warning disable CA1711 // the name UIKit expects
public partial class AppDelegate : AvaloniaAppDelegate<App>
#pragma warning restore CA1711
{
    private static IHost? _host;

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        StartServices();
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }

    private static void StartServices()
    {
        if (_host is not null) return;
        UseIosLanguage();
        // Library/Application Support: private to the app, kept by iCloud and device backups, not shown in Files.
        // Backups go in Documents, which the Files app shows (On My iPhone → Roster Control), so they can be copied off.
        var support = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory, NSSearchPathDomain.User)[0].Path!;
        var documents = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User)[0].Path!;
        var root = Path.Combine(support, AppPaths.ApplicationFolderName);
        var paths = new AppPaths(root, Path.Combine(documents, "Backups"));
        MoveOldBackups(Path.Combine(root, "backups"), paths.BackupDirectory);
        DeviceInfo.InboxDirectory = Path.Combine(documents, "Inbox");
        ClearInbox(DeviceInfo.InboxDirectory);
        DeviceInfo.IsPhone = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Phone;
        // Size classes, as UIKit apps use them: an iPhone on its side has a compact height (tab bar stays at the bottom),
        // a large screen in landscape doesn't. Read from the window's scene each time the layout changes.
        DeviceInfo.IsCompactHeight = () =>
            UIApplication.SharedApplication.ConnectedScenes.ToArray().OfType<UIWindowScene>().FirstOrDefault()?.TraitCollection.VerticalSizeClass switch
            {
                UIUserInterfaceSizeClass.Compact => true,
                UIUserInterfaceSizeClass.Regular => false,
                _ => null,
            };
        // English, as the key the Settings text translates (the Files app's own name for it in each language).
        DeviceInfo.FilesLocation = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad ? "On My iPad" : "On My iPhone";
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(Path.Combine(paths.LogDirectory, "roster-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 10,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            // Errors that could become a report, if the user agrees (Settings → Error reports); crashes wait for the next launch.
            .WriteTo.Sink(ErrorReportSink.Instance)
            .CreateLogger();
        ErrorReportSink.Instance.PendingFolder = paths.Root;
        Log.Information("Roster Control (iOS) starting; data folder {Root}", paths.Root);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error(e.Exception, "Unobserved task exception");

        // Tips: the payment queue is watched from launch, as Apple asks (a tip approved later still gets finished).
        var tips = new IosTipJar();
        StoreKit.SKPaymentQueue.DefaultQueue.AddTransactionObserver(tips);
        _host = AppHost.Build(paths, services =>
        {
            services.AddSingleton<ISystemLauncher, IosLauncher>();
            services.AddSingleton<IFileSharer, IosFileSharer>();
            services.AddSingleton<ITipJar>(tips);
            services.AddSingleton<IHomeWidgets>(new IosHomeWidgets());
        });
        App.Host = _host;
        _host.Start();
    }

    /// <summary>
    /// The language iOS chose for this app (Settings → Roster Control → Language, else the device's first language that
    /// the app lists in CFBundleLocalizations), with the region ("es-MX", "zh-Hant-TW"), as the app's "System default".
    /// </summary>
    private static void UseIosLanguage()
    {
        if (NSLocale.PreferredLanguages.FirstOrDefault() is not { Length: > 0 } preferred) return;
        try
        {
            var culture = System.Globalization.CultureInfo.GetCultureInfo(preferred);
            System.Globalization.CultureInfo.CurrentUICulture = culture;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            // An identifier .NET doesn't know: keep the culture the runtime picked.
        }
    }

    /// <summary>Copies of files opened in earlier sessions (already copied into the app when they were opened).</summary>
    private static void ClearInbox(string inbox)
    {
        try
        {
            if (Directory.Exists(inbox)) Directory.Delete(inbox, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Information(ex, "Couldn't clear {Inbox}", inbox);
        }
    }

    /// <summary>Builds before backups moved to Documents kept them inside the app: move them where Files shows them.</summary>
    private static void MoveOldBackups(string oldDir, string newDir)
    {
        try
        {
            if (!Directory.Exists(oldDir)) return;
            foreach (var file in Directory.EnumerateFiles(oldDir, "*.json"))
            {
                var target = Path.Combine(newDir, Path.GetFileName(file));
                if (!File.Exists(target)) File.Move(file, target);
            }
            if (!Directory.EnumerateFileSystemEntries(oldDir).Any()) Directory.Delete(oldDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Couldn't move the old backups to {Dir}", newDir);
        }
    }
}
