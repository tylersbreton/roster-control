using System.Security.Cryptography;
using System.Text.Json.Serialization;
using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>
/// Stream overlays (Windows, with a Riot account linked): pages the app serves on this PC (or the local network) for
/// OBS Browser Sources. Saved in preferences "overlays".
/// </summary>
public sealed class OverlaySettings
{
    /// <summary>The overlay server runs.</summary>
    public bool Enabled { get; set; }

    /// <summary>Other PCs on the local network may load the overlays (a streaming PC running OBS); else this PC only.</summary>
    public bool AllowNetwork { get; set; }

    public int Port { get; set; } = OverlayServerDefaults.Port;

    /// <summary>The address (or PC name) the links use when other PCs may load them; blank for this PC's first network address.</summary>
    public string NetworkHost { get; set; } = "";

    /// <summary>A random part of every overlay's address, so only someone given the link can load it.</summary>
    public string Key { get; set; } = "";

    /// <summary>
    /// The overlays and carousels the streamer added, in the list's order, each with its own link. Null in settings
    /// saved before there could be several (<see cref="Migrate"/> fills it from <see cref="Record"/> and <see cref="Badge"/>).
    /// </summary>
    public List<OverlayItem>? Items { get; set; }

    /// <summary>Settings saved with the one W/L counter and one badge: read once, moved into <see cref="Items"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RecordOverlay? Record { get; set; }

    /// <inheritdoc cref="Record"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BadgeOverlay? Badge { get; set; }

    /// <summary>
    /// Brings saved settings up to date: the one W/L counter and badge become the first two overlays (keeping their
    /// links, /record and /badge), then everything is put back in range and each overlay has an address of its own.
    /// </summary>
    /// <param name="name">An overlay type's name, for overlays moved over (in the app's language).</param>
    public void Migrate(Func<string, string> name)
    {
        if (Items is null)
        {
            Items = [];
            if (Record is { } record)
            {
                Items.Add(new OverlayItem
                {
                    Id = OverlayTypes.Record, Name = name(OverlayTypes.Record), Type = OverlayTypes.Record, Record = record,
                    Style = record.Style ?? OverlayStyle.ForType(OverlayTypes.Record), Timing = record.Timing ?? OverlayTiming.ForType(OverlayTypes.Record),
                });
            }
            if (Badge is { } badge)
            {
                Items.Add(new OverlayItem
                {
                    Id = OverlayTypes.Badge, Name = name(OverlayTypes.Badge), Type = OverlayTypes.Badge, Badge = badge,
                    Style = badge.Style ?? OverlayStyle.ForType(OverlayTypes.Badge), Timing = badge.Timing ?? OverlayTiming.ForType(OverlayTypes.Badge),
                });
            }
        }
        Record = null;
        Badge = null;
        Items.RemoveAll(i => i is null);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Items)
        {
            item.Normalize();
            if (!OverlayIds.IsValid(item.Id) || !ids.Add(item.Id))
            {
                item.Id = OverlayIds.New();
                ids.Add(item.Id);
            }
            if (item.Name.Length == 0) item.Name = name(item.Type);
        }
    }
}

public static class OverlayServerDefaults
{
    public const int Port = 47_247;
    public const int MinPort = 1024, MaxPort = 65_535;
}

/// <summary>What an overlay shows. A carousel takes turns showing slides of the others (not the randomizer).</summary>
public static class OverlayTypes
{
    public const string Record = "record", Badge = "badge", LastGame = "lastgame", Goal = "goal", Streak = "streak", Randomizer = "randomizer", Carousel = "carousel",
        Dashboard = "dashboard";

    /// <summary>In the order "Add overlay" lists them.</summary>
    public static readonly IReadOnlyList<string> All = [Record, Badge, LastGame, Goal, Streak, Randomizer, Carousel, Dashboard];

    /// <summary>What a carousel's slides can be: the randomizer belongs in a scene of its own.</summary>
    public static readonly IReadOnlyList<string> Slides = [Record, Badge, LastGame, Goal, Streak];

    /// <summary>The ones that can show the champion you're playing (the last game and the randomizer have their own art).</summary>
    public static bool ShowsInGameChampion(string type) => type is Record or Badge or Goal or Streak;
}

/// <summary>An overlay's address in its link: /k/{key}/{id}.</summary>
public static class OverlayIds
{
    /// <summary>8 random lowercase hex digits.</summary>
    public static string New() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    /// <summary>1 to 32 lowercase letters, digits and dashes, and not a name the server uses itself.</summary>
    public static bool IsValid(string? id) =>
        id is { Length: > 0 and <= 32 } && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-') && id != "emblem" && id != "events";
}

/// <summary>What an overlay or a carousel's slide shows (<see cref="Type"/>, and that type's settings) and how it looks.</summary>
public class OverlayContent
{
    /// <summary><see cref="OverlayTypes"/>; fixed once added.</summary>
    public string Type { get; set; } = OverlayTypes.Record;

    public OverlayStyle Style { get; set; } = new();

