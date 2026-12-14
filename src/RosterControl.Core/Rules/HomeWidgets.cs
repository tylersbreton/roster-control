using System.Text.Json;
using System.Text.Json.Serialization;
using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>
/// The player's day so far, for the home-screen widgets: games today (every queue, remakes left out) and the LP the app saw
/// the rank change by today in the main ranked queue (Solo/Duo, else Flex).
/// </summary>
/// <param name="Lp">Null before the LP history starts (no rank seen yet in that queue).</param>
/// <param name="LpSpansEarlier">
/// Today's change includes games from before midnight: the app last saw the rank before they were played, so the first
/// change it saw today covers them too (snapshots, not per game).
/// </param>
public sealed record WidgetDay(int Wins, int Losses, int? Lp, bool LpSpansEarlier, RiotRank? Rank)
{
    public int Games => Wins + Losses;
}

public static class HomeWidgetDay
{
    /// <summary>The rank queue the widgets follow: Solo/Duo when the player has a rank there, else Flex, else Solo/Duo.</summary>
    public static string RankQueue(RiotHistory history) =>
        history.Ranks.Any(r => r.Queue == "RANKED_SOLO_5x5" && r.Tier.Length > 0) ? "RANKED_SOLO_5x5"
        : history.Ranks.Any(r => r.Queue == "RANKED_FLEX_SR" && r.Tier.Length > 0) ? "RANKED_FLEX_SR"
        : "RANKED_SOLO_5x5";

    public static WidgetDay For(RiotHistory history, IReadOnlyList<RankSnapshot> snapshots, string puuid, DateOnly today, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        DateOnly Local(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);

        var mine = history.Matches.Where(m => !m.Remake && Local(m.StartedAt) == today)
            .Select(m => m.Player(puuid)).Where(p => p is not null).ToList();
        var wins = mine.Count(p => p!.Win);

        var queue = RankQueue(history);
        var rank = history.Ranks.FirstOrDefault(r => r.Queue == queue && r.Tier.Length > 0);
        var day = RankDays.For(snapshots.Where(s => s.Puuid == puuid), history, puuid, queue, today, days: 1, zone).LastOrDefault();
        int? lp = day is { Tracked: true } d && d.Day == today ? d.Lp : null;

        // The check before today's first change, and whether ranked games in this queue were played between it and midnight.
        var spans = false;
        if (lp is not null)
        {
            var ordered = snapshots.Where(s => s.Puuid == puuid && s.Queue == queue).OrderBy(s => s.At).ToList();
            var firstToday = ordered.FindIndex(s => Local(s.At) == today);
            if (firstToday > 0)
            {
                var before = ordered[firstToday - 1].At;
                var queueId = RankDays.QueueId(queue);
                spans = history.Matches.Any(m => m.Queue == queueId && !m.Remake && m.StartedAt > before && Local(m.StartedAt) < today
                    && m.Player(puuid) is not null);
            }
        }
        return new WidgetDay(wins, mine.Count - wins, lp, spans, rank);
    }
}

/// <summary>
/// What the app hands the home-screen widgets (iOS WidgetKit, Android app widgets): every text already written in the
/// app's language, so the widgets only lay it out. Written as JSON to a place the widget can read (iOS: the App Group's
/// container; Android: the app's files). Nothing leaves the device.
/// </summary>
public sealed record HomeWidgetSnapshot
{
    /// <summary>Bumped when a field changes meaning; a widget shows its "open the app" state for a newer one it can't read.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>When the app wrote it.</summary>
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>The local day the numbers are for ("2026-12-13"). On a later day the widgets show <see cref="HomeWidgetTexts.NoGamesToday"/>.</summary>
    public string Day { get; init; } = "";

    /// <summary>False without a Riot account: the widgets ask to add one in the app.</summary>
    public bool Connected { get; init; }

    /// <summary>"Name#TAG"</summary>
    public string Account { get; init; } = "";

    public HomeWidgetToday Today { get; init; } = new();
    public List<HomeWidgetGoal> Goals { get; init; } = [];
    public HomeWidgetTexts Texts { get; init; } = new();

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static HomeWidgetSnapshot? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<HomeWidgetSnapshot>(json, Json); }
        catch (JsonException) { return null; }
    }
}

/// <param name="Record">"3W 1L"</param>
/// <param name="Lp">"+38 LP", with "*" when <see cref="LpNote"/> applies; null before the LP history starts.</param>
/// <param name="LpSign">1 up, −1 down, 0 no change (the colour).</param>
/// <param name="LpNote">Why the LP has a "*": it includes games from before today.</param>
/// <param name="Rank">"Gold II, 64 LP" or "Unranked"</param>
/// <param name="Tier">Riot's tier id ("GOLD") for the emblem colour; null unranked.</param>
/// <param name="Queue">"Solo/Duo" or "Flex"</param>
public sealed record HomeWidgetToday(int Wins = 0, int Losses = 0, string Record = "", string? Lp = null, int LpSign = 0,
    string? LpNote = null, string Rank = "", string? Tier = null, string Queue = "", string Games = "");

/// <param name="Fraction">0 to 1, for the bar.</param>
/// <param name="NewDayProgress">For a daily habit: what it shows once the day is over (the widget switches at midnight).</param>
public sealed record HomeWidgetGoal(string Id = "", string Title = "", string Progress = "", double Fraction = 0, bool Reached = false,
    string Kind = "", string? NewDayProgress = null, double? NewDayFraction = null, bool? NewDayReached = null);

/// <summary>Labels in the app's language.</summary>
public sealed record HomeWidgetTexts(string Today = "", string Goals = "", string NoGamesToday = "", string NoGamesRecord = "",
    string NoGoals = "", string Connect = "", string MoreGoals = "");
