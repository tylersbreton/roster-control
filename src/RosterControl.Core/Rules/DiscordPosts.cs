using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>
/// Discord game results (preferences "discord", this device only: not in backups, sync or share codes): each finished
/// game in the picked queues goes to a Discord channel's webhook as a card. Only games that ended after it was switched
/// on are posted, each once.
/// </summary>
public sealed class DiscordSettings
{
    /// <summary>The channel's webhook link. Anyone with it can post to the channel: never logged or shown in full.</summary>
    public string Webhook { get; set; } = "";

    public bool Enabled { get; set; }

    /// <summary>When it was switched on (epoch milliseconds): games that ended before aren't posted.</summary>
    public long EnabledAt { get; set; }

    /// <summary>The start (epoch milliseconds) of the newest game posted: older ones are never posted again.</summary>
    public long PostedThrough { get; set; }

    /// <summary>The queues posted (<see cref="OverlayQueues.Other"/>: every queue not listed by name).</summary>
    public List<int> Queues { get; set; } = [RiotQueues.RankedSolo, RiotQueues.RankedFlex];

    /// <summary>
    /// <see cref="DiscordStyles.Image"/>: the game card picture (as Match history's Save as image makes it), with the rank
    /// and best stat in a line of text; <see cref="DiscordStyles.Text"/>: a text card.
    /// </summary>
    public string Style { get; set; } = DiscordStyles.Image;

    public bool ShowRiotId { get; set; } = true;
    public bool ShowRole { get; set; } = true;
    public bool ShowQueue { get; set; } = true;
    public bool ShowCs { get; set; } = true;
    public bool ShowDuration { get; set; } = true;
    public bool ShowRank { get; set; } = true;
    public bool ShowBestStat { get; set; } = true;

    /// <summary>The last post that went out: when, and its title ("Victory as Ahri").</summary>
    public long LastPostAt { get; set; }
    public string LastPostTitle { get; set; } = "";

    /// <summary>Why the last try failed, for the page (null when it worked); "gone" when Discord says the webhook was deleted.</summary>
    public string? LastError { get; set; }
}

public static class DiscordStyles
{
    public const string Image = "image", Text = "text";
}

public static class DiscordWebhook
{
    private static readonly string[] Hosts = ["discord.com", "discordapp.com", "ptb.discord.com", "canary.discord.com"];

    /// <summary>
    /// A Discord webhook link: https://discord.com/api/webhooks/&lt;id&gt;/&lt;token&gt; (also discordapp.com, the PTB and
    /// Canary hosts, and an API version such as /api/v10/).
    /// </summary>
    public static bool IsValid(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!Hosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase) || !uri.IsDefaultPort) return false;
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        var i = 0;
        if (parts.Length < 4 || parts[i++] != "api") return false;
        if (parts[i].StartsWith('v') && parts[i].Length > 1 && parts[i][1..].All(char.IsAsciiDigit)) i++;
        return parts.Length == i + 3 && parts[i] == "webhooks" && parts[i + 1].Length > 0 && parts[i + 1].All(char.IsAsciiDigit)
            && parts[i + 2].Length >= 20 && parts[i + 2].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    }

    /// <summary>The link with its token hidden ("https://discord.com/api/webhooks/1234…/••••"), for the page.</summary>
    public static string Masked(string url)
    {
        if (!IsValid(url)) return "";
        var uri = new Uri(url.Trim());
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        var id = parts[^2];
        return $"https://{uri.Host}/api/webhooks/{(id.Length > 6 ? id[..6] + "…" : id)}/••••••••";
    }
}

public static class DiscordPosts
{
    /// <summary>At most this many games go out after one refresh (the newest; after time away, older ones are skipped).</summary>
    public const int MaxPerRefresh = 5;

    /// <summary>
    /// The games to post now, oldest first: in the picked queues, not remakes, ended after it was switched on and newer
    /// than the last one posted.
    /// </summary>
    public static IReadOnlyList<RiotMatch> ToPost(RiotHistory history, string puuid, DiscordSettings settings)
    {
        if (!settings.Enabled || !DiscordWebhook.IsValid(settings.Webhook)) return [];
        return history.Matches
            .Where(m => !m.Remake && m.Player(puuid) is not null && OverlayQueues.Counts(settings.Queues, m.Queue))
            .Where(m => m.Start + m.Duration * 1000L > settings.EnabledAt && m.Start > settings.PostedThrough)
            .OrderByDescending(m => m.Start).Take(MaxPerRefresh).OrderBy(m => m.Start).ToList();
    }
}

/// <summary>
/// The best thing about one game, from its scoreboard alone: a multikill, a stolen epic monster, the most damage, kills,
/// vision or CS in the game, a big share of the team's kills or a big CS lead. Null when nothing stands out.
/// </summary>
public static class GameHighlight
{
    /// <summary>Kill participation from this share is worth saying.</summary>
    internal const double KillShareFrom = 0.75;

    /// <summary>Most kills in the game from this many.</summary>
    internal const int KillsFrom = 5;

    /// <summary>A CS lead over the lane opponent from this size.</summary>
    internal const double CsLeadFrom = 40;

    public static string? For(RiotMatch match, RiotPlayer me)
    {
        var stats = me.Stats;
        var others = match.Players.Where(p => p.Puuid != me.Puuid).ToList();
        var rift = RiotQueues.ModeOf(match.Queue) == RiotGameMode.Rift || match.Map == 11;
        string N(int n) => n.ToString("N0", L.Culture);

        if (stats is { PentaKills: > 0 }) return L.T("Pentakill");
        if (stats is { QuadraKills: > 0 }) return L.T("Quadra kill");
        if (stats is { EpicSteals: > 0 }) return L.T("Stole an epic monster");
        if (others.Count > 0 && me.Damage > 0 && me.Damage > others.Max(p => p.Damage))
            return L.F("Most damage in the game: {0}", N(me.Damage));
        if (others.Count > 0 && me.Kills >= KillsFrom && me.Kills > others.Max(p => p.Kills))
            return L.F("Most kills in the game: {0}", me.Kills);
        if (stats is { KillParticipation: >= KillShareFrom } && me.Kills + me.Assists >= 5)
            return L.F("In on {0} of the team's kills", ((int)Math.Round(stats.KillParticipation * 100)).ToString(L.Culture) + "%");
        if (rift && others.Count > 0 && me.Vision > 0 && me.Vision > others.Max(p => p.Vision))
            return L.F("Highest vision score in the game: {0}", me.Vision);
        if (rift && others.Count > 0 && me.Cs > 0 && me.Cs > others.Max(p => p.Cs))
            return L.F("Most CS in the game: {0}", N(me.Cs));
        if (rift && stats is { MaxCsLead: >= CsLeadFrom })
            return L.F("Up to {0} CS ahead of your lane opponent", ((int)Math.Round(stats.MaxCsLead)).ToString(L.Culture));
        return null;
    }
}
