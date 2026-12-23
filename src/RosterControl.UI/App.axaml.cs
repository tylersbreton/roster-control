using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RosterControl.Data;
using RosterControl.UI.Controls;
using RosterControl.UI.Services;
using RosterControl.UI.ViewModels;
using RosterControl.UI.Views;

namespace RosterControl.UI;

public sealed class App : Application
{
    public static IHost? Host { get; set; }

    /// <summary>Creates the main window on desktop (set by the desktop app). Other platforms show <see cref="MainView"/>.</summary>
    public static Func<IServiceProvider, MainWindowViewModel, Window>? CreateMainWindow { get; set; }

    /// <summary>
    /// Android: the process also starts for a home-screen widget's update, with nothing on screen. Then the app's own
    /// start (game data, downloads, the Riot refresh) waits for the window: <see cref="StartIfWaiting"/>, from the activity.
    /// </summary>
    public static bool StartWhenShown { get; set; }

    private static Func<Task>? _waitingStart;
    private static bool _shown;

    /// <summary>The window is up: starts the app if it was waiting for it (<see cref="StartWhenShown"/>), once.</summary>
    public static void StartIfWaiting()
    {
        _shown = true;
        var start = Interlocked.Exchange(ref _waitingStart, null);
        if (start is not null) _ = start();
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        AppTheme.Apply(this, ThemeMode.Dark, AppTheme.DefaultAccent); // replaced by the saved choice once preferences load
        // "Match Windows" switches without a call to Apply: data colours follow.
        ActualThemeVariantChanged += (_, _) => Palette.Restyle(ActualThemeVariant == ThemeVariant.Light);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var services = Host?.Services ?? throw new InvalidOperationException("Host not built.");
        InitializeServices(services);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && CreateMainWindow is { } createWindow)
        {
            var vm = services.GetRequiredService<MainWindowViewModel>();
            desktop.MainWindow = createWindow(services, vm);
            desktop.MainWindow.Activated += (_, _) => vm.OnAppResumed();
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.Exit += (_, _) =>
            {
                services.GetRequiredService<SaveCoordinator>().FlushBlocking();
                services.GetRequiredService<PreferencesStore>().FlushAsync(CancellationToken.None).GetAwaiter().GetResult();
            };
            _ = vm.InitializeAsync();
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
        {
            var vm = services.GetRequiredService<MainWindowViewModel>();
            singleView.MainView = new MainView { DataContext = vm };
            // Phones and tablets: there's no exit. The system can end the app any time after it leaves the screen, so
            // pending edits and preferences are written as soon as it goes to the background.
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            {
                activatable.Deactivated += (_, e) =>
                {
                    if (e.Kind == ActivationKind.Background) _ = FlushAsync(services).ContinueWith(_ => Dispatcher.UIThread.Post(() => _ = vm.OnAppBackgroundAsync()));
                };
                // A backup or shared roster opened from Files, Mail, AirDrop or another app's share sheet; or a share code's
                // QR code scanned with the camera (rostercontrol://share/CODE).
                activatable.Activated += (_, e) =>
                {
                    if (e.Kind == ActivationKind.Background) vm.OnAppResumed();
                    if (e is FileActivatedEventArgs files) _ = vm.ReceiveFilesAsync(files.Files);
                    else if (e is ProtocolActivatedEventArgs link) _ = vm.ReceiveLinkAsync(link.Uri);
                };
            }
            if (StartWhenShown && !_shown) _waitingStart = vm.InitializeAsync;
            else _ = vm.InitializeAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task FlushAsync(IServiceProvider services)
    {
        try
        {
            await services.GetRequiredService<SaveCoordinator>().FlushAsync();
            await services.GetRequiredService<PreferencesStore>().FlushAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Saving before going to the background failed");
        }
    }

    /// <summary>Shared initialisation (also used by the headless UI tests).</summary>
    public static void InitializeServices(IServiceProvider services)
    {
        var preferences = services.GetRequiredService<PreferencesStore>();
        preferences.Load();
        AssetImage.Images = services.GetRequiredService<AssetImageService>();
        if (Current is { } app)
            AppTheme.Apply(app, preferences.Get(MainWindowViewModel.ThemeKey, ThemeMode.Dark), preferences.Get(MainWindowViewModel.AccentKey, AppTheme.DefaultAccent));
    }
}
