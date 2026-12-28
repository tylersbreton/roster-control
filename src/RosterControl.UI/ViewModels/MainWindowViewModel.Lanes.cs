using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The lane report over the player's games (Insights → Early game) and the ARAM report (Insights → ARAM): each Summoner's
/// Rift and ARAM game's timeline, read from the device, and the ones not there yet fetched in the background after a
/// refresh, newest first, one at a time and spaced out (each is fetched from Riot once for everyone, then kept by the
/// server and on the device).
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The wait between two timelines fetched in the background: well inside Riot's rate limit.</summary>
    internal static TimeSpan TimelineSpacing { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Off in the UI tests, which turn it on where they check it.</summary>
    internal static bool FetchTimelinesInBackground { get; set; } = true;

    private readonly Dictionary<string, LaneReport> _laneReports = [];
    private readonly Dictionary<string, AramReport> _aramReports = [];
    private readonly HashSet<string> _noTimeline = [];
    private string? _lanePuuid;
    private CancellationTokenSource? _timelineFetch;

    /// <summary>A report for each game (of the account) whose timeline is on the device.</summary>
    public IReadOnlyCollection<LaneReport> LaneReports => _laneReports.Values;

    /// <summary>An ARAM report for each ARAM game (of the account) whose timeline is on the device, by game.</summary>
    public IReadOnlyDictionary<string, AramReport> AramReports => _aramReports;

    /// <summary>Games whose timeline is still to be fetched (0 when all are in, or nothing is being fetched).</summary>
    public int TimelinesPending { get; private set; }

    /// <summary>Raised when <see cref="LaneReports"/>, <see cref="AramReports"/> or <see cref="TimelinesPending"/> change.</summary>
    public event EventHandler? LaneReportsChanged;

    /// <summary>
    /// The timeline version a game needs: 6 (Riot's gold for kills, shutdowns and objectives, for where your gold comes from;
    /// 5 added turret plates and gold on hand) for every Summoner's Rift game with roles, 3 (positions, wards, kills' places
    /// for the death map) for the rest. Older ones on the device are fetched again (the server trims them again from what
    /// it kept, without asking Riot).
    /// </summary>
    internal static int WantedTimelineVersion(RiotMatch match, string? puuid) =>
        puuid is null || !HasLanes(match) || match.Player(puuid)?.Role is null ? 3 : 6;

    /// <summary>Summoner's Rift games with roles: the ones a lane report means something for.</summary>
    internal static bool HasLanes(RiotMatch match) => !match.Remake && match.Map == 11 && match.Players.Any(p => p.Role is not null);

    /// <summary>The games a timeline is fetched in the background for: Summoner's Rift with roles, and ARAM.</summary>
    internal static bool WantsTimeline(RiotMatch match) => HasLanes(match) || AramReport.IsAram(match);

    private static LaneReport? Report(GameDataSnapshot? data, RiotMatch match, RiotTimeline timeline, string puuid)
    {
        var me = -1;
        for (var i = 0; i < match.Players.Count; i++)
            if (match.Players[i].Puuid == puuid) { me = i; break; }
        return me < 0 ? null : new LaneReport(match, timeline, me, LaneReport.OpponentOf(match, me), IsLegendary(data), ItemLookup(data));
    }

    /// <summary>Whether an item (by id) is a finished legendary item, from the game data; null without it.</summary>
    internal static Func<int, bool>? IsLegendary(GameDataSnapshot? data) => data is null ? null
        : id => data.Item(id.ToString(System.Globalization.CultureInfo.InvariantCulture))?.Tier == ItemTier.Legendary;

    /// <summary>An item by id, from the game data (its price and parts); null without it.</summary>
    internal static Func<int, ItemInfo?>? ItemLookup(GameDataSnapshot? data) => data is null ? null
        : id => data.Item(id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Whether a game's report (lane or ARAM) is in, from a new enough timeline.</summary>
    private bool HasReport(RiotMatch game, string puuid) => HasLanes(game)
        ? _laneReports.TryGetValue(game.Id, out var had) && had.TimelineVersion >= WantedTimelineVersion(game, puuid)
        : _aramReports.TryGetValue(game.Id, out var aram) && aram.TimelineVersion >= WantedTimelineVersion(game, puuid);

    /// <summary>The game's report from its timeline: a lane report, or (with the game data) an ARAM report. False if neither.</summary>
    private bool AddReport(GameDataSnapshot? data, RiotMatch game, RiotTimeline timeline, string puuid)
    {
        if (HasLanes(game))
        {
            if (_laneReports.TryGetValue(game.Id, out var had) && had.TimelineVersion >= timeline.V) return false;
            if (Report(data, game, timeline, puuid) is not { } report) return false;
            _laneReports[game.Id] = report;
            return true;
        }
        if (data is null || !AramReport.IsAram(game) || AramReport.For(data, game, puuid, timeline) is not { } aram) return false;
        if (_aramReports.TryGetValue(game.Id, out var hadAram) && hadAram.TimelineVersion >= timeline.V) return false;
        _aramReports[game.Id] = aram;
        return true;
    }

    /// <summary>A timeline fetched for an opened game counts for the lane or ARAM report too.</summary>
    private void AddLaneReport(RiotMatch match, RiotTimeline timeline)
    {
        if (RiotAccount is not { } account || _lanePuuid != account.Puuid) return;
        if (AddReport(_game, match, timeline, account.Puuid)) LaneReportsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClearLaneReports()
    {
        _timelineFetch?.Cancel();
        _laneReports.Clear();
        _aramReports.Clear();
        _noTimeline.Clear();
        _lanePuuid = null;
        TimelinesPending = 0;
        LaneReportsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>After a refresh: reports from the timelines on the device, then the missing ones fetched in the background.</summary>
    private void UpdateLaneReports(RiotAccount account, RiotHistory history)
    {
        if (_lanePuuid != account.Puuid) ClearLaneReports();
        _lanePuuid = account.Puuid;
        _timelineFetch?.Cancel();
        var cts = _timelineFetch = new CancellationTokenSource();
        _ = UpdateLaneReportsAsync(account, history.Matches.Where(WantsTimeline).ToList(), cts);
    }

    private async Task UpdateLaneReportsAsync(RiotAccount account, IReadOnlyList<RiotMatch> games, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            // The ones on the device (files: off the UI thread).
            var data = _game;
            var wanted = games.Where(g => !_noTimeline.Contains(g.Id) && !HasReport(g, account.Puuid)).ToList();
            var (saved, savedAram, missing) = await Task.Run(() =>
            {
                var found = new List<LaneReport>();
                var foundAram = new List<AramReport>();
                var rest = new List<RiotMatch>();
                var older = new List<RiotMatch>();
                foreach (var game in wanted)
                {
                    if (_riot.GetSavedTimeline(game.Id) is { } timeline)
                    {
                        if (!HasLanes(game))
                        {
                            if (data is not null && AramReport.For(data, game, account.Puuid, timeline) is { } a) foundAram.Add(a);
                        }
                        else if (Report(data, game, timeline, account.Puuid) is { } r) found.Add(r);
                        // Saved before the support report's version: fetched again after the missing ones.
                        if (timeline.V < WantedTimelineVersion(game, account.Puuid)) older.Add(game);
                    }
                    else rest.Add(game);
                }
                return (found, foundAram, rest.Concat(older).ToList());
            }, ct);
            if (ct.IsCancellationRequested) return;
            foreach (var report in saved) _laneReports[report.Match.Id] = report;
            foreach (var report in savedAram) _aramReports[report.Match.Id] = report;
            TimelinesPending = FetchTimelinesInBackground ? missing.Count : 0;
            LaneReportsChanged?.Invoke(this, EventArgs.Empty);
            if (!FetchTimelinesInBackground) return;

            // The rest from the server, newest first.
            var added = 0;
            foreach (var game in missing)
            {
                if (ct.IsCancellationRequested || RiotAccount?.Puuid != account.Puuid) return;
                try
                {
                    var timeline = await _riot.GetTimelineAsync(game.Platform.Length > 0 ? game.Platform : account.Platform, game.Id, ct,
                        WantedTimelineVersion(game, account.Puuid));
                    if (ct.IsCancellationRequested) return;
                    AddReport(data, game, timeline, account.Puuid);
                }
                catch (RiotException ex) when (ex.NotFound)
                {
                    _noTimeline.Add(game.Id);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Riot busy, the key expired, offline: the next refresh carries on.
                    _logger.LogInformation("Riot: background timelines paused ({Error})", ex.Message);
                    break;
                }
                TimelinesPending--;
                // Insights redraws every few games, not on each one.
                if (++added % 5 == 0 || TimelinesPending == 0) LaneReportsChanged?.Invoke(this, EventArgs.Empty);
                if (TimelinesPending > 0 && TimelineSpacing > TimeSpan.Zero) await Task.Delay(TimelineSpacing, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        if (_timelineFetch == cts && TimelinesPending != 0)
        {
            TimelinesPending = 0;
            LaneReportsChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
