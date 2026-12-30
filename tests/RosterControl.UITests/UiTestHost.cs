using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RosterControl.Core.Abstractions;
using RosterControl.Desktop;
using RosterControl.UI;
using RosterControl.UI.Services;

[assembly: Avalonia.Headless.AvaloniaTestApplication(typeof(RosterControl.UITests.UiTestHost))]

namespace RosterControl.UITests;

/// <summary>
/// Boots the real application (same App, styles, view models and services) on Avalonia's headless platform with Skia
/// rendering so frames can be captured. Uses a throw-away data folder; the image/data cache is kept between runs.
/// </summary>
public static class UiTestHost
{
    private static IHost? _host;

    /// <summary>The shared data folder, whose downloaded game data and images every run reuses.</summary>
    private static readonly string SharedRoot = Path.Combine(Path.GetTempPath(), "rostercontrol-uitests");

    /// <summary>
    /// This run's data folder: the shared one, or its own (ROSTERCONTROL_UITEST_ROOT) when tools/ui-tests.mjs runs groups
    /// of tests side by side, each starting from a copy of the shared download cache.
    /// </summary>
    public static string Root { get; } = Environment.GetEnvironmentVariable("ROSTERCONTROL_UITEST_ROOT") is { Length: > 0 } own ? own : SharedRoot;
    public static IServiceProvider Services => _host!.Services;

    public static string ScreenshotDirectory
    {
        get
        {
            var dir = Path.Combine(FindRepoRoot(), "artifacts", "screenshots");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        // Fresh database per run; downloaded game data and images are reused.
        // A run of its own: copy what the shared cache has that this one lacks (tools/ui-tests.mjs links the images
        // folder instead, as copying 1,300 images per process makes the virus scanner check each one on first use).
        if (Root != SharedRoot && Directory.Exists(Path.Combine(SharedRoot, "cache")))
            foreach (var dir in Directory.EnumerateDirectories(Path.Combine(SharedRoot, "cache")))
            {
                var own = Path.Combine(Root, "cache", Path.GetFileName(dir));
                if (!Directory.Exists(own)) CopyDirectory(dir, own);
            }
        foreach (var f in new[] { "roster.db", "roster.db-journal", "roster.db-wal", "roster.db-shm", "sync.json" })
        {
            var path = Path.Combine(Root, f);
            if (File.Exists(path)) File.Delete(path);
        }
        if (Directory.Exists(Path.Combine(Root, "backups"))) Directory.Delete(Path.Combine(Root, "backups"), true);
        _host = AppHost.Build(new AppPaths(Root), services =>
        {
            services.AddDesktopPlatform();
            services.AddSingleton<IMetaStatsService>(new FakeMetaStats());
            services.AddSingleton<RosterControl.Core.GameData.IPatchChangesService>(new FakePatchChanges());
            services.AddSingleton<RosterControl.Core.GameData.INextPatchService>(new FakeNextPatch());
            services.AddSingleton<IShareCodeService>(new FakeShareCodes());
            services.AddSingleton<IFeedbackService>(new FakeFeedback());
            services.AddSingleton<IBuildGallery>(new FakeBuildGallery());
            services.AddSingleton<ISyncServer>(new FakeSyncServer());
            services.AddSingleton<IErrorReportService>(new FakeErrorReports());
            services.AddSingleton<RosterControl.UI.Services.ITipJar>(new FakeTipJar());
            services.AddSingleton<RosterControl.UI.Services.IHomeWidgets>(new FakeHomeWidgets());
            services.AddSingleton<RosterControl.UI.Services.ILeagueClient>(new FakeLeagueClient());
            services.AddSingleton<IRiotService>(new FakeRiot());
            services.AddSingleton<IDiscordWebhook>(new FakeDiscord());
        });
        App.Host = _host;
        // Timelines in the background only where a test checks them (and then without waiting between them).
        RosterControl.UI.ViewModels.MainWindowViewModel.FetchTimelinesInBackground = false;
        RosterControl.UI.ViewModels.MainWindowViewModel.RefreshOnVisit = false;
        RosterControl.UI.ViewModels.MainWindowViewModel.TimelineSpacing = TimeSpan.Zero;
        var log = new StreamWriter(Path.Combine(Root, "avalonia-uitests.log"), append: false) { AutoFlush = true };
        Dispatcher.UIThread.UnhandledException += (_, e) => log.WriteLine("UNHANDLED: " + e.Exception);
        return AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .LogToTextWriter(log, Avalonia.Logging.LogEventLevel.Warning)
            // A tap is a tap however long a stall inside it lasts; a long press says so (TouchBegin with hold). Once the
            // platform is up: the drag code's statics need it.
            .AfterSetup(_ => RosterControl.UI.Controls.Dnd.HoldToDrag = TimeSpan.FromHours(1));
    }

    /// <summary>Runs an async operation on the UI thread while pumping the dispatcher.</summary>
    public static T Run<T>(Func<Task<T>> action, int timeoutSeconds = 180)
    {
        var task = action();
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("UI operation timed out");
            Dispatcher.UIThread.RunJobs();
            if (!task.IsCompleted) Thread.Sleep(1);
        }
        return task.GetAwaiter().GetResult();
    }