    // The type's own settings: only the one for Type is set.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RecordOverlay? Record { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public BadgeOverlay? Badge { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public LastGameOverlay? LastGame { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public GoalOverlay? Goal { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public StreakOverlay? Streak { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RandomizerOverlay? Randomizer { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DashboardOverlay? Dashboard { get; set; }

    /// <summary>Values out of range or missing (an edited preferences file, an older version) put back in range.</summary>
    public virtual void Normalize()
    {
        if (!OverlayTypes.All.Contains(Type)) Type = OverlayTypes.Record;
        Style ??= OverlayStyle.ForType(Type);
        Style.Normalize();
        Record = Type == OverlayTypes.Record ? (Record ?? new RecordOverlay()).Normalized() : null;
        Badge = Type == OverlayTypes.Badge ? (Badge ?? new BadgeOverlay()).Normalized() : null;
        LastGame = Type == OverlayTypes.LastGame ? (LastGame ?? new LastGameOverlay()).Normalized() : null;
        Goal = Type == OverlayTypes.Goal ? (Goal ?? new GoalOverlay()).Normalized() : null;
        Streak = Type == OverlayTypes.Streak ? (Streak ?? new StreakOverlay()).Normalized() : null;
        Randomizer = Type == OverlayTypes.Randomizer ? (Randomizer ?? new RandomizerOverlay()).Normalized() : null;
        Dashboard = Type == OverlayTypes.Dashboard ? (Dashboard ?? new DashboardOverlay()).Normalized() : null;
        if (!OverlayTypes.ShowsInGameChampion(Type)) Style.Champion = OverlayChampionModes.Off;
    }
}

/// <summary>One of a carousel's slides: its own content and look.</summary>
public sealed class OverlaySlide : OverlayContent
{
    public static OverlaySlide Create(string type)
    {
        var slide = new OverlaySlide { Type = type, Style = OverlayStyle.ForType(type) };
        slide.Normalize();
        return slide;
    }

    public OverlaySlide Copy() => OverlayCopy.Of(this);
}

/// <summary>An overlay (or a carousel of slides) with its own link, name, and when it's on screen.</summary>
public sealed class OverlayItem : OverlayContent
{
    /// <summary>Its part of the link (<see cref="OverlayIds"/>).</summary>
    public string Id { get; set; } = "";

    /// <summary>Its name in the app's list ("W/L counter", "Bottom bar").</summary>
    public string Name { get; set; } = "";

    public OverlayTiming Timing { get; set; } = new();

    /// <summary>A carousel's slides, in turn; null for the other types.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OverlaySlide>? Slides { get; set; }

    /// <summary>A carousel: how long each slide stays before the next comes in, in seconds.</summary>
    public int SlideSeconds { get; set; } = 10;

    public const int MinSlideSeconds = 3, MaxSlideSeconds = 120, MaxNameLength = 40;

    public bool IsCarousel => Type == OverlayTypes.Carousel;

    /// <summary>The live dashboard: a full screen of its own, always on (no timing, no look).</summary>
    [JsonIgnore]
    public bool IsDashboard => Type == OverlayTypes.Dashboard;

    public static OverlayItem Create(string type, string name)
    {
        var item = new OverlayItem { Id = OverlayIds.New(), Name = name, Type = type, Style = OverlayStyle.ForType(type), Timing = OverlayTiming.ForType(type) };
        if (type == OverlayTypes.Carousel) item.Slides = [OverlaySlide.Create(OverlayTypes.Record), OverlaySlide.Create(OverlayTypes.Badge)];
        item.Normalize();
        return item;
    }

    /// <summary>A copy with a new link (Duplicate).</summary>
    public OverlayItem Duplicate(string name)
    {
        var copy = OverlayCopy.Of(this);
        copy.Id = OverlayIds.New();
        copy.Name = name;
        return copy;
    }

    public override void Normalize()
    {
        base.Normalize();
        Name = (Name ?? "").Trim();
        if (Name.Length > MaxNameLength) Name = Name[..MaxNameLength];
        Timing ??= OverlayTiming.ForType(Type);
        Timing.Normalize();
        if (IsDashboard) Timing.Mode = OverlayTimingModes.Always;
        SlideSeconds = Math.Clamp(SlideSeconds, MinSlideSeconds, MaxSlideSeconds);
        if (IsCarousel)
        {
            Slides = (Slides ?? []).Where(s => s is not null && OverlayTypes.Slides.Contains(s.Type)).ToList();
            foreach (var slide in Slides) slide.Normalize();
        }
        else Slides = null;
    }
}

internal static class OverlayCopy
{
    private static readonly System.Text.Json.JsonSerializerOptions Options = new();

    /// <summary>A deep copy, through JSON (as the settings are saved).</summary>
    public static T Of<T>(T value) => System.Text.Json.JsonSerializer.Deserialize<T>(System.Text.Json.JsonSerializer.Serialize(value, Options), Options)!;
}

/// <summary>Wins and losses since the streamer's last Reset, in the queues they pick.</summary>
public sealed class RecordOverlay
{
    /// <summary>Games ending after this count. Unset (default): since the overlay was first set up.</summary>
    public DateTimeOffset ResetAt { get; set; }

