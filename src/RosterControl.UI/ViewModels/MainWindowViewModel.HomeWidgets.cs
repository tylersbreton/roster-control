using Microsoft.Extensions.Logging;
using RosterControl.Core.Rules;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The home-screen widgets (iOS, Android): today's games and LP, and the goals. The app writes what they show whenever the
/// games, the rank, the goals or the language change; the widgets themselves only lay it out (and switch to "no games
/// yet today" at midnight on their own).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private string? _lastWidgetJson;

    /// <summary>What the widgets show now; null until the game data is in (the goals' champion names need it).</summary>
    internal HomeWidgetSnapshot? HomeWidgetSnapshot(DateTimeOffset now)
    {
        if (_game is null) return null;
        var texts = new HomeWidgetTexts(
            Today: L.T("Today"),
            Goals: L.T("Goals"),
            NoGamesToday: L.T("No games yet today"),
            NoGamesRecord: PlayerStatsFormat.Record(0, 0),
            NoGoals: L.T("Set goals on the Rank page."),
            Connect: L.T("Add your Riot account in Roster Control to see your games here."),
            MoreGoals: L.T("+{0} more"));
        var day = DateOnly.FromDateTime(now.ToLocalTime().DateTime);
        if (RiotAccount is not { } account)
            return new HomeWidgetSnapshot { UpdatedAt = now, Day = day.ToString("yyyy-MM-dd"), Connected = false, Texts = texts };

        var today = HomeWidgetDay.For(RiotHistory, RankSnapshots, account.Puuid, day);
        var queue = HomeWidgetDay.RankQueue(RiotHistory);
        var todayView = new HomeWidgetToday(
            Wins: today.Wins,
            Losses: today.Losses,
            Record: PlayerStatsFormat.Record(today.Wins, today.Losses),
            Lp: today.Lp is { } lp ? PlayerStatsFormat.LpChange(lp, today.LpSpansEarlier) : null,
            LpSign: Math.Sign(today.Lp ?? 0),
            LpNote: today.LpSpansEarlier ? L.T("* includes games from before today: the app last saw your rank before them.") : null,
            Rank: today.Rank is { } r ? RankText(r) : L.T("Unranked"),
            Tier: today.Rank?.Tier,
            Queue: queue == "RANKED_FLEX_SR" ? L.T("Flex") : L.T("Solo/Duo"),
            Games: today.Games == 0 ? L.T("No games yet today") : L.P("{0} game today", "{0} games today", today.Games));

        // A daily habit starts over at midnight: what it shows then, so the widget can switch without the app.
        var midnight = new DateTimeOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue)));
        var names = _game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Name);
        var snapshots = RankSnapshots;
        var goals = GoalViewModels().Select(g =>
        {
            GoalViewModel? next = g.Goal.Kind == GoalKind.Habit
                ? new GoalViewModel(this, g.Goal, Goals.Progress(g.Goal, RiotHistory, snapshots, midnight.AddMinutes(1)), key => names.GetValueOrDefault(key))
                : null;
            return new HomeWidgetGoal(g.Goal.Id, g.Title, g.ProgressText, Math.Clamp(g.Percent / 100, 0, 1), g.Reached, g.Goal.Kind.ToString(),
                next?.ProgressText, next is null ? null : Math.Clamp(next.Percent / 100, 0, 1), next?.Reached);
        }).ToList();

        return new HomeWidgetSnapshot
        {
            UpdatedAt = now,
            Day = day.ToString("yyyy-MM-dd"),
            Connected = true,
            Account = account.RiotId,
            Today = todayView,
            Goals = goals,
            Texts = texts,
        };
    }

    /// <summary>Hands the widgets the latest snapshot, when it changed (each publish asks the system to redraw them).</summary>
    internal void PublishHomeWidgets()
    {
        if (!_homeWidgets.IsSupported || HomeWidgetSnapshot(DateTimeOffset.Now) is not { } snapshot) return;
        // Compared without the time it was written: only a change in what they show is worth a redraw.
        var content = (snapshot with { UpdatedAt = default }).ToJson();
        if (content == _lastWidgetJson) return;
        _lastWidgetJson = content;
        try
        {
            _homeWidgets.Publish(snapshot.ToJson());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't update the home-screen widgets");
        }
    }
}
