using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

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
                if (await DiscordMessageFor(match, account, history, settings, lp) is not { } post) continue;
                var result = await _discord.PostAsync(settings.Webhook, post.Message);
                switch (result)
                {
                    case DiscordPostResult.Sent:
                        settings.PostedThrough = Math.Max(settings.PostedThrough, match.Start);
                        settings.LastPostAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                        settings.LastPostTitle = post.Title;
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
        var note = L.T("Test post from Roster Control");
        var newest = NewestDiscordGame();
        var post = RiotAccount is { } account && newest is not null ? await DiscordMessageFor(newest, account, RiotHistory, settings, LpByMatch(), note) : null;
        var message = post?.Message ?? new DiscordMessage(new DiscordEmbed(L.F("Victory as {0}", "Ahri"), "**8 / 2 / 11**", DiscordWin, Footer: note));
        var result = await _discord.PostAsync(settings.Webhook, message);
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

    /// <summary>Your newest game that isn't a remake: the page's preview and the test post.</summary>
    private RiotMatch? NewestDiscordGame() => RiotAccount is { } account
        ? RiotHistory.Matches.Where(m => !m.Remake && m.Player(account.Puuid) is not null).MaxBy(m => m.Start)
        : null;

    /// <summary>The text card for your newest game with the page's choices (the page's preview); null without one.</summary>
    internal DiscordEmbed? DiscordPreview() =>
        RiotAccount is { } account && NewestDiscordGame() is { } match ? DiscordEmbedFor(match, account, RiotHistory, DiscordSettings, LpByMatch()) : null;

    /// <summary>The picture for your newest game (the page's preview of the image style), and the line under it.</summary>
    internal (GameCardInfo Card, string? Line)? DiscordImagePreview()
    {
        if (RiotAccount is not { } account || NewestDiscordGame() is not { } match || GameCardFor(match, account.Puuid) is not { } card) return null;
        return (card with { ShowRiotId = DiscordSettings.ShowRiotId }, DiscordImageLine(match, account, RiotHistory, DiscordSettings));
    }

    /// <summary>
    /// One game's post: the game card picture (as Save as image makes it) with the rank and best stat in a line of text,
    /// or the text card (the text style, or when the picture can't be made). <paramref name="note"/> goes with it (a test post).
    /// </summary>
    internal async Task<(DiscordMessage Message, string Title)?> DiscordMessageFor(RiotMatch match, RiotAccount account, RiotHistory history,
        DiscordSettings settings, IReadOnlyDictionary<string, GameLp> lpByMatch, string? note = null)
    {
        if (DiscordEmbedFor(match, account, history, settings, lpByMatch) is not { } embed) return null;
        if (settings.Style == DiscordStyles.Image && RenderImage is { } render && GameCardFor(match, account.Puuid) is { } card)
        {
            try
            {
                using var bitmap = await render(GameCardImage.Build(card with { ShowRiotId = settings.ShowRiotId }));
                using var png = new MemoryStream();
                bitmap.Save(png);
                var lines = new[] { note is null ? null : "-# " + note, DiscordImageLine(match, account, history, settings) }.OfType<string>().ToList();
                return (new DiscordMessage(Image: png.ToArray(), Content: lines.Count > 0 ? string.Join("\n", lines) : null), embed.Title);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The game card for Discord couldn't be made; posting the text card");
            }
        }
        return (new DiscordMessage(note is null ? embed : embed with { Footer = note }), embed.Title);
    }

    /// <summary>The line under the picture: the game's best stat and the rank after it, as picked; null when neither.</summary>
    internal static string? DiscordImageLine(RiotMatch match, RiotAccount account, RiotHistory history, DiscordSettings settings)
    {
        var parts = new List<string>();
        if (settings.ShowBestStat && match.Player(account.Puuid) is { } me && GameHighlight.For(match, me) is { } best) parts.Add("★ " + best);
        if (DiscordRankAfter(match, account, history, settings) is { } rank) parts.Add(rank);
        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    /// <summary>The rank after the game: the rank now, only on your newest game in that queue (when picked).</summary>
    private static string? DiscordRankAfter(RiotMatch match, RiotAccount account, RiotHistory history, DiscordSettings settings)
    {
        var queue = match.Queue == RiotQueues.RankedSolo ? "RANKED_SOLO_5x5" : match.Queue == RiotQueues.RankedFlex ? "RANKED_FLEX_SR" : null;
        if (!settings.ShowRank || queue is null) return null;
        if (history.Matches.Where(m => m.Queue == match.Queue && m.Player(account.Puuid) is not null).MaxBy(m => m.Start) != match) return null;
        return history.Ranks.FirstOrDefault(r => r.Queue == queue && r.Tier.Length > 0) is { } rank ? RankText(rank) : null;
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
        if (DiscordRankAfter(match, account, history, settings) is { } rank) second.Add(rank);
        if (second.Count > 0) lines.Add(string.Join(" · ", second));

        if (settings.ShowBestStat && GameHighlight.For(match, me) is { } best) lines.Add("★ " + best);

        var footer = estimated ? "Roster Control · " + L.T("* Estimated: the app's rank checks spanned several games.") : "Roster Control";
        return new DiscordEmbed(title, string.Join("\n", lines), me.Win ? DiscordWin : DiscordLoss,
            champion is null ? null : AssetUrls.ChampionSquare(game.Version, champion.ImageFile),
            settings.ShowRiotId ? $"{account.GameName}#{account.TagLine}" : null, footer,
            match.StartedAt.AddSeconds(match.Duration));
    }
}
