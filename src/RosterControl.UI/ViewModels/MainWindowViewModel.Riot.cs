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
    private IRiotService _riot = null!;
    private CancellationTokenSource? _riotRefresh;
    private DispatcherTimer? _riotTimer;

    /// <summary>The connected account; null when none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRiotAccount), nameof(RiotAccountText))]
    private RiotAccount? _riotAccount;

    /// <summary>The account's games as last read; pages show <see cref="PlayerStats"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RiotRankText), nameof(RiotGamesText), nameof(RiotError))]
    private RiotHistory _riotHistory = RiotHistory.Empty;

    /// <summary>The player's own records by champion; null without an account (pages then show nothing of it).</summary>
    [ObservableProperty]
    private PlayerStatsIndex? _playerStats;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RiotGamesText), nameof(RiotError))]
    [NotifyCanExecuteChangedFor(nameof(RefreshRiotCommand), nameof(ConnectRiotCommand))]
    private bool _isRiotBusy;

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

    private static string RankText(RiotRank r)
    {
        var tier = r.Tier switch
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
        // Master and above have no division.
        var apex = r.Tier is "MASTER" or "GRANDMASTER" or "CHALLENGER";
        return apex ? L.F("{0}, {1} LP", tier, r.Lp) : L.F("{0} {1}, {2} LP", tier, r.Division, r.Lp);
    }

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
        IsRiotBusy = true;
        try
        {
            var progress = new Progress<RiotHistory>(h => { if (!cts.IsCancellationRequested) ShowRiotHistory(h); });
            var history = await _riot.GetHistoryAsync(account, force, progress, cts.Token);
            if (!cts.IsCancellationRequested && RiotAccount == account) ShowRiotHistory(history);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Couldn't read the saved Riot games");
        }
        finally
        {
            if (_riotRefresh == cts) IsRiotBusy = false;
        }
    }

    private void ShowRiotHistory(RiotHistory history)
    {
        if (_game is not { } game) return;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Id);
        RiotHistory = history;
        PlayerStats = history.Account is null ? null : new PlayerStatsIndex(history, key => byKey.GetValueOrDefault(key));
        OnPropertyChanged(nameof(RiotGamesText));
    }

    [RelayCommand]
    private async Task RemoveRiotAsync()
    {
        if (RiotAccount is not { } account) return;
        var remove = await ConfirmAsync(L.T("Remove your Riot account?"),
            L.F("Your stats from {0}'s games disappear from the app and the games saved on this device are deleted. You can connect again any time.", account.RiotId),
            L.T("Remove"));
        if (!remove) return;
        _riotRefresh?.Cancel();
        _riotTimer?.Stop();
        _preferences.Set<RiotAccount?>(RiotAccountKey, null);
        RiotAccount = null;
        RiotHistory = RiotHistory.Empty;
        PlayerStats = null;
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