    /// <summary>Shown before the record ("Today", "Since Monday"); blank for just the W-L.</summary>
    public string Label { get; set; } = "";

    /// <summary>Riot queue ids that count; <see cref="OverlayQueues.Other"/> for every queue not listed by name.</summary>
    public List<int> Queues { get; set; } = [RiotQueues.RankedSolo];

    public bool ShowWinRate { get; set; }
    public bool ShowLpChange { get; set; }

    /// <summary>A "3 win streak" tag from <see cref="OverlayStreaks.Shown"/> games in a row (in these queues).</summary>
    public bool ShowStreak { get; set; }

    /// <summary>The tag shows losing streaks too.</summary>
    public bool StreakLosses { get; set; } = true;

    /// <summary>Settings saved before there could be several overlays kept the look here (now <see cref="OverlayContent.Style"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OverlayStyle? Style { get; set; }

    /// <summary>Settings saved before there could be several overlays kept the timing here (now <see cref="OverlayItem.Timing"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OverlayTiming? Timing { get; set; }

    public RecordOverlay Normalized()
    {
        Style = null;
        Timing = null;
        Label = Trim(Label, 40);
        Queues ??= [RiotQueues.RankedSolo];
        // Counting starts when the counter is first set up.
        if (ResetAt == default) ResetAt = DateTimeOffset.UtcNow;
        return this;
    }

    internal static string Trim(string? text, int max)
    {
        var value = text ?? "";
        return value.Length > max ? value[..max] : value;
    }
}

/// <summary>The current rank with its emblem, the player's (or streamer's) name and a few season stats.</summary>
public sealed class BadgeOverlay
{
    /// <summary>RANKED_SOLO_5x5 or RANKED_FLEX_SR.</summary>
    public string Queue { get; set; } = "RANKED_SOLO_5x5";

    /// <summary>Shown instead of the Riot ID when set (the streamer's name).</summary>
    public string NameOverride { get; set; } = "";

    public bool ShowEmblem { get; set; } = true;
    public bool ShowName { get; set; } = true;
    public bool ShowRank { get; set; } = true;
    public bool ShowSeasonRecord { get; set; } = true;
    public bool ShowLpChange { get; set; }
    public bool ShowKda { get; set; }
    public bool ShowCsPerMinute { get; set; }

    /// <summary>Most played champions in the queue (0 to 3), each with its win rate.</summary>
    public int TopChampions { get; set; }

    /// <inheritdoc cref="RecordOverlay.Style"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OverlayStyle? Style { get; set; }

    /// <inheritdoc cref="RecordOverlay.Timing"/>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OverlayTiming? Timing { get; set; }

    public BadgeOverlay Normalized()
    {
        Style = null;
        Timing = null;
        if (Queue is not ("RANKED_SOLO_5x5" or "RANKED_FLEX_SR")) Queue = "RANKED_SOLO_5x5";
        NameOverride = RecordOverlay.Trim(NameOverride, 40);
        TopChampions = Math.Clamp(TopChampions, 0, 3);
        return this;
    }
}

/// <summary>The game you played last: champion, result, KDA, CS and LP. By default it pops up when a game ends.</summary>
public sealed class LastGameOverlay
{
    /// <summary>Which games it shows (as the W/L counter's queues); every queue by default.</summary>
    public List<int> Queues { get; set; } = [.. OverlayQueues.Named, OverlayQueues.Other];

    /// <summary>The champion as <see cref="OverlayChampionModes"/>: its splash art behind the card (default), its icon, or neither.</summary>
    public string Art { get; set; } = OverlayChampionModes.Splash;

    /// <summary>Shown above the result ("Last game"); blank for none.</summary>
    public string Label { get; set; } = "";

    public bool ShowKda { get; set; } = true;
    public bool ShowCs { get; set; } = true;

    /// <summary>The LP the game was worth (ranked), from the app's rank checks: marked "about" when they spanned several games.</summary>
    public bool ShowLp { get; set; } = true;

    public bool ShowDuration { get; set; }
    public bool ShowQueue { get; set; }

    public LastGameOverlay Normalized()
    {
        Queues ??= [.. OverlayQueues.Named, OverlayQueues.Other];
        if (!OverlayChampionModes.All.Contains(Art)) Art = OverlayChampionModes.Splash;
        Label = RecordOverlay.Trim(Label, 40);
        return this;
    }
}

/// <summary>How far along one of your goals is (the Rank page's goals): its title, where it stands, and a bar.</summary>
public sealed class GoalOverlay
{
    /// <summary>The goal's id; blank for the first goal not reached yet (or the first, when all are).</summary>
    public string GoalId { get; set; } = "";

    public bool ShowBar { get; set; } = true;

    /// <summary>Shown above the goal ("Goal"); blank for none.</summary>
    public string Label { get; set; } = "";

    public GoalOverlay Normalized()
    {
        GoalId ??= "";
        Label = RecordOverlay.Trim(Label, 40);
        return this;
    }
}

