using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using RosterControl.Core.GameData;
using RosterControl.Core.Localization;
using RosterControl.Core.Model;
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
    private Avalonia.Threading.DispatcherTimer? _dashboardRefresh;
    private OverlaySettings? _overlaySettings;

    /// <summary>Games the League client said ended that Riot hasn't published yet (the counter counts them meanwhile).</summary>
    private readonly List<ClientGameResult> _clientResults = [];

    /// <summary>Raised by "Show now" (per overlay id): a page showing its overlay now and then brings it up when this changes.</summary>
    private readonly Dictionary<string, int> _overlayShowNow = [];

    /// <summary>The champion (and skin) you played last, kept after the game ends for the last-game overlay's art.</summary>
    private (InGameChampion Game, DateTimeOffset At)? _lastPlayed;

    /// <summary>The newest roll on the Random pick page, and the newest single pick (for a randomizer that leaves out teams).</summary>
    private OverlayRollData? _lastRoll, _lastSingleRoll;
    // Starts anywhere: a page left open from the last run mustn't take a new roll for the one it already showed
    private int _rollCount = Random.Shared.Next(1, 1 << 30);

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
            // One W/L counter and one badge (before several): they become the first two overlays, with the same links.
            settings.Migrate(OverlayTypeName);
            if (settings.Port is < OverlayServerDefaults.MinPort or > OverlayServerDefaults.MaxPort) settings.Port = OverlayServerDefaults.Port;
            settings.NetworkHost ??= "";
            if (settings.Key is not { Length: >= 16 }) settings.Key = NewOverlayKey();
            _preferences.Set(OverlaysKey, settings);
            return _overlaySettings = settings;
        }
    }

    /// <summary>An overlay type's name: the list's default names, and the Add menu.</summary>
    public static string OverlayTypeName(string type) => type switch
    {
        OverlayTypes.Record => L.T("W/L counter"),
        OverlayTypes.Badge => L.T("Rank badge"),
        OverlayTypes.LastGame => L.T("Last game"),
        OverlayTypes.Goal => L.T("Goal"),
        OverlayTypes.Streak => L.T("Streak"),
        OverlayTypes.Randomizer => L.T("Randomizer"),
        OverlayTypes.Dashboard => L.T("Live dashboard"),
        _ => L.T("Carousel"),
    };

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
        // New timelines: the dashboard's lane page (a short wait, as they come in one after another).
        LaneReportsChanged += (_, _) =>
        {
            if (_overlayServer is not { IsRunning: true } || OverlaySettings.Items?.Any(i => i.IsDashboard) != true) return;
            _dashboardRefresh ??= new Avalonia.Threading.DispatcherTimer(TimeSpan.FromSeconds(3), Avalonia.Threading.DispatcherPriority.Background, (_, _) =>
            {
                _dashboardRefresh?.Stop();
                PublishOverlays();
            });
            _dashboardRefresh.Stop();
            _dashboardRefresh.Start();
        };
        // A game started or ended: the champion you're playing comes and goes on the overlays that show it.
        _client.InGameChanged += (_, _) =>
        {
            if (_client.InGame is { } game) _lastPlayed = (game, DateTimeOffset.UtcNow);
            PublishOverlays();
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RiotAccount))
            {
                _clientResults.Clear();
                OnPropertyChanged(nameof(ShowOverlays));
                ApplyOverlayServer();
            }
            else if (e.PropertyName is nameof(RiotHistory)) PublishOverlays();
            else if (e.PropertyName is nameof(CurrentLanguage)) PublishOverlays();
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
        // The end-of-game screen didn't say which champion: the one the client said you were playing.
        if (result.Champion is null && _lastPlayed is { } played && result.EndedAt - played.At < TimeSpan.FromHours(3))
            result = result with { Champion = played.Game.ChampionKey };
        _clientResults.RemoveAll(r => r.GameId == result.GameId || r.EndedAt < DateTimeOffset.UtcNow.AddDays(-2));
        _clientResults.Add(result);
        PublishOverlays();
    }

    /// <summary>Sends every overlay's latest data to its pages (and the overlays page's previews).</summary>
    internal void PublishOverlays()
    {
        Overlays?.OnOverlayDataChanged();
        // The home-screen widgets follow the same changes (games, rank, goals, the account).
        PublishHomeWidgets();
        if (_overlayServer is not { IsRunning: true } server) return;
        var items = OverlaySettings.Items ?? [];
        foreach (var item in items)
            server.Publish(item.Id, JsonSerializer.Serialize(OverlayState(item), OverlayJson), item.IsDashboard ? OverlayServer.Pages.Dashboard : OverlayServer.Pages.Overlay);
        server.Retain(items.Select(i => i.Id).ToList());
    }

    /// <summary>Brings an overlay up on the stream now (shown now and then), or plays its entrance again (shown always).</summary>
    internal void ShowOverlayNow(string id)
    {
        _overlayShowNow[id] = _overlayShowNow.GetValueOrDefault(id) + 1;
        PublishOverlays();
    }

    /// <summary>What an overlay's page gets: its look, timing and figures (a carousel: each slide's).</summary>
    internal Dictionary<string, object?> OverlayState(OverlayItem item)
    {
        if (item.IsDashboard) return DashboardState(item.Dashboard!);
        var showNow = _overlayShowNow.GetValueOrDefault(item.Id);
        if (item.IsCarousel)
            return new()
            {
                ["kind"] = OverlayTypes.Carousel, ["timing"] = item.Timing, ["slideSeconds"] = item.SlideSeconds, ["showNow"] = showNow,
                ["slides"] = (item.Slides ?? []).Select(OverlayContentState).ToList(),
            };
        var state = OverlayContentState(item);
        state["timing"] = item.Timing;
        state["showNow"] = showNow;
        return state;
    }

    /// <summary>
    /// One overlay's (or slide's) look and figures. "empty": nothing to show right now (no streak, no game yet, no roll):
    /// the page hides it, and a carousel skips it.
    /// </summary>
    internal Dictionary<string, object?> OverlayContentState(OverlayContent content)
    {
        var state = new Dictionary<string, object?> { ["kind"] = content.Type, ["style"] = content.Style };
        if (RiotAccount is null && content.Type != OverlayTypes.Randomizer)
        {
            state["message"] = L.T("Link a Riot account in Roster Control to show this overlay.");
            return state;
        }
        switch (content.Type)
        {
            case OverlayTypes.Record:
                state["record"] = RecordOverlayData(content.Record!);
                break;
            case OverlayTypes.Badge:
                state["badge"] = BadgeOverlayData(content.Badge!);
                break;
            case OverlayTypes.LastGame:
                var game = LastGameOverlayData(content.LastGame!);
                state["lastGame"] = game;
                state["empty"] = game is null;
                break;
            case OverlayTypes.Goal:
                var goal = GoalOverlayData(content.Goal!);
                state["goal"] = goal;
                state["empty"] = goal is null;
                break;
            case OverlayTypes.Streak:
                var streak = StreakOverlayData(content.Streak!);
                state["streak"] = streak;
                state["empty"] = streak is not { Shown: true };
                break;
            case OverlayTypes.Randomizer:
                var roll = RollOverlayData(content.Randomizer!);
                state["roll"] = roll;
                state["empty"] = roll is null;
                break;
        }
        if (OverlayTypes.ShowsInGameChampion(content.Type)) state["champion"] = OverlayChampion(content.Style);
        return state;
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

    /// <summary>A W/L counter now: wins and losses since its reset (with games the client reported that Riot hasn't yet).</summary>
    internal (int Wins, int Losses, int Waiting) OverlayRecordCount(RecordOverlay settings) =>
        RiotAccount is { } account ? OverlayRecord.Count(RiotHistory, account.Puuid, settings, _clientResults) : (0, 0, 0);

    /// <summary>What a W/L counter shows (the page, and the preview on the overlays page); null without an account.</summary>
    internal RecordOverlayData? RecordOverlayData(RecordOverlay settings)
    {
        if (RiotAccount is not { } account) return null;
        var (wins, losses, _) = OverlayRecordCount(settings);
        int? lp = null;
        if (settings.ShowLpChange)
        {
            var queue = settings.Queues.Contains(RiotQueues.RankedSolo) ? "RANKED_SOLO_5x5" : settings.Queues.Contains(RiotQueues.RankedFlex) ? "RANKED_FLEX_SR" : null;
            if (queue is not null) lp = OverlayRecord.LpChangeSince(RankSnapshots, account.Puuid, queue, settings.ResetAt);
        }
        string? streak = null;
        var streakWin = true;
        if (settings.ShowStreak)
        {
            var (count, win) = OverlayStreaks.Current(RiotHistory, account.Puuid, settings.Queues, _clientResults);
            if (count >= OverlayStreaks.Shown && (win || settings.StreakLosses))
            {
                streak = StreakText(count, win);
                streakWin = win;
            }
        }
        return new RecordOverlayData(
            settings.Label.Trim(), wins, losses, L.F("{0}W", wins), L.F("{0}L", losses),
            settings.ShowWinRate && wins + losses > 0 ? L.F("{0} win rate", PlayerStatsFormat.Percent((double)wins / (wins + losses))) : null,
            lp is { } change ? PlayerStatsFormat.LpChange(change, false) : null,
            lp is not < 0, streak, streakWin);
    }

    private static string StreakText(int count, bool win) =>
        win ? L.P("{0} win streak", "{0} win streak", count) : L.P("{0} loss streak", "{0} loss streak", count);

    /// <summary>What a rank badge shows (the page, and the preview on the overlays page); null without an account.</summary>
    internal BadgeOverlayData? BadgeOverlayData(BadgeOverlay settings)
    {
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

    /// <summary>What a last-game overlay shows: the newest game in its queues; null without one (or an account).</summary>
    internal LastGameOverlayData? LastGameOverlayData(LastGameOverlay settings)
    {
        if (RiotAccount is not { } account) return null;
        if (OverlayGames.Last(RiotHistory, account.Puuid, settings.Queues, _clientResults) is not { } game) return null;
        var championKey = game.Me?.Champion ?? game.Client?.Champion;
        // The skin you played it with, when the League client said (else the base skin's art).
        var skin = championKey is { } k && _lastPlayed is { } played && played.Game.ChampionKey == k && (game.EndedAt - played.At).Duration() < TimeSpan.FromHours(3)
            ? played.Game.SkinNum : 0;
        var art = championKey is { } key && settings.Art != OverlayChampionModes.Off ? ChampionArt(key, skin) : null;
        int? kills = game.Me?.Kills ?? game.Client?.Kills, deaths = game.Me?.Deaths ?? game.Client?.Deaths, assists = game.Me?.Assists ?? game.Client?.Assists;
        int? cs = game.Me?.Cs ?? game.Client?.Cs;
        var duration = game.Match?.Duration ?? game.Client?.Duration;
        string? kda = null, ratio = null, csText = null, lp = null;
        if (settings.ShowKda && kills is { } ki && deaths is { } d && assists is { } a)
        {
            kda = $"{ki} / {d} / {a}";
            ratio = L.F("{0} KDA", ((double)(ki + a) / Math.Max(1, d)).ToString("0.0", L.Culture));
        }
        if (settings.ShowCs && cs is { } c)
            csText = duration is > 60 and var seconds
                ? L.F("{0} CS · {1}/min", c, (c / (seconds / 60.0)).ToString("0.0", L.Culture))
                : L.F("{0} CS", c);
        var lpPositive = true;
        // The LP it was worth: from the rank checks around it, marked when they spanned several games (the running rule).
        if (settings.ShowLp && game.Match is { } match && LpByMatch().TryGetValue(match.Id, out var change))
        {
            lp = PlayerStatsFormat.LpChange(change.Change, change.Estimated);
            lpPositive = change.Change >= 0;
        }
        return new LastGameOverlayData(
            game.GameId ?? 0, settings.Label.Trim(), game.Win ? L.T("Victory") : L.T("Defeat"), game.Win,
            art?.Name ?? (championKey is { } n ? ChampionArt(n, 0)?.Name : null),
            settings.Art == OverlayChampionModes.Icon ? art?.Icon : null,
            settings.Art == OverlayChampionModes.Splash ? art?.Splash : null,
            settings.Art == OverlayChampionModes.Splash ? art?.SplashBase : null,
            kda, ratio, csText, lp, lpPositive,
            settings.ShowDuration && duration is > 0 and var length ? $"{length / 60}:{length % 60:00}" : null,
            settings.ShowQueue ? OverlayQueueName(game.Queue) : null,
            lp is not null && lp.EndsWith('*') ? L.T("* Estimated: the app's rank checks spanned several games.") : null);
    }

    internal static string OverlayQueueName(int queue) => queue switch
    {
        RiotQueues.RankedSolo => L.T("Ranked Solo/Duo"),
        RiotQueues.RankedFlex => L.T("Ranked Flex"),
        RiotQueues.NormalDraft => L.T("Normal draft"),
        RiotQueues.Aram => L.T("ARAM"),
        _ => L.T("Other"),
    };

    /// <summary>The goal a goal overlay follows: the one picked, else the first not reached yet (or the first); null without goals.</summary>
    internal GoalViewModel? OverlayGoal(GoalOverlay settings)
    {
        var goals = GoalViewModels();
        return goals.FirstOrDefault(g => g.Goal.Id == settings.GoalId)
            ?? (settings.GoalId.Length == 0 ? goals.FirstOrDefault(g => !g.Reached) ?? goals.FirstOrDefault() : null);
    }

    /// <summary>What a goal overlay shows; null without the goal (none set, or the picked one was removed).</summary>
    internal GoalOverlayData? GoalOverlayData(GoalOverlay settings)
    {
        if (OverlayGoal(settings) is not { } goal) return null;
        var fraction = Math.Clamp(goal.Progress.Fraction, 0, 1);
        return new GoalOverlayData(settings.Label.Trim(), goal.Title, goal.ProgressText, settings.ShowBar ? fraction : null, goal.Reached,
            PlayerStatsFormat.Percent(fraction));
    }

    /// <summary>What a streak overlay shows; Shown is false below its number of games in a row (or a losing run, when it leaves those out).</summary>
    internal StreakOverlayData? StreakOverlayData(StreakOverlay settings)
    {
        if (RiotAccount is not { } account) return null;
        var (count, win) = OverlayStreaks.Current(RiotHistory, account.Puuid, settings.Queues, _clientResults);
        var shown = count >= settings.MinGames && (win || settings.ShowLosses);
        return new StreakOverlayData(settings.Label.Trim(), count, win, shown, count.ToString(L.Culture),
            win ? L.T("Win streak") : L.T("Loss streak"), StreakText(count, win));
    }

    /// <summary>What a randomizer shows: the newest roll (or the newest single pick, when it leaves out teams); null before one.</summary>
    internal OverlayRollData? RollOverlayData(RandomizerOverlay settings)
    {
        var roll = settings.ShowTeams ? _lastRoll : _lastSingleRoll;
        return roll is null ? null : roll with { Label = settings.Label.Trim(), Spin = settings.Spin, Art = settings.Art };
    }

    /// <summary>
    /// A roll on the Random pick page (or a test roll from the overlays page): the randomizer overlays spin a reel
    /// through <paramref name="roll"/>'s pool and land on its picks.
    /// </summary>
    public void ShowRollOnOverlays(RandomRoll roll)
    {
        if (_game is not { } game || roll.Picks.Count == 0) return;
        var byId = game.Champions.GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var picks = new List<OverlayRollPick>();
        foreach (var pick in roll.Picks)
        {
            if (!byId.TryGetValue(pick.ChampionId, out var champion)) continue;
            picks.Add(new OverlayRollPick(champion.Name, AssetUrls.ChampionSquare(game.Version, champion.ImageFile),
                AssetUrls.ChampionCentered(champion.Id), AssetUrls.ChampionCentered(champion.Id), pick.Role?.DisplayName()));
        }
        if (picks.Count == 0) return;
        var reel = roll.Pool.Select(id => byId.GetValueOrDefault(id)).OfType<ChampionInfo>().DistinctBy(c => c.Id)
            .Select(c => AssetUrls.ChampionSquare(game.Version, c.ImageFile)).Take(40).ToList();
        if (reel.Count == 0) reel = picks.Select(p => p.Icon).ToList();
        var data = new OverlayRollData(++_rollCount, roll.Team, "", reel, picks, roll.Rerolled, true, OverlayChampionModes.Splash);
        _lastRoll = data;
        if (!roll.Team) _lastSingleRoll = data;
        PublishOverlays();
    }

    /// <summary>A roll to see a randomizer overlay at work while setting it up: a random champion from the whole game.</summary>
    internal void TestRoll()
    {
        if (_game is not { } game || game.Champions.Count == 0) return;
        var pool = game.Champions.OrderBy(_ => Random.Shared.Next()).Take(30).Select(c => c.Id).ToList();
        ShowRollOnOverlays(new RandomRoll(false, [new RandomRollPick(pool[0], null)], pool));
    }
}

/// <summary>The W/L counter's figures, as its page gets them (camelCase JSON).</summary>
public sealed record RecordOverlayData(string Label, int Wins, int Losses, string WinsShort, string LossesShort, string? WinRate, string? Lp, bool LpPositive,
    string? Streak = null, bool StreakWin = true);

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

/// <summary>
/// The last-game overlay's figures (camelCase JSON). GameId: which game (a new one pops the overlay up; Riot's copy
/// replacing the client's doesn't). Lp ends with "*" when estimated; Note then says so.
/// </summary>
public sealed record LastGameOverlayData(long GameId, string Label, string Result, bool Win, string? Champion, string? Icon, string? Splash, string? SplashBase,
    string? Kda, string? KdaRatio, string? Cs, string? Lp, bool LpPositive, string? Duration, string? Queue, string? Note);

/// <summary>The goal overlay's figures: Fraction (0–1) when the bar shows.</summary>
public sealed record GoalOverlayData(string Label, string Title, string Progress, double? Fraction, bool Reached, string Percent);

/// <summary>The streak overlay's figures: "4" and "Win streak"; Shown false when it's hidden.</summary>
public sealed record StreakOverlayData(string Label, int Count, bool Win, bool Shown, string CountText, string Caption, string Text);

/// <summary>A champion a roll landed on (Role: the team seat's).</summary>
public sealed record OverlayRollPick(string Name, string Icon, string Splash, string SplashBase, string? Role);

/// <summary>
/// A roll on the randomizer overlay: Id goes up with each roll (the page spins again); Reel: the portraits it spins
/// through; Rerolled: the one team seat rolled again (the others stay).
/// </summary>
public sealed record OverlayRollData(int Id, bool Team, string Label, IReadOnlyList<string> Reel, IReadOnlyList<OverlayRollPick> Picks, int? Rerolled, bool Spin, string Art);

/// <summary>A roll on the Random pick page, for the randomizer overlays: the picks (with the team seat's role) and the pool the reel spins through.</summary>
public sealed record RandomRoll(bool Team, IReadOnlyList<RandomRollPick> Picks, IReadOnlyList<string> Pool, int? Rerolled = null);

public sealed record RandomRollPick(string ChampionId, Core.Model.Position? Role);