    public static void Run(Func<Task> action, int timeoutSeconds = 180) => Run(async () =>
    {
        await action();
        return 0;
    }, timeoutSeconds);

    /// <summary>How long a <see cref="Settle"/> round lets background work (database, decoding) run. Was 25 ms.</summary>
    private const int RoundMilliseconds = 4;

    /// <summary>
    /// Runs <paramref name="rounds"/> frames (queued work, layout, a render tick) with a short pause between them, then
    /// waits for images still decoding so a capture doesn't miss them. Wait for anything slower with
    /// <see cref="WaitUntil"/>.
    /// </summary>
    public static void Settle(int rounds = 10)
    {
        for (var i = 0; i < rounds; i++) Pump(RoundMilliseconds);
        if (_host?.Services.GetService<AssetImageService>() is { } images && ImagesLoading(images) > 0)
        {
            var clock = Stopwatch.StartNew();
            while (ImagesLoading(images) > 0 && clock.ElapsedMilliseconds < 5000) Pump(1);
            // tools/ui-tests.mjs lists these at the end: a slow run is usually images that won't load.
            if (clock.ElapsedMilliseconds > 1000)
                File.AppendAllText(Path.Combine(Root, "slow-images.log"), $"{DateTime.Now:HH:mm:ss} waited {clock.ElapsedMilliseconds} ms for {string.Join(", ", images.LoadingKeys)}\n");
            if (clock.ElapsedMilliseconds >= 5000) GaveUpOn.UnionWith(images.LoadingKeys);
            // Their results arrive through the dispatcher: one more frame to show them.
            Pump(1);
        }
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Puts a finger down. Taps never pick a card up here (see <see cref="BuildAvaloniaApp"/>); with <paramref name="hold"/>
    /// the press uses the app's own hold delay, so running the dispatcher's loop past it makes a long press.
    /// </summary>
    public static Avalonia.Headless.IHeadlessTouchPointer TouchBegin(Avalonia.Controls.TopLevel window, Point at, bool hold)
    {
        var tapHold = RosterControl.UI.Controls.Dnd.HoldToDrag;
        if (hold) RosterControl.UI.Controls.Dnd.HoldToDrag = RosterControl.UI.Controls.Dnd.DefaultHoldToDrag;
        try
        {
            return window.TouchBegin(at);
        }
        finally
        {
            RosterControl.UI.Controls.Dnd.HoldToDrag = tapHold;
        }
    }

    /// <summary>Images a wait already gave up on: waiting 5 s for each again in every frame turned one stuck image into a
    /// 20-minute run (a loop of 300 frames).</summary>
    private static readonly HashSet<string> GaveUpOn = [];

    /// <summary>Images still loading, less the ones a wait gave up on.</summary>
    internal static int ImagesLoading(AssetImageService images) => images.LoadingKeys.Count(k => !GaveUpOn.Contains(k));

    /// <summary>Pumps frames until <paramref name="condition"/> holds or <paramref name="timeoutSeconds"/> pass; false on timeout.</summary>
    public static bool WaitUntil(Func<bool> condition, double timeoutSeconds = 10)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed.TotalSeconds > timeoutSeconds) return false;
            Pump(2);
        }
        Dispatcher.UIThread.RunJobs();
        return true;
    }

    private static void Pump(int sleepMilliseconds)
    {
        // The headless dispatcher only fires due timers (a binding's Delay, debounces) while it runs a job: one to run,
        // so a timer doesn't wait for unrelated work such as images loading.
        Dispatcher.UIThread.Post(static () => { }, DispatcherPriority.Background);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if (sleepMilliseconds > 0) Thread.Sleep(sleepMilliseconds);
    }

    // Windows sleeps in steps of the system timer (15.6 ms by default), so a 1–4 ms pause would take 15.6. 1 ms steps
    // for this process while the tests run.
    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint milliseconds);

    static UiTestHost()
    {
        if (OperatingSystem.IsWindows()) timeBeginPeriod(1);
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RosterControl.sln"))) dir = dir.Parent;
        return dir?.FullName ?? AppContext.BaseDirectory;
    }
}