/// <summary>"4 win streak": shown while you've won (or lost) a few in a row, hidden otherwise.</summary>
public sealed class StreakOverlay
{
    public List<int> Queues { get; set; } = [RiotQueues.RankedSolo];

    /// <summary>Games in a row before it shows.</summary>
    public int MinGames { get; set; } = OverlayStreaks.Shown;

    /// <summary>Losing streaks show too.</summary>
    public bool ShowLosses { get; set; } = true;

    public string Label { get; set; } = "";

    public const int MinMinGames = 2, MaxMinGames = 10;

    public StreakOverlay Normalized()
    {
        Queues ??= [RiotQueues.RankedSolo];
        MinGames = Math.Clamp(MinGames, MinMinGames, MaxMinGames);
        Label = RecordOverlay.Trim(Label, 40);
        return this;
    }
}

/// <summary>Your rolls on the Random pick page, on the stream: a reel spins and lands on the pick (or the team's five).</summary>
public sealed class RandomizerOverlay
{
    /// <summary><see cref="OverlayChampionModes"/>: the pick's splash art (default) or its icon.</summary>
    public string Art { get; set; } = OverlayChampionModes.Splash;

    /// <summary>The reel spins before the pick shows.</summary>
    public bool Spin { get; set; } = true;

    /// <summary>Team rolls show too (all five), not just single picks.</summary>
    public bool ShowTeams { get; set; } = true;

    /// <summary>Shown above the pick ("Random pick"); blank for none.</summary>
    public string Label { get; set; } = "";

    public RandomizerOverlay Normalized()
    {
        if (Art is not (OverlayChampionModes.Splash or OverlayChampionModes.Icon)) Art = OverlayChampionModes.Splash;
        Label = RecordOverlay.Trim(Label, 40);
        return this;
    }
}

/// <summary>
/// A full-screen live dashboard for another screen (a second monitor, a TV, a tablet's browser): pages of charts about
/// your recent games that take turns, each set up here (nobody may be at that screen to change it).
/// </summary>
public sealed class DashboardOverlay
{
    /// <summary>The pages, in the order they take turns; a kind can be in it more than once (Rank for Solo/Duo and for Flex).</summary>
    public List<DashboardPage>? Items { get; set; }

    /// <summary>How long a page stays, in seconds, unless it has its own time.</summary>
    public int PageSeconds { get; set; } = 20;

    /// <summary>The screen shows queue and period buttons; a pick there lasts until the settings here change.</summary>
    public bool AllowChanges { get; set; }

    // Before pages had their own settings (test builds of December 2026): the kinds ticked, and one queue and period for all.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Pages { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Queue { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Period { get; set; }

    public const int MinPageSeconds = 5, MaxPageSeconds = 120, MaxPages = 24;

    /// <summary>A new dashboard's pages: one of each.</summary>
    public static List<DashboardPage> DefaultPages() => DashboardPages.All.Select(DashboardPage.Create).ToList();

    public DashboardOverlay Normalized()
    {
        if (Items is null)
        {
            var kinds = (Pages ?? []).Where(DashboardPages.All.Contains).Distinct().ToList();
            Items = (kinds.Count > 0 ? kinds : [.. DashboardPages.All]).Select(kind =>
            {
                var page = DashboardPage.Create(kind);
                if (Queue is { } queue) page.Queue = queue;
                if (Period is { } period) page.Period = period;
                return page;
            }).ToList();
        }
        Pages = null;
        Queue = null;
        Period = null;
        Items = Items.Where(p => p is not null).Take(MaxPages).ToList();
        foreach (var page in Items) page.Normalize();
        // Ids are each page's own (its link, the screen's picks): a copied page gets a new one
        var seen = new HashSet<string>();
        foreach (var page in Items) while (!seen.Add(page.Id)) page.Id = OverlayIds.New();
        PageSeconds = Math.Clamp(PageSeconds, MinPageSeconds, MaxPageSeconds);
        return this;
    }
}

/// <summary>One page of a dashboard: what it shows (<see cref="Kind"/>), the games it counts, and its own options.</summary>
public sealed class DashboardPage
{
    /// <summary>Its own id (a link that holds the screen on it: #page={id}).</summary>
    public string Id { get; set; } = "";

    /// <summary><see cref="DashboardPages"/>.</summary>
    public string Kind { get; set; } = DashboardPages.Session;

    /// <summary>Its title on the screen; blank for the kind's name.</summary>
    public string Title { get; set; } = "";

    /// <summary><see cref="DashboardQueues"/> (Rank: Solo/Duo or Flex).</summary>
    public string Queue { get; set; } = DashboardQueues.All;

    /// <summary><see cref="DashboardPeriods"/> (Today and Goals have none).</summary>
    public string Period { get; set; } = DashboardPeriods.Week;

    /// <summary>Its own time on screen in seconds; null for the dashboard's.</summary>
    public int? Seconds { get; set; }

    /// <summary>Today: the most game cards. Form: the games in the strip. Lane: the games in the chart.</summary>
    public int Games { get; set; }

    /// <summary>Champions: the most listed.</summary>
    public int Champions { get; set; } = 10;

