using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Discord game results: after a refresh brings games in the picked queues, each goes to the channel's webhook as a card,
/// straight from this device. Settings in preferences "discord" (this device only); the page is My history's
/// "Discord integration", with a Riot account.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string DiscordKey = "discord";

    /// <summary>A win's and a loss's edge on the card (Discord's green and red).</summary>
    internal const int DiscordWin = 0x2EA043, DiscordLoss = 0xDA3633;

    /// <summary>Between two posts after one refresh (Discord allows a few a second per webhook).</summary>
    internal static TimeSpan DiscordPause = TimeSpan.FromSeconds(1);

    private readonly IDiscordWebhook _discord;
    private DiscordSettings? _discordSettings;
    private readonly SemaphoreSlim _discordPosting = new(1, 1);

    /// <summary>The Discord integration page in My history: with a Riot account, on every platform.</summary>
    public bool ShowDiscord => HasRiotAccount;

    public DiscordViewModel? DiscordPage { get; private set; }

    internal DiscordSettings DiscordSettings => _discordSettings ??= _preferences.Get(DiscordKey, new DiscordSettings());

    internal void SaveDiscordSettings()
    {
        _preferences.Set(DiscordKey, DiscordSettings);
        DiscordPage?.OnSettingsChanged();
    }

    /// <summary>Switches posting on or off; on: only games that end from now are posted.</summary>
    internal void SetDiscordEnabled(bool enabled)
    {
        var settings = DiscordSettings;
        if (settings.Enabled == enabled) return;
        settings.Enabled = enabled;
        if (enabled)
        {
            settings.EnabledAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            settings.PostedThrough = Math.Max(settings.PostedThrough, RiotHistory.Matches.Count > 0 ? RiotHistory.Matches.Max(m => m.Start) : 0);
            settings.LastError = null;
        }
        SaveDiscordSettings();
    }

    /// <summary>After a refresh: posts the new games (in the background; one run at a time).</summary>
    private void PostNewGamesToDiscord(RiotAccount account, RiotHistory history)
    {
        if (!DiscordSettings.Enabled || DiscordPosts.ToPost(history, account.Puuid, DiscordSettings).Count == 0) return;
        _ = PostToDiscordAsync(account, history);
    }

    internal async Task PostToDiscordAsync(RiotAccount account, RiotHistory history)
    {
        if (!await _discordPosting.WaitAsync(0)) return;
        try
        {
            var settings = DiscordSettings;
            var games = DiscordPosts.ToPost(history, account.Puuid, settings);
            var lp = LpByMatch();
            for (var i = 0; i < games.Count; i++)
            {
                if (i > 0) await Task.Delay(DiscordPause);
                var match = games[i];
                if (DiscordEmbedFor(match, account, history, settings, lp) is not { } embed) continue;
                var result = await _discord.PostAsync(settings.Webhook, embed);
                switch (result)
                {
                    case DiscordPostResult.Sent:
                        settings.PostedThrough = Math.Max(settings.PostedThrough, match.Start);
                        settings.LastPostAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        settings.LastPostTitle = embed.Title;
                        settings.LastError = null;
                        break;
                    case DiscordPostResult.Rejected:
                        // Not tried again: the next game shouldn't wait behind it.
                        settings.PostedThrough = Math.Max(settings.PostedThrough, match.Start);
                        settings.LastError = "rejected";
                        break;
                    default:
                        settings.LastError = result == DiscordPostResult.Gone ? "gone" : "offline";
                        SaveDiscordSettings();
                        return;
                }
                SaveDiscordSettings();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Posting games to Discord failed");
        }
        finally
        {
            _discordPosting.Release();
        }
    }

    /// <summary>A test post: your newest game as it would be posted (any queue), or an example when there's none.</summary>
    internal async Task<DiscordPostResult> SendDiscordTestAsync()
    {
        var settings = DiscordSettings;
        var embed = DiscordPreview() ?? new DiscordEmbed(L.F("Victory as {0}", "Ahri"), "**8 / 2 / 11**", DiscordWin);
        embed = embed with { Footer = L.T("Test post from Roster Control") };
        var result = await _discord.PostAsync(settings.Webhook, embed);
        settings.LastError = result switch
        {
            DiscordPostResult.Sent => null,
            DiscordPostResult.Gone => "gone",
            DiscordPostResult.Rejected => "rejected",
            _ => "offline",
        };
        SaveDiscordSettings();
        return result;
    }

    /// <summary>The card for your newest game with the page's choices (the page's preview and the test post); null without one.</summary>
    internal DiscordEmbed? DiscordPreview()
    {
        if (RiotAccount is not { } account) return null;
        var match = RiotHistory.Matches.Where(m => !m.Remake && m.Player(account.Puuid) is not null).MaxBy(m => m.Start);
        return match is null ? null : DiscordEmbedFor(match, account, RiotHistory, DiscordSettings, LpByMatch());
    }

    /// <summary>One game's card: "Victory as Ahri · Mid", the numbers, the queue with LP and rank, and the game's best stat.</summary>
    internal DiscordEmbed? DiscordEmbedFor(RiotMatch match, RiotAccount account, RiotHistory history, DiscordSettings settings,
        IReadOnlyDictionary<string, GameLp> lpByMatch)
    {
        if (match.Player(account.Puuid) is not { } me || _game is not { } game) return null;
        var champion = game.Champions.FirstOrDefault(c => c.Key == me.Champion);
        var name = champion?.Name ?? "?";
        var title = me.Win ? L.F("Victory as {0}", name) : L.F("Defeat as {0}", name);
        if (settings.ShowRole && me.Role is { } role && RiotQueues.ModeOf(match.Queue) == RiotGameMode.Rift) title += " · " + role.DisplayName();

        var numbers = new List<string> { $"**{me.Kills} / {me.Deaths} / {me.Assists}**" };
        if (settings.ShowCs) numbers.Add(L.F("{0} CS", me.Cs));
        if (settings.ShowDuration && match.Duration > 0) numbers.Add($"{match.Duration / 60}:{match.Duration % 60:00}");
        var lines = new List<string> { string.Join(" · ", numbers) };

        var second = new List<string>();
        if (settings.ShowQueue) second.Add(OverlayQueueName(match.Queue));
        var estimated = false;
        if (lpByMatch.TryGetValue(match.Id, out var lp))
        {
            second.Add(PlayerStatsFormat.LpChange(lp.Change, lp.Estimated));
            estimated = lp.Estimated;
        }
        // The rank now is the rank after this game only when it's your newest game in that queue.
        var queue = match.Queue == RiotQueues.RankedSolo ? "RANKED_SOLO_5x5" : match.Queue == RiotQueues.RankedFlex ? "RANKED_FLEX_SR" : null;
        if (settings.ShowRank && queue is not null
            && history.Matches.Where(m => m.Queue == match.Queue && m.Player(account.Puuid) is not null).MaxBy(m => m.Start) == match
            && history.Ranks.FirstOrDefault(r => r.Queue == queue && r.Tier.Length > 0) is { } rank)
            second.Add(RankText(rank));
        if (second.Count > 0) lines.Add(string.Join(" · ", second));

        if (settings.ShowBestStat && GameHighlight.For(match, me) is { } best) lines.Add("★ " + best);

        var footer = estimated ? "Roster Control · " + L.T("* Estimated: the app's rank checks spanned several games.") : "Roster Control";
        return new DiscordEmbed(title, string.Join("\n", lines), me.Win ? DiscordWin : DiscordLoss,
            champion is null ? null : AssetUrls.ChampionSquare(game.Version, champion.ImageFile),
            settings.ShowRiotId ? $"{account.GameName}#{account.TagLine}" : null, footer,
            match.StartedAt.AddSeconds(match.Duration));
    }
}
