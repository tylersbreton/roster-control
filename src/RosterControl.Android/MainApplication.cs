using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using RosterControl.Core.Abstractions;
using RosterControl.Integrations;
using RosterControl.UI;
using RosterControl.UI.Services;
using Serilog;
using Serilog.Events;

namespace RosterControl.Android;

/// <summary>
/// Starts the shared app: builds the services (database, game data, preferences) before Avalonia creates
/// <see cref="App"/>, which then shows <see cref="UI.Views.MainView"/> full screen in <see cref="MainActivity"/>.
/// </summary>
[Application]
public sealed class MainApplication : AvaloniaAndroidApplication<App>
{
    private static IHost? _host;

    public MainApplication(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        StartServices(this);
        // A widget's update starts the process too: no downloads or Riot refresh until the app is opened.
        App.StartWhenShown = true;
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }

    private static void StartServices(global::Android.Content.Context context)
    {
        if (_host is not null) return;
        // Google Play's pre-launch report runs each test build on its Firebase Test Lab devices, which set this system
        // setting: their requests are counted as "Android Test Lab" so the admin dashboard keeps them apart from people.
        try
        {
            if (global::Android.Provider.Settings.System.GetString(context.ContentResolver, "firebase.test.lab") == "true")
                ClientIdentity.Platform = "Android Test Lab";
        }
        catch (Exception)
        {
            // Not readable here: an ordinary Android device.
        }
        // The app's own storage: private to it and kept by Android's backup. Backups go in its folder on shared storage
        // (Android/data/…/files/Backups), which a computer sees over USB; the share sheet copies them anywhere else.
        var root = Path.Combine(context.FilesDir!.AbsolutePath, AppPaths.ApplicationFolderName);
        var external = context.GetExternalFilesDir(null)?.AbsolutePath ?? root;
        var paths = new AppPaths(root, Path.Combine(external, "Backups"));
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
        Log.Information("Roster Control (Android) starting; data folder {Root}", paths.Root);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Fatal(e.ExceptionObject as Exception, "Unhandled exception");
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error(e.Exception, "Unobserved task exception");
        // Feedback names the device (e.g. "Google Pixel 9"), as the iOS app says iPhone or iPad.
        var maker = global::Android.OS.Build.Manufacturer ?? "";
        var model = global::Android.OS.Build.Model ?? "";
        UI.ViewModels.FeedbackViewModel.AndroidDevice = model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) || maker.Length == 0
            ? (model.Length > 0 ? model : "Android")
            : $"{char.ToUpperInvariant(maker[0])}{maker[1..]} {model}";

        // Android 12 and later: "Match my wallpaper" uses Material You's main colour (accent 1 at tone 70, about as light
        // as the default gold, so the app's light and dark shades derive from it the same way).
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            AppTheme.SystemAccent = () =>
            {
                var c = context.Resources!.GetColor(global::Android.Resource.Color.SystemAccent1300, null);
                return Avalonia.Media.Color.FromRgb(c.R, c.G, c.B);
            };

        _host = AppHost.Build(paths, services =>
        {
            services.AddSingleton<ISystemLauncher>(new AndroidLauncher(context));
            services.AddSingleton<IFileSharer>(new AndroidFileSharer(context));
            services.AddSingleton<ITipJar>(new AndroidTipJar(context));
            services.AddSingleton<IHomeWidgets>(new AndroidHomeWidgets(context));
        });
        App.Host = _host;
        _host.Start();
    }
}