    /// <summary>Champions: the roles panel (when you played more than one).</summary>
    public bool ShowRoles { get; set; } = true;

    /// <summary>Champions: the share of games ring.</summary>
    public bool ShowShare { get; set; } = true;

    /// <summary>Today: with no games yet today, the last day you played instead.</summary>
    public bool LastDay { get; set; } = true;

    /// <summary>Lane: <see cref="DashboardRoles"/>; blank for every role.</summary>
    public string Role { get; set; } = "";

    /// <summary>Goals: the goals' ids; empty for all of them.</summary>
    public List<string> Goals { get; set; } = [];

    public const int MaxTitleLength = 40, MinChampions = 3, MaxChampions = 20;

    /// <summary>The games setting's range and default for a kind (0 when it has none).</summary>
    public static (int Min, int Max, int Default) GamesRange(string kind) => kind switch
    {
        DashboardPages.Session => (2, 20, 10),
        DashboardPages.Form => (5, 30, 20),
        DashboardPages.Lane => (10, 60, 40),
        _ => (0, 0, 0),
    };

    public bool HasPeriod => Kind is not (DashboardPages.Session or DashboardPages.Goals);
    public bool HasQueue => Kind != DashboardPages.Goals;

    public static DashboardPage Create(string kind)
    {
        var page = new DashboardPage { Id = OverlayIds.New(), Kind = kind, Games = GamesRange(kind).Default };
        if (kind == DashboardPages.Rank) page.Queue = DashboardQueues.Solo;
        page.Normalize();
        return page;
    }

    public DashboardPage Copy() => new()
    {
        Id = OverlayIds.New(), Kind = Kind, Title = Title, Queue = Queue, Period = Period, Seconds = Seconds, Games = Games, Champions = Champions,
        ShowRoles = ShowRoles, ShowShare = ShowShare, LastDay = LastDay, Role = Role, Goals = [.. Goals],
    };

    public void Normalize()
    {
        if (!OverlayIds.IsValid(Id)) Id = OverlayIds.New();
        if (!DashboardPages.All.Contains(Kind)) Kind = DashboardPages.Session;
        Title = (Title ?? "").Trim();
        if (Title.Length > MaxTitleLength) Title = Title[..MaxTitleLength];
        if (!DashboardQueues.Ids.Contains(Queue)) Queue = DashboardQueues.All;
        if (Kind == DashboardPages.Rank && Queue != DashboardQueues.Flex) Queue = DashboardQueues.Solo;
        if (!DashboardPeriods.Ids.Contains(Period)) Period = DashboardPeriods.Week;
        if (Seconds is { } s) Seconds = Math.Clamp(s, DashboardOverlay.MinPageSeconds, DashboardOverlay.MaxPageSeconds);
        var (min, max, def) = GamesRange(Kind);
        Games = max == 0 ? 0 : Games == 0 ? def : Math.Clamp(Games, min, max);
        Champions = Math.Clamp(Champions == 0 ? 10 : Champions, MinChampions, MaxChampions);
        if (!DashboardRoles.Ids.Contains(Role ?? "")) Role = "";
        Goals = (Goals ?? []).Where(g => !string.IsNullOrEmpty(g)).Distinct().ToList();
    }
}

/// <summary>The dashboard's kinds of page.</summary>
public static class DashboardPages
{
    public const string Session = "session", Form = "form", Champions = "champions", Lane = "lane", Rank = "rank", Goals = "goals";
    public static readonly IReadOnlyList<string> All = [Session, Form, Champions, Lane, Rank, Goals];
}

/// <summary>The roles a Lane page can keep to (the page's names for them, in the role order); blank for all.</summary>
public static class DashboardRoles
{
    public static readonly IReadOnlyList<string> Ids = ["", "top", "jungle", "middle", "bottom", "support"];
}

/// <summary>The games the dashboard counts: every queue, or one (other: every queue not named).</summary>
public static class DashboardQueues
{
    public const string All = "all", Solo = "solo", Flex = "flex", Normal = "normal", Aram = "aram", Other = "other";
    public static readonly IReadOnlyList<string> Ids = [All, Solo, Flex, Normal, Aram, Other];

    /// <summary>A game's queue on the dashboard.</summary>
    public static string Of(int queue) => queue switch
    {
        RiotQueues.RankedSolo => Solo,
        RiotQueues.RankedFlex => Flex,
        RiotQueues.NormalDraft => Normal,
        RiotQueues.Aram => Aram,
        _ => Other,
    };
}

/// <summary>How far back the dashboard looks: today, 7 or 30 days, or every game the app has.</summary>
public static class DashboardPeriods
{
    public const string Today = "today", Week = "7d", Month = "30d", All = "all";
    public static readonly IReadOnlyList<string> Ids = [Today, Week, Month, All];
}

/// <summary>How an overlay looks: a preset layout, then every part of it adjustable. Colors are #RRGGBB.</summary>
public sealed class OverlayStyle
{
    /// <summary><see cref="OverlayPresets"/>: bar, card or large.</summary>
    public string Preset { get; set; } = OverlayPresets.Card;

