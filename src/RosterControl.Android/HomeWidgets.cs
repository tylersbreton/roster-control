using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using RosterControl.Core.Rules;
using RosterControl.UI.Services;

namespace RosterControl.Android;

/// <summary>
/// The home-screen widgets (Material app widgets): the app writes what they show (<see cref="HomeWidgetSnapshot"/>, already
/// in its language) to its own files and redraws them; the widgets read it back when Android asks (every 30 minutes, at
/// midnight, after a reboot). Nothing leaves the device.
/// </summary>
public sealed class AndroidHomeWidgets(Context context) : IHomeWidgets
{
    public bool IsSupported => true;

    public void Publish(string json)
    {
        var path = HomeWidgetViews.SnapshotPath(context);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Written whole, then swapped in: a widget reading it meanwhile gets the old one, never half a file.
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
        HomeWidgetViews.UpdateAll(context);
    }
}

/// <summary>Today's games and LP (2×2).</summary>
[BroadcastReceiver(Name = "com.tylersbreton.rostercontrol.TodayWidget", Label = "@string/widget_today_name", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_today_info")]
public sealed class TodayWidget : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
    {
        if (context is null || manager is null || ids is null) return;
        var snapshot = HomeWidgetViews.Read(context);
        foreach (var id in ids) manager.UpdateAppWidget(id, HomeWidgetViews.Today(context, snapshot, manager.GetAppWidgetOptions(id)));
        HomeWidgetViews.ScheduleMidnight(context);
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? manager, int id, Bundle? options)
    {
        if (context is null || manager is null) return;
        manager.UpdateAppWidget(id, HomeWidgetViews.Today(context, HomeWidgetViews.Read(context), options));
    }
}

/// <summary>Goal progress (4×2).</summary>
[BroadcastReceiver(Name = "com.tylersbreton.rostercontrol.GoalsWidget", Label = "@string/widget_goals_name", Exported = true)]
[IntentFilter([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/widget_goals_info")]
public sealed class GoalsWidget : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? manager, int[]? ids)
    {
        if (context is null || manager is null || ids is null) return;
        var snapshot = HomeWidgetViews.Read(context);
        foreach (var id in ids) manager.UpdateAppWidget(id, HomeWidgetViews.Goals(context, snapshot, manager.GetAppWidgetOptions(id)));
        HomeWidgetViews.ScheduleMidnight(context);
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? manager, int id, Bundle? options)
    {
        if (context is null || manager is null) return;
        manager.UpdateAppWidget(id, HomeWidgetViews.Goals(context, HomeWidgetViews.Read(context), options));
    }
}

/// <summary>Builds the widgets' views from the snapshot.</summary>
internal static class HomeWidgetViews
{
    public static string SnapshotPath(Context context) => Path.Combine(context.FilesDir!.AbsolutePath, "widgets", "home.json");

    public static HomeWidgetSnapshot? Read(Context context)
    {
        try
        {
            var path = SnapshotPath(context);
            return File.Exists(path) ? HomeWidgetSnapshot.FromJson(File.ReadAllText(path)) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Redraws every placed widget of both kinds.</summary>
    public static void UpdateAll(Context context)
    {
        var manager = AppWidgetManager.GetInstance(context)!;
        var snapshot = Read(context);
        foreach (var id in Ids<TodayWidget>(context, manager)) manager.UpdateAppWidget(id, Today(context, snapshot, manager.GetAppWidgetOptions(id)));
        foreach (var id in Ids<GoalsWidget>(context, manager)) manager.UpdateAppWidget(id, Goals(context, snapshot, manager.GetAppWidgetOptions(id)));
    }

    private static int[] Ids<T>(Context context, AppWidgetManager manager) where T : AppWidgetProvider =>
        manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(T)))) ?? [];

    /// <summary>A snapshot from an earlier day: its games aren't today's.</summary>
    private static bool IsOld(HomeWidgetSnapshot s) => s.Day != DateTime.Now.ToString("yyyy-MM-dd");

    /// <summary>
    /// The widget's height in dp as a phone shows it upright (Android's "max height" is the portrait one, "min height" the
    /// landscape one); 110 before the launcher has said.
    /// </summary>
    private static int Height(Bundle? options) =>
        options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight, 0) is > 0 and var h ? h
        : options?.GetInt(AppWidgetManager.OptionAppwidgetMinHeight, 0) is > 0 and var m ? m : 110;

    public static RemoteViews Today(Context context, HomeWidgetSnapshot? s, Bundle? options)
    {
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_today);
        views.SetOnClickPendingIntent(global::Android.Resource.Id.Background, Open(context, "games", 1));
        var ready = s is { Version: <= HomeWidgetSnapshot.CurrentVersion, Connected: true };
        int[] numbers = [Resource.Id.today_record, Resource.Id.today_games, Resource.Id.today_rank, Resource.Id.today_queue];
        foreach (var id in numbers) views.SetViewVisibility(id, ready ? ViewStates.Visible : ViewStates.Gone);
        views.SetViewVisibility(Resource.Id.today_message, ready ? ViewStates.Gone : ViewStates.Visible);
        if (!ready)
        {
            ShowLp(views, null, 0);
            views.SetTextViewText(Resource.Id.today_message, s is { Version: <= HomeWidgetSnapshot.CurrentVersion } ? s.Texts.Connect : context.GetString(Resource.String.widget_open_app));
            if (s is not null) views.SetTextViewText(Resource.Id.today_label, s.Texts.Today);
            return views;
        }

        var t = s!.Today;
        var old = IsOld(s);
        views.SetTextViewText(Resource.Id.today_label, s.Texts.Today);
        views.SetTextViewText(Resource.Id.today_queue, t.Queue);
        views.SetTextViewText(Resource.Id.today_record, old ? s.Texts.NoGamesRecord : t.Record);
        ShowLp(views, old ? null : t.Lp, t.LpSign);
        views.SetTextViewText(Resource.Id.today_games, old ? s.Texts.NoGamesToday : t.Games);
        views.SetTextViewText(Resource.Id.today_rank, t.Rank);
        // Short (a 2×1 or 4×1 widget): the record and LP only.
        var tall = Height(options) >= 100;
        views.SetViewVisibility(Resource.Id.today_games, tall ? ViewStates.Visible : ViewStates.Gone);
        views.SetViewVisibility(Resource.Id.today_rank, tall ? ViewStates.Visible : ViewStates.Gone);
        return views;
    }

    private static void ShowLp(RemoteViews views, string? lp, int sign)
    {
        var shown = lp is null ? 0 : sign > 0 ? Resource.Id.today_lp_up : sign < 0 ? Resource.Id.today_lp_down : Resource.Id.today_lp_flat;
        foreach (var id in new[] { Resource.Id.today_lp_up, Resource.Id.today_lp_down, Resource.Id.today_lp_flat })
        {
            views.SetViewVisibility(id, id == shown ? ViewStates.Visible : ViewStates.Gone);
            if (id == shown) views.SetTextViewText(id, lp);
        }
    }

    private static readonly (int Row, int Title, int Check, int Bar, int BarReached, int Progress)[] GoalRows =
    [
        (Resource.Id.goal1, Resource.Id.goal1_title, Resource.Id.goal1_check, Resource.Id.goal1_bar, Resource.Id.goal1_bar_reached, Resource.Id.goal1_progress),
        (Resource.Id.goal2, Resource.Id.goal2_title, Resource.Id.goal2_check, Resource.Id.goal2_bar, Resource.Id.goal2_bar_reached, Resource.Id.goal2_progress),
        (Resource.Id.goal3, Resource.Id.goal3_title, Resource.Id.goal3_check, Resource.Id.goal3_bar, Resource.Id.goal3_bar_reached, Resource.Id.goal3_progress),
    ];

    public static RemoteViews Goals(Context context, HomeWidgetSnapshot? s, Bundle? options)
    {
        var views = new RemoteViews(context.PackageName, Resource.Layout.widget_goals);
        views.SetOnClickPendingIntent(global::Android.Resource.Id.Background, Open(context, "rank", 2));
        var ready = s is { Version: <= HomeWidgetSnapshot.CurrentVersion, Connected: true };
        var goals = ready ? s!.Goals : [];
        // As many as fit: the header takes about 40dp, each goal about 50dp.
        var fit = Math.Clamp((Height(options) - 40) / 50, 1, GoalRows.Length);
        var shown = Math.Min(goals.Count, fit);
        if (s is not null) views.SetTextViewText(Resource.Id.goals_label, s.Texts.Goals);

        var message = !ready
            ? s is { Version: <= HomeWidgetSnapshot.CurrentVersion } ? s.Texts.Connect : context.GetString(Resource.String.widget_open_app)
            : goals.Count == 0 ? s!.Texts.NoGoals : null;
        views.SetViewVisibility(Resource.Id.goals_message, message is null ? ViewStates.Gone : ViewStates.Visible);
        if (message is not null) views.SetTextViewText(Resource.Id.goals_message, message);

        var more = goals.Count - shown;
        views.SetViewVisibility(Resource.Id.goals_more, more > 0 ? ViewStates.Visible : ViewStates.Gone);
        if (more > 0) views.SetTextViewText(Resource.Id.goals_more, s!.Texts.MoreGoals.Replace("{0}", more.ToString()));

        var old = ready && IsOld(s!);
        for (var i = 0; i < GoalRows.Length; i++)
        {
            var row = GoalRows[i];
            views.SetViewVisibility(row.Row, i < shown ? ViewStates.Visible : ViewStates.Gone);
            if (i >= shown) continue;
            var g = goals[i];
            // A daily habit starts over at midnight.
            var progress = old && g.NewDayProgress is { } p ? p : g.Progress;
            var fraction = old && g.NewDayFraction is { } f ? f : g.Fraction;
            var reached = old && g.NewDayReached is { } r ? r : g.Reached;
            views.SetTextViewText(row.Title, g.Title);
            views.SetTextViewText(row.Progress, progress);
            views.SetViewVisibility(row.Check, reached ? ViewStates.Visible : ViewStates.Gone);
            views.SetViewVisibility(row.Bar, reached ? ViewStates.Gone : ViewStates.Visible);
            views.SetViewVisibility(row.BarReached, reached ? ViewStates.Visible : ViewStates.Gone);
            views.SetProgressBar(row.Bar, 1000, (int)Math.Round(Math.Clamp(fraction, 0, 1) * 1000), false);
        }
        return views;
    }

    /// <summary>Opens the app on a page (rostercontrol://games or rostercontrol://rank).</summary>
    private static PendingIntent Open(Context context, string page, int requestCode)
    {
        var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse($"{ShareCode.UrlScheme}://{page}"));
        intent.SetClass(context, Java.Lang.Class.FromType(typeof(MainActivity)));
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop);
        return PendingIntent.GetActivity(context, requestCode, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    /// <summary>
    /// Redraws the widgets just after midnight (inexact: no special permission, and Android may wait for a moment the
    /// phone is awake anyway), so a new day starts at "no games yet today" without opening the app.
    /// </summary>
    public static void ScheduleMidnight(Context context)
    {
        if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms) return;
        var intent = new Intent(context, typeof(MidnightReceiver));
        var pending = PendingIntent.GetBroadcast(context, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
        var midnight = new DateTimeOffset(DateTime.Today.AddDays(1).AddMinutes(1));
        alarms.Set(AlarmType.Rtc, midnight.ToUnixTimeMilliseconds(), pending);
    }
}

/// <summary>The midnight redraw (see <see cref="HomeWidgetViews.ScheduleMidnight"/>).</summary>
[BroadcastReceiver(Name = "com.tylersbreton.rostercontrol.WidgetMidnight", Exported = false)]
public sealed class MidnightReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        HomeWidgetViews.UpdateAll(context);
        HomeWidgetViews.ScheduleMidnight(context);
    }
}
