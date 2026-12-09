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

    public RecordOverlay Record { get; set; } = new();
    public BadgeOverlay Badge { get; set; } = new();
}

public static class OverlayServerDefaults
{
    public const int Port = 47_247;
    public const int MinPort = 1024, MaxPort = 65_535;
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

    public OverlayStyle Style { get; set; } = OverlayStyle.ForRecord();

    public OverlayTiming Timing { get; set; } = new();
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

    public OverlayStyle Style { get; set; } = OverlayStyle.ForBadge();

    public OverlayTiming Timing { get; set; } = new();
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

    public static OverlayStyle ForRecord() => new() { Preset = OverlayPresets.Card };
    public static OverlayStyle ForBadge() => new() { Preset = OverlayPresets.Card };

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
/// When an overlay is on screen: always, or now and then (shown for a while every few minutes, and when its figures
/// change), and how it comes and goes: one of the picked transitions at random each time.
/// </summary>
public sealed class OverlayTiming
{
    /// <summary>Shown now and then rather than all the time.</summary>
    public bool Periodic { get; set; }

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

    /// <summary>Values out of range or unknown (an edited preferences file) put back in range; no transition picked is a fade.</summary>
    public void Normalize()
    {
        ShowSeconds = Math.Clamp(ShowSeconds, MinShowSeconds, MaxShowSeconds);
        EveryMinutes = Math.Clamp(EveryMinutes, MinEveryMinutes, MaxEveryMinutes);
        TransitionMs = Math.Clamp(TransitionMs, MinTransitionMs, MaxTransitionMs);
        Transitions = (Transitions ?? []).Where(OverlayTransitions.All.Contains).Distinct().ToList();
        if (Transitions.Count == 0) Transitions = [OverlayTransitions.Fade];
    }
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
public sealed record ClientGameResult(long GameId, int Queue, bool Win, bool Remake, DateTimeOffset EndedAt);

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