    /// <summary>horizontal or vertical.</summary>
    public string Layout { get; set; } = "horizontal";

    /// <summary>left, center or right.</summary>
    public string Align { get; set; } = "left";

    public string Font { get; set; } = "Segoe UI";

    /// <summary>Percent of the preset's size, 50 to 300.</summary>
    public int Size { get; set; } = 100;

    public string Text { get; set; } = "#FFFFFF";
    public string Muted { get; set; } = "#B8C0CC";
    public string Accent { get; set; } = "#C8AA6E";
    public string Win { get; set; } = "#4ADE80";
    public string Loss { get; set; } = "#F87171";
    public string Background { get; set; } = "#0E1116";

    /// <summary>Percent, 0 (none: just text on the stream) to 100.</summary>
    public int BackgroundOpacity { get; set; } = 75;

    public int Radius { get; set; } = 12;
    public bool Shadow { get; set; } = true;

    /// <summary>A thin accent-colored border around the background.</summary>
    public bool Border { get; set; }

    /// <summary>A short animation when the numbers change (a win or a loss coming in).</summary>
    public bool Animate { get; set; } = true;

    /// <summary>
    /// <see cref="OverlayChampionModes"/>: the champion you're playing, while you're in a game (from the League client):
    /// off, its icon, or its skin's splash art behind the overlay.
    /// </summary>
    public string Champion { get; set; } = OverlayChampionModes.Off;

    /// <summary>A new overlay's look: a card; the randomizer's pick large, stacked and centered.</summary>
    public static OverlayStyle ForType(string type) => type == OverlayTypes.Randomizer
        ? new() { Preset = OverlayPresets.Large, Layout = "vertical", Align = "center" }
        : new() { Preset = OverlayPresets.Card };

    public const int MinSize = 50, MaxSize = 300;

    /// <summary>Values out of range or malformed (an edited preferences file) put back in range.</summary>
    public void Normalize()
    {
        Preset = OverlayPresets.All.Contains(Preset) ? Preset : OverlayPresets.Card;
        Layout = Layout is "vertical" ? "vertical" : "horizontal";
        Align = Align is "center" or "right" ? Align : "left";
        Font = string.IsNullOrWhiteSpace(Font) ? "Segoe UI" : new string(Font.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-').ToArray()).Trim();
        if (Font.Length == 0) Font = "Segoe UI";
        Size = Math.Clamp(Size, MinSize, MaxSize);
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0, 100);
        Radius = Math.Clamp(Radius, 0, 40);
        Text = OverlayColors.Normalize(Text, "#FFFFFF");
        Muted = OverlayColors.Normalize(Muted, "#B8C0CC");
        Accent = OverlayColors.Normalize(Accent, "#C8AA6E");
        Win = OverlayColors.Normalize(Win, "#4ADE80");
        Loss = OverlayColors.Normalize(Loss, "#F87171");
        Background = OverlayColors.Normalize(Background, "#0E1116");
        Champion = OverlayChampionModes.All.Contains(Champion) ? Champion : OverlayChampionModes.Off;
    }
}

/// <summary>
/// When an overlay is on screen (<see cref="OverlayTimingModes"/>): always, now and then (shown for a while every few
/// minutes, and when its figures change), or only when they change; and how it comes and goes: one of the picked
/// transitions at random each time.
/// </summary>
public sealed class OverlayTiming
{
    /// <summary><see cref="OverlayTimingModes"/>; blank in settings saved before there were three (then <see cref="Periodic"/> says).</summary>
    public string Mode { get; set; } = "";

    /// <summary>Settings saved before <see cref="Mode"/>: shown now and then rather than all the time.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Periodic { get; set; }

    /// <summary>How long it stays each time, in seconds.</summary>
    public int ShowSeconds { get; set; } = 20;

    /// <summary>From one showing to the next, in minutes.</summary>
    public int EveryMinutes { get; set; } = 5;

    /// <summary>Also shown at once when its figures change (a game ended, a new rank), then the timer starts again.</summary>
    public bool ShowOnChange { get; set; } = true;

    /// <summary><see cref="OverlayTransitions"/>: one picked at random each time it comes in or goes out.</summary>
    public List<string> Transitions { get; set; } = [OverlayTransitions.Fade];

    /// <summary>How long a transition takes, in milliseconds.</summary>
    public int TransitionMs { get; set; } = 800;

    public const int MinShowSeconds = 3, MaxShowSeconds = 600, MinEveryMinutes = 1, MaxEveryMinutes = 120, MinTransitionMs = 200, MaxTransitionMs = 3000;

    [JsonIgnore]
    public bool IsPeriodic => Mode == OverlayTimingModes.Periodic;

