using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using RosterControl.Core.GameData;
using RosterControl.Core.Localization;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Stream overlays: the app serves a W/L counter and a rank badge to OBS Browser Sources (Windows, with a Riot account
/// linked). Settings in preferences "overlays"; the pages get new data after every refresh, rank change, game the League
/// client says ended, and settings change.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string OverlaysKey = "overlays";
    private OverlayServer? _overlayServer;
    private OverlaySettings? _overlaySettings;

    /// <summary>Games the League client said ended that Riot hasn't published yet (the counter counts them meanwhile).</summary>
    private readonly List<ClientGameResult> _clientResults = [];

    /// <summary>Raised by "Show now": a page showing its overlay now and then brings it up when this changes.</summary>
    private int _recordShowNow, _badgeShowNow;

    private static readonly JsonSerializerOptions OverlayJson = new(JsonSerializerDefaults.Web);

    /// <summary>Where OBS runs: not phones and tablets. Riot lookups have to be set up too.</summary>
    public bool OverlaysSupported => !OperatingSystem.IsIOS() && !OperatingSystem.IsAndroid() && RiotSupported;

    /// <summary>The overlays page in My history: with a Riot account, where OBS runs.</summary>
    public bool ShowOverlays => OverlaysSupported && HasRiotAccount;

    /// <summary>Why the server isn't running when it should (the port is taken); null when fine.</summary>
    [ObservableProperty]
    private string? _overlayError;

    public bool OverlaysRunning => _overlayServer?.IsRunning == true;
    public int OverlayConnections => _overlayServer?.Connected ?? 0;

    internal OverlaySettings OverlaySettings
    {
        get
        {
            if (_overlaySettings is not null) return _overlaySettings;
            var settings = _preferences.Get(OverlaysKey, new OverlaySettings());
            settings.Record ??= new RecordOverlay();
            settings.Badge ??= new BadgeOverlay();
            settings.Record.Style ??= OverlayStyle.ForRecord();
            settings.Badge.Style ??= OverlayStyle.ForBadge();
            settings.Record.Queues ??= [RiotQueues.RankedSolo];
            settings.Record.Timing ??= new OverlayTiming();
            settings.Badge.Timing ??= new OverlayTiming();
            settings.Record.Style.Normalize();
            settings.Badge.Style.Normalize();
            settings.Record.Timing.Normalize();
            settings.Badge.Timing.Normalize();
            if (settings.Port is < OverlayServerDefaults.MinPort or > OverlayServerDefaults.MaxPort) settings.Port = OverlayServerDefaults.Port;
            if (settings.Badge.Queue is not ("RANKED_SOLO_5x5" or "RANKED_FLEX_SR")) settings.Badge.Queue = "RANKED_SOLO_5x5";
            settings.Badge.TopChampions = Math.Clamp(settings.Badge.TopChampions, 0, 3);
            settings.NetworkHost ??= "";
            if (settings.Key is not { Length: >= 16 }) settings.Key = NewOverlayKey();
            // Counting starts when the counter is first set up.
            if (settings.Record.ResetAt == default) settings.Record.ResetAt = DateTimeOffset.UtcNow;
            _preferences.Set(OverlaysKey, settings);
            return _overlaySettings = settings;
        }
    }

    /// <summary>A new random key for the overlays' addresses (old links stop working).</summary>
    internal static string NewOverlayKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));

    /// <summary>Saves the settings and updates the server and the pages.</summary>
    internal void SaveOverlaySettings(bool restartServer = false)
    {
        _preferences.Set(OverlaysKey, OverlaySettings);
        if (restartServer) ApplyOverlayServer();
        else PublishOverlays();
    }

    private void InitOverlays()
    {
        _client.GameFinished += (_, result) => OnClientGameFinished(result);
        // A game started or ended: the champion you're playing comes and goes on the overlays that show it.
        _client.InGameChanged += (_, _) => PublishOverlays();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RiotAccount))
            {
                _clientResults.Clear();
                OnPropertyChanged(nameof(ShowOverlays));
                ApplyOverlayServer();
            }
            else if (e.PropertyName is nameof(RiotHistory)) PublishOverlays();
            else if (e.PropertyName is nameof(OverlayConnections) or nameof(OverlaysRunning) or nameof(OverlayError)) Overlays?.OnServerChanged();
        };
    }

    /// <summary>Starts, restarts or stops the server to match the settings (on, with a Riot account, where supported).</summary>
    internal void ApplyOverlayServer()
    {
        var settings = OverlaySettings;
        var wanted = settings.Enabled && HasRiotAccount && OverlaysSupported;
        var server = _overlayServer;
        if (!wanted)
        {
            server?.Stop();
            OverlayError = null;
        }
        else if (server is null || !server.IsRunning || server.Port != settings.Port || server.AllowsNetwork != settings.AllowNetwork)
        {
            server ??= _overlayServer = CreateOverlayServer();
            try
            {
                server.Start(settings.Port, settings.AllowNetwork, settings.Key);
                OverlayError = null;
            }
            catch (SocketException ex)
            {
                _logger.LogWarning(ex, "The overlay server couldn't start on port {Port}", settings.Port);
                OverlayError = L.F("Port {0} is in use by another app. Choose another port.", settings.Port);
            }
        }
        OnPropertyChanged(nameof(OverlaysRunning));
        OnPropertyChanged(nameof(OverlayConnections));
        PublishOverlays();
    }

    private OverlayServer CreateOverlayServer()
    {
        var server = new OverlayServer(_logger);
        server.ConnectionsChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(OverlayConnections)));
        return server;
    }

    /// <summary>The key changed: restart with it (and every open page has to be given the new link).</summary>
    internal void RestartOverlayServer()
    {
        _overlayServer?.Stop();
        ApplyOverlayServer();
    }

    private void OnClientGameFinished(ClientGameResult result)
    {
        if (RiotAccount is null) return;
        _clientResults.RemoveAll(r => r.GameId == result.GameId || r.EndedAt < DateTimeOffset.UtcNow.AddDays(-2));
        _clientResults.Add(result);
        PublishOverlays();
    }

    /// <summary>Sends both overlays' latest data to their pages (and the overlays page's figures).</summary>
    internal void PublishOverlays()
    {
        Overlays?.OnOverlayDataChanged();
        if (_overlayServer is not { IsRunning: true } server) return;
        server.Publish("record", JsonSerializer.Serialize(RecordOverlayState(), OverlayJson));
        server.Publish("badge", JsonSerializer.Serialize(BadgeOverlayState(), OverlayJson));
    }

    /// <summary>Brings an overlay up on the stream now (shown now and then), or plays its entrance again (shown always).</summary>
    internal void ShowOverlayNow(string overlay)
    {
        if (overlay == "record") _recordShowNow++;
        else _badgeShowNow++;
        PublishOverlays();
    }

    /// <summary>The counter now: wins and losses since the reset (with games the client reported that Riot hasn't yet).</summary>
    internal (int Wins, int Losses, int Waiting) OverlayRecordCount() =>
        RiotAccount is { } account ? OverlayRecord.Count(RiotHistory, account.Puuid, OverlaySettings.Record, _clientResults) : (0, 0, 0);

    internal object RecordOverlayState()
    {
        var settings = OverlaySettings.Record;
        if (RecordOverlayData() is not { } record) return new { kind = "record", style = settings.Style, timing = settings.Timing, showNow = _recordShowNow, message = L.T("Link a Riot account in Roster Control to show this overlay.") };
        return new { kind = "record", style = settings.Style, timing = settings.Timing, showNow = _recordShowNow, record, champion = OverlayChampion(settings.Style) };
    }

    internal object BadgeOverlayState()
    {
        var settings = OverlaySettings.Badge;
        if (BadgeOverlayData() is not { } badge) return new { kind = "badge", style = settings.Style, timing = settings.Timing, showNow = _badgeShowNow, message = L.T("Link a Riot account in Roster Control to show this overlay.") };
        return new { kind = "badge", style = settings.Style, timing = settings.Timing, showNow = _badgeShowNow, badge, champion = OverlayChampion(settings.Style) };
    }

    /// <summary>The champion you're playing, for an overlay that shows it; null when it doesn't, or outside a game.</summary>
    private OverlayChampionArt? OverlayChampion(OverlayStyle style) =>
        style.Champion == OverlayChampionModes.Off ? null : InGameChampionArt();

    /// <summary>The champion you're playing in the game under way (League client), with its skin's art; null outside a game.</summary>
    internal OverlayChampionArt? InGameChampionArt() => _client.InGame is { } game ? ChampionArt(game.ChampionKey, game.SkinNum) : null;

    /// <summary>A champion for the overlays page's preview outside a game: the one you've played most, else the first.</summary>
    internal OverlayChampionArt? ExampleChampionArt()
    {
        if (_game is not { } game || game.Champions.Count == 0) return null;
        var puuid = RiotAccount?.Puuid;
        var most = puuid is null ? 0 : RiotHistory.Matches.Select(m => m.Player(puuid)?.Champion ?? 0).Where(k => k > 0)
            .GroupBy(k => k).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        return ChampionArt(most > 0 ? most : game.Champions.OrderBy(c => c.Name, StringComparer.Ordinal).First().Key, 0);
    }

    private OverlayChampionArt? ChampionArt(int key, int skin)
    {
        if (_game is not { } game || game.Champions.FirstOrDefault(c => c.Key == key) is not { } champion) return null;
        return new OverlayChampionArt(champion.Name, AssetUrls.ChampionSquare(game.Version, champion.ImageFile),
            AssetUrls.ChampionCentered(champion.Id, skin), AssetUrls.ChampionCentered(champion.Id));
    }

    /// <summary>What the W/L counter shows (the page, and the preview on the overlays page); null without an account.</summary>
    internal RecordOverlayData? RecordOverlayData()
    {
        var settings = OverlaySettings.Record;
        if (RiotAccount is not { } account) return null;
        var (wins, losses, _) = OverlayRecordCount();
        int? lp = null;
        if (settings.ShowLpChange)
        {
            var queue = settings.Queues.Contains(RiotQueues.RankedSolo) ? "RANKED_SOLO_5x5" : settings.Queues.Contains(RiotQueues.RankedFlex) ? "RANKED_FLEX_SR" : null;
            if (queue is not null) lp = OverlayRecord.LpChangeSince(RankSnapshots, account.Puuid, queue, settings.ResetAt);
        }
        return new RecordOverlayData(
            settings.Label.Trim(), wins, losses, L.F("{0}W", wins), L.F("{0}L", losses),
            settings.ShowWinRate && wins + losses > 0 ? L.F("{0} win rate", PlayerStatsFormat.Percent((double)wins / (wins + losses))) : null,
            lp is { } change ? PlayerStatsFormat.LpChange(change, false) : null,
            lp is not < 0);
    }

    /// <summary>What the rank badge shows (the page, and the preview on the overlays page); null without an account.</summary>
    internal BadgeOverlayData? BadgeOverlayData()
    {
        var settings = OverlaySettings.Badge;
        if (RiotAccount is not { } account) return null;
        var rank = RiotHistory.Ranks.FirstOrDefault(r => r.Queue == settings.Queue && r.Tier.Length > 0);
        var stats = new List<OverlayStat>();
        if (settings.ShowSeasonRecord && rank is not null)
        {
            var games = rank.Wins + rank.Losses;
            stats.Add(new(L.T("Season"), PlayerStatsFormat.Record(rank.Wins, rank.Losses) + " · " + PlayerStatsFormat.Percent(games > 0 ? (double)rank.Wins / games : double.NaN), null));
        }
        if (settings.ShowLpChange)
        {
            // Today: from the last check before midnight (local time) to now.
            var midnight = new DateTimeOffset(DateTime.Today);
            if (OverlayRecord.LpChangeSince(RankSnapshots, account.Puuid, settings.Queue, midnight) is { } change)
                stats.Add(new(L.T("Today"), PlayerStatsFormat.LpChange(change, false), change > 0 ? "win" : change < 0 ? "loss" : null));
        }

        // KDA, CS and champions: from the games in this queue the app has (until the season backfill, not the whole season).
        var queueId = settings.Queue == "RANKED_FLEX_SR" ? RiotQueues.RankedFlex : RiotQueues.RankedSolo;
        var mine = RiotHistory.Matches.Where(m => m.Queue == queueId && !m.Remake).Select(m => (Match: m, Me: m.Player(account.Puuid))).Where(x => x.Me is not null).ToList();
        var fromGames = false;
        if (mine.Count > 0 && settings.ShowKda)
        {
            var deaths = mine.Sum(x => x.Me!.Deaths);
            var kda = (double)mine.Sum(x => x.Me!.Kills + x.Me!.Assists) / Math.Max(1, deaths);
            stats.Add(new(L.T("KDA"), kda.ToString("0.0", L.Culture), null));
            fromGames = true;
        }
        if (mine.Count > 0 && settings.ShowCsPerMinute)
        {
            var minutes = mine.Sum(x => x.Match.Duration) / 60.0;
            stats.Add(new(L.T("CS/min"), (mine.Sum(x => x.Me!.Cs) / Math.Max(1, minutes)).ToString("0.0", L.Culture), null));
            fromGames = true;
        }
        var champions = new List<OverlayChampion>();
        if (settings.TopChampions > 0 && mine.Count > 0 && _game is { } game)
        {
            var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
            foreach (var top in mine.GroupBy(x => x.Me!.Champion).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Count(x => x.Me!.Win)).Take(settings.TopChampions))
            {
                if (!byKey.TryGetValue(top.Key, out var champion)) continue;
                var games = top.Count();
                champions.Add(new(AssetUrls.ChampionSquare(game.Version, champion.ImageFile), champion.Name,
                    L.F("{0} · {1}", PlayerStatsFormat.Percent((double)top.Count(x => x.Me!.Win) / games), games)));
            }
            fromGames |= champions.Count > 0;
        }
        return new BadgeOverlayData(
            settings.ShowEmblem && rank is not null ? $"emblem/{rank.Tier.ToLowerInvariant()}.png" : null,
            settings.ShowName ? (string.IsNullOrWhiteSpace(settings.NameOverride) ? account.GameName : settings.NameOverride.Trim()) : null,
            settings.ShowRank ? (rank is null ? L.T("Unranked") : RankName(rank.Tier, rank.Division)) : null,
            settings.ShowRank && rank is not null ? L.F("{0} LP", rank.Lp) : null,
            stats, champions,
            // The running rule: say when a figure isn't the whole season.
            fromGames ? L.F("KDA, CS and champions: your last {0} games in this queue", mine.Count) : null);
    }
}

/// <summary>The W/L counter's figures, as its page gets them (camelCase JSON).</summary>
public sealed record RecordOverlayData(string Label, int Wins, int Losses, string WinsShort, string LossesShort, string? WinRate, string? Lp, bool LpPositive);

/// <summary>One of the badge's stats; Tone "win" or "loss" colors the value.</summary>
public sealed record OverlayStat(string Label, string Value, string? Tone);

public sealed record OverlayChampion(string Icon, string Name, string Value);

/// <summary>
/// The champion you're playing, as an overlay shows it: its icon, and its skin's splash art (cropped around the
/// champion; SplashBase is the base skin's, for a chroma, which has no art of its own).
/// </summary>
public sealed record OverlayChampionArt(string Name, string Icon, string Splash, string SplashBase);

/// <summary>The rank badge's figures, as its page gets them (camelCase JSON). Emblem is "emblem/&lt;tier&gt;.png".</summary>
public sealed record BadgeOverlayData(string? Emblem, string? Name, string? Rank, string? Lp, IReadOnlyList<OverlayStat> Stats, IReadOnlyList<OverlayChampion> Champions, string? Note);
