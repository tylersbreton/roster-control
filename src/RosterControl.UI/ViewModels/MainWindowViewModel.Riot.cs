using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Settings → Riot account: the player's own Riot ID, whose games (through the project's Worker) fill in their record on
/// each champion, against lane opponents, rank and mastery. Checked at launch and hourly while open (games already on
/// the device are never fetched again), and on Refresh.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string RiotAccountKey = "riot.account";
    private const string RiotRegionKey = "riot.region";
    /// <summary>Per account (PUUID): the start of the newest game already summarised (epoch ms), so each game gets one summary.</summary>
    private const string SummarizedKey = "riot.summarizedThrough";
    /// <summary>Each account's last week reviewed (its Monday, yyyy-MM-dd).</summary>
    private const string WeeklyKey = "riot.weeklyReviewed";
    internal const string WeekPrefix = "week:";
    /// <summary>The LP history (<see cref="RankSnapshot"/>s), kept on the device: Riot only gives the current rank.</summary>
    private const string RankHistoryKey = "riot.rankHistory";
    private IRiotService _riot = null!;
    private CancellationTokenSource? _riotRefresh;
    private DispatcherTimer? _riotTimer;

    /// <summary>The connected account; null when none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRiotAccount), nameof(RiotAccountText), nameof(ShowDiscord))]
    private RiotAccount? _riotAccount;

    /// <summary>The account's games as last read; pages show <see cref="PlayerStats"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RiotRankText), nameof(RiotGamesText), nameof(RiotError), nameof(RiotFetchText))]
    private RiotHistory _riotHistory = RiotHistory.Empty;

    /// <summary>The player's own records by champion; null without an account (pages then show nothing of it).</summary>
    [ObservableProperty]
    private PlayerStatsIndex? _playerStats;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RiotGamesText), nameof(RiotError), nameof(RiotFetchText))]
    [NotifyCanExecuteChangedFor(nameof(RefreshRiotCommand), nameof(ConnectRiotCommand))]
    private bool _isRiotBusy;

    /// <summary>Over Match history's list while games are being checked for or fetched ("Fetching 3 new games…").</summary>
    public string RiotFetchText => RiotHistory.Pending > 0
        ? L.P("Fetching {0} new game…", "Fetching {0} new games…", RiotHistory.Pending)
        : L.T("Checking for new games…");

    /// <summary>Off in the UI tests, which turn it on where they check it.</summary>
    internal static bool RefreshOnVisit { get; set; } = true;

    /// <summary>A visit to Match history checks for new games, unless a check started in the last <see cref="VisitGap"/>.</summary>
    internal static TimeSpan VisitGap { get; set; } = TimeSpan.FromMinutes(2);

    private DateTimeOffset _riotRefreshedAt = DateTimeOffset.MinValue;

    /// <summary>Match history opened: new games fetched (shown over the list while it runs).</summary>
    public void RefreshRiotOnVisit()
    {
        if (!RefreshOnVisit || RiotAccount is null || IsRiotBusy || DateTimeOffset.UtcNow - _riotRefreshedAt < VisitGap) return;
        _ = RefreshRiotAsync(true);
    }

    /// <summary>Settings' Riot ID box ("Name#TAG").</summary>
    [ObservableProperty]
    private string _riotIdInput = "";

    [ObservableProperty]
    private RiotRegionChoice _selectedRiotRegion = null!;

    /// <summary>Why connecting failed (shown under the box).</summary>
    [ObservableProperty]
    private string? _riotConnectError;

    partial void OnPlayerStatsChanged(PlayerStatsIndex? value)
    {
        OnPropertyChanged(nameof(RiotGamesText));
        OnLastGameMaybeChanged();
        Rosters?.OnPlayerStatsChanged();
        if (CurrentPage is IPlayerStatsPage page && !ReferenceEquals(page, Rosters)) page.OnPlayerStatsChanged();
    }

    public bool RiotSupported => _riot.IsConfigured;
    public bool HasRiotAccount => RiotAccount is not null;
    public IReadOnlyList<RiotRegionChoice> RiotRegions { get; } = RiotRegion.All.Select(r => new RiotRegionChoice(r)).ToList();

    public string RiotAccountText => RiotAccount is { } a ? $"{a.RiotId} · {L.T(RiotRegion.Find(a.Platform)?.Name ?? a.Platform)}" : "";

    /// <summary>"Solo/Duo: Bronze II, 21 LP · Flex: Iron II, 21 LP", or "Unranked".</summary>
    public string RiotRankText
    {
        get
        {
            var parts = RiotHistory.Ranks
                .OrderBy(r => r.Queue == "RANKED_SOLO_5x5" ? 0 : 1)
                .Where(r => r.Queue is "RANKED_SOLO_5x5" or "RANKED_FLEX_SR")
                .Select(r => L.F("{0}: {1}", r.Queue == "RANKED_SOLO_5x5" ? L.T("Solo/Duo") : L.T("Flex"), RankText(r)))
                .ToList();
            return parts.Count == 0 ? L.T("Unranked") : string.Join(" · ", parts);
        }
    }

    public string RiotGamesText
    {
        get
        {
            var stats = PlayerStats;
            var games = L.F("{0} · {1}", L.P("{0} Summoner's Rift game", "{0} Summoner's Rift games", stats?.RiftGames ?? 0),
                L.P("{0} ARAM game", "{0} ARAM games", stats?.AramGames ?? 0));
            if (IsRiotBusy) return RiotHistory.Pending > 0 ? L.F("{0} · fetching games ({1} to go)…", games, RiotHistory.Pending) : L.F("{0} · checking for new games…", games);
            if (RiotHistory.CheckedAt is not { } at) return games;
            var local = at.ToLocalTime();
            return L.F("{0} · updated {1}", games, local.Date == DateTimeOffset.Now.Date ? local.ToString("t", L.Culture) : local.ToString("g", L.Culture));
        }
    }

    public string? RiotError => IsRiotBusy ? null : RiotHistory.Error;

    /// <summary>The account's LP history, oldest first (the Rank page).</summary>
    public IReadOnlyList<RankSnapshot> RankSnapshots =>
        RiotAccount is { } a ? _preferences.Get(RankHistoryKey, new List<RankSnapshot>()).Where(s => s.Puuid == a.Puuid).ToList() : [];

    /// <summary>Each ranked game's LP change (Solo/Duo and Flex): exact when the rank was checked right after it, else estimated.</summary>
    public IReadOnlyDictionary<string, GameLp> LpByMatch()
    {
        if (RiotAccount is not { } account) return new Dictionary<string, GameLp>();
        var snapshots = RankSnapshots;
        return RankHistory.Queues.SelectMany(q => LpPerGame.For(RiotHistory, snapshots, account.Puuid, q).Games)
            .GroupBy(g => g.MatchId).ToDictionary(g => g.Key, g => g.First());
    }

    private static string RankText(RiotRank r) => RankText(r.Tier, r.Division, r.Lp);

    /// <summary>"Gold II, 40 LP"; "Master, 120 LP" (no division from Master up).</summary>
    internal static string RankText(string tierId, string division, int lp)
    {
        var tier = TierName(tierId);
        return RankLadder.IsApex(tierId) ? L.F("{0}, {1} LP", tier, lp) : L.F("{0} {1}, {2} LP", tier, division, lp);
    }

    /// <summary>"Gold II" ("Master" from Master up).</summary>
    internal static string RankName(string tierId, string division) => RankLadder.IsApex(tierId) ? TierName(tierId) : TierName(tierId) + " " + division;

    internal static string TierName(string tierId)
    {
        return tierId switch
        {
            "IRON" => L.T("Iron"),
            "BRONZE" => L.T("Bronze"),
            "SILVER" => L.T("Silver"),
            "GOLD" => L.T("Gold||rank"),
            "PLATINUM" => L.T("Platinum"),
            "EMERALD" => L.T("Emerald"),
            "DIAMOND" => L.T("Diamond"),
            "MASTER" => L.T("Master"),
            "GRANDMASTER" => L.T("Grandmaster"),
            "CHALLENGER" => L.T("Challenger"),
            { Length: > 0 } t => char.ToUpperInvariant(t[0]) + t[1..].ToLowerInvariant(),
            _ => "",
        };
    }

    internal static string QueueName(string queue) => queue == "RANKED_SOLO_5x5" ? L.T("Ranked Solo/Duo") : L.T("Ranked Flex");

    /// <summary>A game's timeline, when its scoreboard is opened (kept on the device and the server once fetched).</summary>
    public async Task<RiotTimeline> LoadTimelineAsync(RiotMatch match, CancellationToken cancellationToken = default)
    {
        var timeline = await _riot.GetTimelineAsync(match.Platform.Length > 0 ? match.Platform : RiotAccount?.Platform ?? "na1", match.Id, cancellationToken,
            WantedTimelineVersion(match, RiotAccount?.Puuid));
        AddLaneReport(match, timeline);
        return timeline;
    }

    /// <summary>An opened game's players' ranks now (the Riot client reuses them for a few minutes).</summary>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<RiotRank>>> LoadRanksAsync(RiotMatch match, CancellationToken cancellationToken = default) =>
        _riot.GetRanksAsync(match.Platform.Length > 0 ? match.Platform : RiotAccount?.Platform ?? "na1",
            match.Players.Select(p => p.Puuid).Where(p => p.Length > 0).ToList(), cancellationToken);

    private void InitRiot(IRiotService riot)
    {
        _riot = riot;
        var platform = _preferences.Get(RiotRegionKey, "na1");
        // The fields, not the properties: the saved settings aren't written back at startup.
#pragma warning disable MVVMTK0034
        _selectedRiotRegion = RiotRegions.FirstOrDefault(r => r.Region.Platform == platform) ?? RiotRegions[0];
        _riotAccount = riot.IsConfigured ? _preferences.Get<RiotAccount?>(RiotAccountKey, null) : null;
#pragma warning restore MVVMTK0034
    }

    /// <summary>
    /// After restoring a backup with My history: its Riot account, region, LP history and goals are now this device's.
    /// Another account's games saved here are deleted (the restored one's are fetched again from the server).
    /// </summary>
    internal async Task ReloadRiotAfterRestoreAsync()
    {
        var before = RiotAccount;
        _riotRefresh?.Cancel();
        _riotTimer?.Stop();
        var platform = _preferences.Get(RiotRegionKey, "na1");
        SelectedRiotRegion = RiotRegions.FirstOrDefault(r => r.Region.Platform == platform) ?? RiotRegions[0];
        var account = _riot.IsConfigured ? _preferences.Get<RiotAccount?>(RiotAccountKey, null) : null;
        if (before is not null && before.Puuid != account?.Puuid)
        {
            RiotHistory = RiotHistory.Empty;
            ClearPlayerStats();
            ClearLaneReports();
            try
            {
                await _riot.ClearAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Couldn't delete the saved Riot games");
            }
        }
        RiotAccount = account;
        IsRiotBusy = false;
        StartRiot();
        GoalsChanged();
    }

    /// <summary>After startup: reads the saved games, then checks for new ones (at most hourly), and again every hour.</summary>
    private void StartRiot()
    {
        if (RiotAccount is null || !RiotSupported) return;
        DispatcherTimer.RunOnce(() => _ = RefreshRiotAsync(false), TimeSpan.FromSeconds(2));
        _riotTimer ??= new DispatcherTimer(TimeSpan.FromHours(1), DispatcherPriority.Background, (_, _) => _ = RefreshRiotAsync(false));
        _riotTimer.Start();
    }

    /// <summary>Delays after a game ends before its record is fetched: Riot publishes a game a minute or two after it ends.</summary>
    internal static readonly TimeSpan[] AfterGameDelays = [TimeSpan.FromSeconds(90), TimeSpan.FromMinutes(5)];

    /// <summary>A game just ended in the League client (Windows, with the integration on): fetch it once Riot has it.</summary>
    private void OnGameEnded()
    {
        if (RiotAccount is null || !RiotSupported) return;
        foreach (var delay in AfterGameDelays) DispatcherTimer.RunOnce(() => _ = RefreshRiotAsync(true), delay);
    }

    partial void OnSelectedRiotRegionChanged(RiotRegionChoice value)
    {
        if (value is not null) _preferences.Set(RiotRegionKey, value.Region.Platform);
    }

    private bool CanUseRiot() => !IsRiotBusy;

    [RelayCommand(CanExecute = nameof(CanUseRiot))]
    private async Task ConnectRiotAsync()
    {
        RiotConnectError = null;
        if (!RiotAccount.TryParseRiotId(RiotIdInput, out var name, out var tag))
        {
            RiotConnectError = L.T("Enter your Riot ID like Name#TAG: the name, then # and the tag shown under it in the League client.");
            return;
        }
        IsRiotBusy = true;
        try
        {
            var account = await _riot.FindAccountAsync(name, tag, SelectedRiotRegion.Region.Platform);
            _preferences.Set<RiotAccount?>(RiotAccountKey, account);
            RiotAccount = account;
            RiotIdInput = "";
        }
        catch (RiotException ex)
        {
            RiotConnectError = ex.Message;
            return;
        }
        finally
        {
            IsRiotBusy = false;
        }
        ShowToast(L.F("Connected {0}. Fetching your games…", RiotAccount!.RiotId), ToastKind.Success);
        StartRiot();
        await RefreshRiotAsync(true);
    }

    [RelayCommand(CanExecute = nameof(CanUseRiot))]
    private Task RefreshRiotAsync() => RefreshRiotAsync(true);

    /// <summary>Reads the account's games (fetching new ones when due or <paramref name="force"/>d) and rebuilds the stats.</summary>
    internal async Task RefreshRiotAsync(bool force)
    {
        if (RiotAccount is not { } account || _game is null || IsRiotBusy) return;
        _riotRefresh?.Cancel();
        var cts = _riotRefresh = new CancellationTokenSource();
        _riotRefreshedAt = DateTimeOffset.UtcNow;
        IsRiotBusy = true;
        try
        {
            var progress = new Progress<RiotHistory>(h => { if (!cts.IsCancellationRequested) _ = ShowRiotHistoryAsync(h); });
            var history = await _riot.GetHistoryAsync(account, force, progress, cts.Token);
            if (!cts.IsCancellationRequested && RiotAccount == account)
            {
                await ShowRiotHistoryAsync(history);
                var newGames = AfterRiotRefresh(account, history);
                UpdateLaneReports(account, history);
                // Roster suggestions: only when new games came in (they're what a suggestion is based on).
                if (newGames) await SuggestAsync(account, history);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Couldn't read the saved Riot games");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never take the app down over a refresh: say so, and the next refresh tries again.
            _logger.LogError(ex, "Refreshing the Riot games failed");
            Notify(NotificationKind.Riot, L.T("Couldn't refresh your games"), ex.Message, toast: true);
        }
        finally
        {
            if (_riotRefresh == cts) IsRiotBusy = false;
        }
    }

    /// <summary>The history and game data the stats (or the stats being worked out) are for.</summary>
    private (RiotHistory History, GameDataSnapshot Game)? _statsSource;
    private int _statsBuild;
    private Task _statsTask = Task.CompletedTask;

    /// <summary>
    /// Shows a refresh's history. The stats every page reads are worked out off the UI thread, and only when the games
    /// changed: a refresh with nothing new rebuilds no page (and an opened game keeps its Damage/Runes choice).
    /// </summary>
    private async Task ShowRiotHistoryAsync(RiotHistory history)
    {
        if (_game is not { } game) return;
        RiotHistory = history;
        OnPropertyChanged(nameof(RiotGamesText));
        // Same games as the stats shown or being worked out: wait for those (what runs after a refresh reads them).
        if (_statsSource is { } source && ReferenceEquals(source.Game, game) && SameGames(source.History, history))
        {
            await _statsTask;
            return;
        }
        _statsSource = (history, game);
        var build = ++_statsBuild;
        await (_statsTask = BuildAsync());

        async Task BuildAsync()
        {
            var stats = history.Account is null ? null : await Task.Run(() =>
            {
                var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Id);
                return new PlayerStatsIndex(history, key => byKey.GetValueOrDefault(key));
            });
            if (build == _statsBuild) PlayerStats = stats;
        }
    }

    private void ClearPlayerStats()
    {
        _statsSource = null;
        _statsBuild++;
        PlayerStats = null;
    }

    /// <summary>The same games (the saved-game reader hands back the same objects for unchanged files), ranks and mastery.</summary>
    internal static bool SameGames(RiotHistory a, RiotHistory b) =>
        a.Account == b.Account && a.Matches.Count == b.Matches.Count && a.Matches.Zip(b.Matches).All(p => ReferenceEquals(p.First, p.Second))
        && a.Ranks.SequenceEqual(b.Ranks) && a.Mastery.SequenceEqual(b.Mastery);

    /// <summary>
    /// After a refresh: a summary for each new game (a roll-up for older ones), the rank recorded for the LP history
    /// (with a notification for a promotion or demotion), and a notification if the refresh failed.
    /// </summary>
    /// <returns>Whether the refresh brought games the app hadn't seen (or the account's first).</returns>
    private bool AfterRiotRefresh(RiotAccount account, RiotHistory history)
    {
        if (history.Error is { } error)
            Notify(NotificationKind.Riot, L.T("Couldn't refresh your games"), error, toast: false);

        // Post-game summaries: the first time an account is seen, its games are just the starting point.
        var summarized = _preferences.Get(SummarizedKey, new Dictionary<string, long>());
        var newest = history.Matches.Count > 0 ? history.Matches.Max(m => m.Start) : 0;
        var newGames = false;
        if (!summarized.TryGetValue(account.Puuid, out var since))
        {
            newGames = history.Matches.Count > 0;
            summarized[account.Puuid] = newest;
            _preferences.Set(SummarizedKey, summarized);
        }
        else if (newest > since && _game is { } game)
        {
            newGames = true;
            var names = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Name);
            var (recaps, rollup) = GameRecaps.For(history, since, DateTimeOffset.UtcNow, key => names.GetValueOrDefault(key));
            if (rollup is not null) Notify(NotificationKind.Rollup, rollup.Title, rollup.Text, toast: recaps.Count == 0);
            // Oldest first, so the newest ends up on top; a toast only for the newest.
            foreach (var recap in recaps.Reverse())
                Notify(NotificationKind.PostGame, recap.Title, recap.Text, recap.MatchId, recap.Win, toast: recap == recaps[0], at: recap.PlayedAt);
            summarized[account.Puuid] = newest;
            _preferences.Set(SummarizedKey, summarized);
        }

        // LP history: only from a refresh that got the rank (an error keeps the old one).
        if (history.Error is null)
        {
            var snapshots = _preferences.Get(RankHistoryKey, new List<RankSnapshot>());
            var hadHistory = snapshots.Any(s => s.Puuid == account.Puuid);
            var before = snapshots.Count;
            var changes = RankHistory.Record(snapshots, account.Puuid, history.Ranks, DateTimeOffset.UtcNow);
            if (snapshots.Count != before || changes.Count > 0)
            {
                _preferences.Set(RankHistoryKey, snapshots);
                Rank?.OnPlayerStatsChanged();
                PublishOverlays();
            }
            foreach (var change in changes)
            {
                // The first rank seen is the history's start, not news; a queue placed later is.
                if (change.Kind == RankChangeKind.Placed && !hadHistory) continue;
                var name = RankName(change.After.Tier, change.After.Division);
                var title = change.Kind switch
                {
                    RankChangeKind.Promoted => L.F("Promoted to {0}", name),
                    RankChangeKind.Demoted => L.F("Demoted to {0}", name),
                    _ => L.F("Placed in {0}", name),
                };
                var text = L.F("{0} · {1} LP", QueueName(change.After.Queue), change.After.Lp);
                // Several games since the last check (the app wasn't running): say so, the change isn't one game's.
                if (change.Before is { } previous && RankHistory.GamesBetween(previous, change.After) is { Games: > 1 } span)
                    text += " · " + L.F("over {0} games since the last check", span.Games);
                Notify(NotificationKind.Rank, title, text);
            }
        }
        PostNewGamesToDiscord(account, history);
        CheckWeeklyReview(account, history);
        CheckHabits(account);
        GoalsChanged();
        return newGames;
    }

    /// <summary>
    /// The first refresh on or after a Monday reviews the week before, once (skipped if it had no games, and for an
    /// account just connected). Waits while games are still being fetched, so the week is whole.
    /// </summary>
    private void CheckWeeklyReview(RiotAccount account, RiotHistory history)
    {
        if (history.Error is not null || history.Pending > 0) return;
        var reviewed = _preferences.Get(WeeklyKey, new Dictionary<string, string>());
        DateOnly? last = reviewed.TryGetValue(account.Puuid, out var text) && DateOnly.TryParseExact(text, "yyyy-MM-dd", out var d) ? d : null;
        if (WeeklyReview.Due(DateTimeOffset.Now, last) is not { } monday) return;
        reviewed[account.Puuid] = monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        _preferences.Set(WeeklyKey, reviewed);
        // A newly connected account's games are the starting point, not news (Insights still shows the week).
        if (last is null) return;
        if (WeeklyReview.For(history, account.Puuid, monday, LpByMatch()) is not { } review) return;
        var names = _game?.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Name) ?? [];
        Notify(NotificationKind.Weekly, L.F("Your week: {0}", InsightsViewModel.WeekName(monday)),
            InsightsViewModel.Summary(review, k => names.GetValueOrDefault(k)), WeekPrefix + reviewed[account.Puuid]);
    }

    [RelayCommand]
    private async Task RemoveRiotAsync()
    {
        if (RiotAccount is not { } account) return;
        var remove = await ConfirmAsync(L.T("Remove your Riot account?"),
            L.F("Your stats from {0}'s games disappear from the app, and the games and LP history saved on this device are deleted. You can connect again any time.", account.RiotId),
            L.T("Remove"));
        if (!remove) return;
        _riotRefresh?.Cancel();
        _riotTimer?.Stop();
        _preferences.Set<RiotAccount?>(RiotAccountKey, null);
        _preferences.Set(RankHistoryKey, _preferences.Get(RankHistoryKey, new List<RankSnapshot>()).Where(s => s.Puuid != account.Puuid).ToList());
        var summarized = _preferences.Get(SummarizedKey, new Dictionary<string, long>());
        if (summarized.Remove(account.Puuid)) _preferences.Set(SummarizedKey, summarized);
        var weekly = _preferences.Get(WeeklyKey, new Dictionary<string, string>());
        if (weekly.Remove(account.Puuid)) _preferences.Set(WeeklyKey, weekly);
        ForgetGoals(account.Puuid);
        RiotAccount = null;
        RiotHistory = RiotHistory.Empty;
        ClearPlayerStats();
        ClearLaneReports();
        IsRiotBusy = false;
        try
        {
            await _riot.ClearAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Couldn't delete the saved Riot games");
        }
    }
}

/// <summary>A region in Settings' picker (its name translated).</summary>
public sealed record RiotRegionChoice(RiotRegion Region)
{
    public override string ToString() => L.T(Region.Name);
}