    /// <summary>A new overlay's timing: the last game and the randomizer come up when there's something new; the rest stay.</summary>
    public static OverlayTiming ForType(string type)
    {
        var timing = type switch
        {
            OverlayTypes.LastGame => new OverlayTiming { Mode = OverlayTimingModes.Change, ShowSeconds = 25 },
            OverlayTypes.Randomizer => new OverlayTiming { Mode = OverlayTimingModes.Change, ShowSeconds = 15, Transitions = [OverlayTransitions.Pop] },
            OverlayTypes.Carousel => new OverlayTiming { Mode = OverlayTimingModes.Always, Transitions = [OverlayTransitions.SlideUp, OverlayTransitions.Fade] },
            OverlayTypes.Dashboard => new OverlayTiming { Mode = OverlayTimingModes.Always },
            _ => new OverlayTiming { Mode = OverlayTimingModes.Always },
        };
        timing.Normalize();
        return timing;
    }

    /// <summary>Values out of range or unknown (an edited preferences file) put back in range; no transition picked is a fade.</summary>
    public void Normalize()
    {
        if (!OverlayTimingModes.All.Contains(Mode)) Mode = Periodic == true ? OverlayTimingModes.Periodic : OverlayTimingModes.Always;
        Periodic = null;
        ShowSeconds = Math.Clamp(ShowSeconds, MinShowSeconds, MaxShowSeconds);
        EveryMinutes = Math.Clamp(EveryMinutes, MinEveryMinutes, MaxEveryMinutes);
        TransitionMs = Math.Clamp(TransitionMs, MinTransitionMs, MaxTransitionMs);
        Transitions = (Transitions ?? []).Where(OverlayTransitions.All.Contains).Distinct().ToList();
        if (Transitions.Count == 0) Transitions = [OverlayTransitions.Fade];
    }
}

/// <summary>When an overlay is on screen.</summary>
public static class OverlayTimingModes
{
    /// <summary>All the time (while it has something to show).</summary>
    public const string Always = "always";

    /// <summary>For a while every few minutes, and (optionally) when its figures change.</summary>
    public const string Periodic = "periodic";

    /// <summary>Only for a while when its figures change: a game ended, a roll landed.</summary>
    public const string Change = "change";

    public static readonly IReadOnlyList<string> All = [Always, Periodic, Change];
}

/// <summary>How an overlay comes in and goes out (the page plays each backwards to go out).</summary>
public static class OverlayTransitions
{
    public const string Fade = "fade", SlideLeft = "slide-left", SlideRight = "slide-right", SlideUp = "slide-up", SlideDown = "slide-down",
        Zoom = "zoom", Pop = "pop", Flip = "flip", Blur = "blur", Wipe = "wipe";

    public static readonly IReadOnlyList<string> All = [Fade, SlideLeft, SlideRight, SlideUp, SlideDown, Zoom, Pop, Flip, Blur, Wipe];
}

/// <summary>How an overlay shows the champion you're playing in a game: not at all, its icon, or its splash art.</summary>
public static class OverlayChampionModes
{
    public const string Off = "off", Icon = "icon", Splash = "splash";
    public static readonly string[] All = [Off, Icon, Splash];
}

public static class OverlayPresets
{
    public const string Bar = "bar", Card = "card", Large = "large";
    public static readonly IReadOnlyList<string> All = [Bar, Card, Large];
}

public static class OverlayColors
{
    /// <summary>"#RRGGBB" (upper case) from "#rgb", "rrggbb" or "#RRGGBB"; <paramref name="fallback"/> when it isn't a color.</summary>
    public static string Normalize(string? value, string fallback)
    {
        var hex = (value ?? "").Trim().TrimStart('#');
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => $"{c}{c}"));
        return hex.Length == 6 && hex.All(Uri.IsHexDigit) ? "#" + hex.ToUpperInvariant() : fallback;
    }
}

public static class OverlayQueues
{
    /// <summary>Every queue not listed by name (Quickplay, Swiftplay, Arena…).</summary>
    public const int Other = -1;

    public static readonly IReadOnlyList<int> Named = [RiotQueues.RankedSolo, RiotQueues.RankedFlex, RiotQueues.NormalDraft, RiotQueues.Aram];

    public static bool Counts(IReadOnlyCollection<int> picked, int queue) =>
        picked.Contains(queue) || (picked.Contains(Other) && !Named.Contains(queue));
}

/// <summary>
/// A game's result read from the League client's end-of-game screen (Windows, with the integration on), before Riot's
/// match data has it (a minute or two). Counted until the game arrives from Riot, which then replaces it.
/// </summary>
public sealed record ClientGameResult(long GameId, int Queue, bool Win, bool Remake, DateTimeOffset EndedAt,
    int? Champion = null, int? Kills = null, int? Deaths = null, int? Assists = null, int? Cs = null, int? Duration = null);

