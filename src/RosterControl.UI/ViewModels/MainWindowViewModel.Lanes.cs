using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The lane report over the player's games (Insights → Early game): each Summoner's Rift game's timeline, read from the
/// device, and the ones not there yet fetched in the background after a refresh, newest first, one at a time and spaced
/// out (each is fetched from Riot once for everyone, then kept by the server and on the device).
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The wait between two timelines fetched in the background: well inside Riot's rate limit.</summary>
    internal static TimeSpan TimelineSpacing { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Off in the UI tests, which turn it on where they check it.</summary>
    internal static bool FetchTimelinesInBackground { get; set; } = true;

    private readonly Dictionary<string, LaneReport> _laneReports = [];
    private readonly HashSet<string> _noTimeline = [];
    private string? _lanePuuid;
    private CancellationTokenSource? _timelineFetch;

    /// <summary>A report for each game (of the account) whose timeline is on the device.</summary>
    public IReadOnlyCollection<LaneReport> LaneReports => _laneReports.Values;

    /// <summary>Games whose timeline is still to be fetched (0 when all are in, or nothing is being fetched).</summary>
    public int TimelinesPending { get; private set; }

    /// <summary>Raised when <see cref="LaneReports"/> or <see cref="TimelinesPending"/> change.</summary>
    public event EventHandler? LaneReportsChanged;

    /// <summary>
    /// The timeline version a game needs: 3 (positions, wards, the support quest) for the bottom lane (the support
    /// report), any for the rest. Older ones on the device are fetched again (the server trims them again, no Riot call).
    /// </summary>
    internal static int WantedTimelineVersion(RiotMatch match, string? puuid) =>
        puuid is not null && HasLanes(match) && match.Player(puuid)?.Role is Core.Model.Position.Support or Core.Model.Position.Bottom ? 3 : 0;

    /// <summary>Summoner's Rift games with roles: the ones a lane report means something for.</summary>
    internal static bool HasLanes(RiotMatch match) => !match.Remake && match.Map == 11 && match.Players.Any(p => p.Role is not null);

    private static LaneReport? Report(RiotMatch match, RiotTimeline timeline, string puuid)
    {
        var me = -1;
        for (var i = 0; i < match.Players.Count; i++)
            if (match.Players[i].Puuid == puuid) { me = i; break; }
        return me < 0 ? null : new LaneReport(match, timeline, me, LaneReport.OpponentOf(match, me));
    }

    /// <summary>A timeline fetched for an opened game counts for the lane report too.</summary>
    private void AddLaneReport(RiotMatch match, RiotTimeline timeline)
    {
        if (RiotAccount is not { } account || _lanePuuid != account.Puuid || !HasLanes(match)) return;
        if (_laneReports.TryGetValue(match.Id, out var had) && had.TimelineVersion >= timeline.V) return;
        if (Report(match, timeline, account.Puuid) is not { } report) return;
        _laneReports[match.Id] = report;
        LaneReportsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClearLaneReports()
    {
        _timelineFetch?.Cancel();
        _laneReports.Clear();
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
        _ = UpdateLaneReportsAsync(account, history.Matches.Where(HasLanes).ToList(), cts);
    }

    private async Task UpdateLaneReportsAsync(RiotAccount account, IReadOnlyList<RiotMatch> games, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            // The ones on the device (files: off the UI thread).
            var wanted = games.Where(g => !_noTimeline.Contains(g.Id)
                && (!_laneReports.TryGetValue(g.Id, out var had) || had.TimelineVersion < WantedTimelineVersion(g, account.Puuid))).ToList();
            var (saved, missing) = await Task.Run(() =>
            {
                var found = new List<LaneReport>();
                var rest = new List<RiotMatch>();
                var older = new List<RiotMatch>();
                foreach (var game in wanted)
                {
                    if (_riot.GetSavedTimeline(game.Id) is { } timeline)
                    {
                        if (Report(game, timeline, account.Puuid) is { } r) found.Add(r);
                        // Saved before the support report's version: fetched again after the missing ones.
                        if (timeline.V < WantedTimelineVersion(game, account.Puuid)) older.Add(game);
                    }
                    else rest.Add(game);
                }
                return (found, rest.Concat(older).ToList());
            }, ct);
            if (ct.IsCancellationRequested) return;
            foreach (var report in saved) _laneReports[report.Match.Id] = report;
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
                    if (Report(game, timeline, account.Puuid) is { } report) _laneReports[game.Id] = report;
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