public static class OverlayRecord
{
    /// <summary>
    /// Wins and losses since the reset in the picked queues: the account's games from Riot, plus games the client said
    /// ended that Riot hasn't published yet (<paramref name="fromClient"/>). Remakes never count.
    /// </summary>
    public static (int Wins, int Losses, int Waiting) Count(RiotHistory history, string puuid, RecordOverlay settings, IEnumerable<ClientGameResult> fromClient)
    {
        int wins = 0, losses = 0;
        var known = new HashSet<long>();
        var reported = fromClient.GroupBy(g => g.GameId).ToDictionary(g => g.Key, g => g.Last());
        foreach (var match in history.Matches)
        {
            var id = GameId(match.Id);
            if (id is { } known1) known.Add(known1);
            if (match.Remake || !OverlayQueues.Counts(settings.Queues, match.Queue)) continue;
            // Before or after the reset by the time the overlay already went by: the client's, when it reported the game
            // (a few seconds after Riot's end), so a reset in between doesn't take the game off once Riot has it.
            var ended = id is { } g && reported.TryGetValue(g, out var client) ? client.EndedAt : DateTimeOffset.FromUnixTimeMilliseconds(match.Start).AddSeconds(match.Duration);
            if (ended <= settings.ResetAt) continue;
            if (match.Player(puuid) is not { } me) continue;
            if (me.Win) wins++;
            else losses++;
        }
        var waiting = 0;
        foreach (var game in reported.Values)
        {
            if (known.Contains(game.GameId) || game.Remake || !OverlayQueues.Counts(settings.Queues, game.Queue) || game.EndedAt <= settings.ResetAt) continue;
            waiting++;
            if (game.Win) wins++;
            else losses++;
        }
        return (wins, losses, waiting);
    }

    /// <summary>The number in a match id ("NA1_5683061920" → 5683061920), the client's game id.</summary>
    public static long? GameId(string matchId)
    {
        var underscore = matchId.LastIndexOf('_');
        return long.TryParse(underscore >= 0 ? matchId[(underscore + 1)..] : matchId, out var id) ? id : null;
    }

    /// <summary>
    /// The LP change since <paramref name="since"/> in a queue: the last snapshot at or before it to the newest one (or,
    /// when the history starts later, from its first snapshot). Null without two snapshots to compare.
    /// </summary>
    public static int? LpChangeSince(IReadOnlyList<RankSnapshot> snapshots, string puuid, string queue, DateTimeOffset since)
    {
        var mine = snapshots.Where(s => s.Puuid == puuid && s.Queue == queue).OrderBy(s => s.At).ToList();
        if (mine.Count == 0) return null;
        var start = mine.LastOrDefault(s => s.At <= since) ?? mine[0];
        var end = mine[^1];
        return start == end ? 0 : end.Ladder - start.Ladder;
    }
}

/// <summary>
/// A game as the overlays see it: Riot's (<see cref="Match"/>), or one the League client reported that Riot hasn't
/// published yet (<see cref="Client"/>, with what its end-of-game screen said).
/// </summary>
public sealed record OverlayGame(long? GameId, int Queue, bool Win, DateTimeOffset EndedAt, RiotMatch? Match, RiotPlayer? Me, ClientGameResult? Client);

/// <summary>Your recent games for the overlays: Riot's plus the client's reports, each game once, newest first, no remakes.</summary>
public static class OverlayGames
{
    public static IReadOnlyList<OverlayGame> Recent(RiotHistory history, string puuid, IEnumerable<ClientGameResult> fromClient)
    {
        var games = new List<OverlayGame>();
        var known = new HashSet<long>();
        var reported = fromClient.GroupBy(g => g.GameId).ToDictionary(g => g.Key, g => g.Last());
        foreach (var match in history.Matches)
        {
            var id = OverlayRecord.GameId(match.Id);
            if (id is { } k) known.Add(k);
            if (match.Remake || match.Player(puuid) is not { } me) continue;
            var ended = id is { } g && reported.TryGetValue(g, out var client) ? client.EndedAt : match.StartedAt.AddSeconds(match.Duration);
            games.Add(new OverlayGame(id, match.Queue, me.Win, ended, match, me, null));
        }
        foreach (var game in reported.Values)
            if (!known.Contains(game.GameId) && !game.Remake)
                games.Add(new OverlayGame(game.GameId, game.Queue, game.Win, game.EndedAt, null, null, game));
        return games.OrderByDescending(g => g.EndedAt).ToList();
    }

    /// <summary>The newest game in <paramref name="queues"/>; null without one.</summary>
    public static OverlayGame? Last(RiotHistory history, string puuid, IReadOnlyCollection<int> queues, IEnumerable<ClientGameResult> fromClient) =>
        Recent(history, puuid, fromClient).FirstOrDefault(g => OverlayQueues.Counts(queues, g.Queue));
}

public static class OverlayStreaks
{
    /// <summary>Games in a row before a streak shows (the W/L counter's tag; the streak overlay's default).</summary>
    public const int Shown = 3;

    /// <summary>The current run of wins (or losses) in <paramref name="queues"/>, newest game backwards; (0, false) without games.</summary>
    public static (int Count, bool Win) Current(RiotHistory history, string puuid, IReadOnlyCollection<int> queues, IEnumerable<ClientGameResult> fromClient)
    {
        var count = 0;
        bool? win = null;
        foreach (var game in OverlayGames.Recent(history, puuid, fromClient))
        {
            if (!OverlayQueues.Counts(queues, game.Queue)) continue;
            win ??= game.Win;
            if (game.Win != win) break;
            count++;
        }
        return (count, win ?? false);
    }
}
