using RosterControl.Core;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The live dashboard (a Stream overlays type): a full-screen page for another screen, with pages of charts that take
/// turns. The app sends it every game it has (newest first, up to <see cref="DashboardGames"/>) as compact rows, the
/// ranks, the LP history and the goals; the page adds them up for each page's queue and period.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The most games a dashboard is sent (newest first): enough for 30 days of a lot of play, and a light page.</summary>
    internal const int DashboardGames = 600;

    private (RiotHistory History, int Snapshots, int Lanes, string Culture, DashboardFacts Facts)? _dashboardFacts;

    /// <summary>What a dashboard's page gets: its settings, the labels in the app's language, and the figures.</summary>
    internal Dictionary<string, object?> DashboardState(DashboardOverlay settings)
    {
        var state = new Dictionary<string, object?>
        {
            ["kind"] = OverlayTypes.Dashboard,
            ["settings"] = new DashboardSettingsData(settings.Items ?? [], settings.PageSeconds, settings.AllowChanges),
            ["culture"] = L.Culture.Name,
            ["text"] = DashboardText(),
        };
        if (RiotAccount is not { } account)
        {
            state["message"] = L.T("Link a Riot account in Roster Control to show this overlay.");
            return state;
        }
        var facts = DashboardFactsFor(account);
        state["player"] = account.GameName;
        state["ranks"] = facts.Ranks;
        state["games"] = facts.Games;
        state["lp"] = facts.Lp;
        state["ladder"] = facts.Ladder;
        state["goals"] = GoalViewModels().Select(g => new DashboardGoalData(g.Goal.Id, g.Title, g.ProgressText, Math.Clamp(g.Fraction, 0, 1), g.PercentText,
            g.Reached ? "good" : g.Goal.Kind == GoalKind.Habit ? "bad" : "gold")).ToList();
        state["updated"] = RiotHistory.CheckedAt;
        return state;
    }

    /// <summary>The games, ranks and LP history, worked out again only when they change (the page is sent often: every game, every rank check).</summary>
    private DashboardFacts DashboardFactsFor(RiotAccount account)
    {
        var history = RiotHistory;
        var snapshots = RankSnapshots;
        var lanes = LaneReports.Count;
        if (_dashboardFacts is { } cached && ReferenceEquals(cached.History, history) && cached.Snapshots == snapshots.Count && cached.Lanes == lanes
            && cached.Culture == L.Culture.Name)
            return cached.Facts;
        var facts = BuildDashboardFacts(account, history, snapshots);
        _dashboardFacts = (history, snapshots.Count, lanes, L.Culture.Name, facts);
        return facts;
    }

    private DashboardFacts BuildDashboardFacts(RiotAccount account, RiotHistory history, IReadOnlyList<RankSnapshot> snapshots)
    {
        var champions = _game?.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First()) ?? [];
        var version = _game?.Version ?? "";
        string? Icon(int key) => champions.TryGetValue(key, out var c) && version.Length > 0 ? AssetUrls.ChampionSquare(version, c.ImageFile) : null;
        string Name(int key) => champions.TryGetValue(key, out var c) ? c.Name : "";
        var lp = LpByMatch();
        var lanes = LaneReports.GroupBy(r => r.Match.Id).ToDictionary(g => g.Key, g => g.First());

        var games = new List<DashboardGameData>();
        foreach (var match in history.Matches.Where(m => !m.Remake).OrderByDescending(m => m.Start).Take(DashboardGames))
        {
            if (match.Player(account.Puuid) is not { } me) continue;
            var team = match.Players.Where(p => p.Team == me.Team).Sum(p => p.Damage);
            int? gold15 = null, cs10 = null;
            string? opponent = null, opponentIcon = null;
            if (lanes.TryGetValue(match.Id, out var lane) && lane.HasOpponent)
            {
                gold15 = lane.At(15)?.GoldLead;
                cs10 = lane.At(10)?.CsLead;
                if (lane.Opponent < match.Players.Count)
                {
                    var key = match.Players[lane.Opponent].Champion;
                    opponent = Name(key);
                    opponentIcon = Icon(key);
                }
            }
            var change = lp.TryGetValue(match.Id, out var g) ? g : null;
            games.Add(new DashboardGameData(
                match.Id, match.Start + match.Duration * 1000L, DashboardQueues.Of(match.Queue), me.Win,
                Name(me.Champion), Icon(me.Champion), me.Kills, me.Deaths, me.Assists, me.Cs, match.Duration,
                me.Role is { } role ? PositionInfo.All.ToList().IndexOf(role) : -1,
                change?.Change, change?.Estimated == true,
                gold15, cs10, team > 0 ? Math.Round((double)me.Damage / team, 3) : null, opponent, opponentIcon));
        }

        var ranks = history.Ranks.Where(r => r.Queue is "RANKED_SOLO_5x5" or "RANKED_FLEX_SR" && r.Tier.Length > 0)
            .Select(r => new DashboardRankData(r.Queue == "RANKED_SOLO_5x5" ? DashboardQueues.Solo : DashboardQueues.Flex,
                RankName(r.Tier, r.Division), L.F("{0} LP", r.Lp), $"emblem/{r.Tier.ToLowerInvariant()}.png", r.Wins, r.Losses,
                RankLadder.Value(r.Tier, r.Division, r.Lp)))
            .ToList();

        // LP over time: each rank check where it changed, as a place on the ladder (the chart's lines are the divisions).
        var lpHistory = new Dictionary<string, List<DashboardLpPoint>>();
        foreach (var queue in new[] { "RANKED_SOLO_5x5", "RANKED_FLEX_SR" })
        {
            var points = new List<DashboardLpPoint>();
            foreach (var s in snapshots.Where(s => s.Queue == queue && s.Tier.Length > 0).OrderBy(s => s.At))
            {
                var value = RankLadder.Value(s.Tier, s.Division, s.Lp);
                if (points.Count > 0 && points[^1].V == value) continue;
                points.Add(new DashboardLpPoint(s.At.ToUnixTimeMilliseconds(), value, RankText(s.Tier, s.Division, s.Lp)));
            }
            lpHistory[queue == "RANKED_SOLO_5x5" ? DashboardQueues.Solo : DashboardQueues.Flex] = points;
        }
        var ladder = RankLadder.Steps().Select(s => new DashboardStep(s.Value, s.Tier == "MASTER" ? TierName("MASTER") : RankName(s.Tier, s.Division))).ToList();
        return new DashboardFacts(games, ranks, lpHistory, ladder);
    }

    /// <summary>The page's words, in the app's language (the page itself has none).</summary>
    private static Dictionary<string, string> DashboardText() => new()
    {
        ["session"] = L.T("Today"),
        ["form"] = L.T("Form"),
        ["champions"] = L.T("Champions"),
        ["lane"] = L.T("Lane"),
        ["rank"] = L.T("Rank"),
        ["goals"] = L.T("Goals"),
        ["q.all"] = L.T("All queues"),
        ["q.solo"] = L.T("Solo/Duo"),
        ["q.flex"] = L.T("Flex"),
        ["q.normal"] = L.T("Normal draft"),
        ["q.aram"] = L.T("ARAM"),
        ["q.other"] = L.T("Other"),
        ["p.today"] = L.T("Today"),
        ["p.7d"] = L.T("7 days"),
        ["p.30d"] = L.T("30 days"),
        ["p.all"] = L.T("All games"),
        ["record"] = L.T("{0}W {1}L"),
        ["games"] = L.T("Games"),
        ["winRate"] = L.T("Win rate"),
        ["kda"] = L.T("KDA"),
        ["csMin"] = L.T("CS/min"),
        ["lp"] = L.T("LP"),
        ["lpUnit"] = L.T("{0} LP"),
        ["played"] = L.T("Time played"),
        ["lastPlayed"] = L.T("Last played {0}"),
        ["noGamesToday"] = L.T("No games yet today: here's your last day of games."),
        ["noGames"] = L.T("No games in this queue and period."),
        ["lastN"] = L.T("Last {0} games"),
        ["rolling"] = L.T("Win rate over the last 10 games at each game"),
        ["perDay"] = L.T("Games each day"),
        ["wins"] = L.T("Wins"),
        ["losses"] = L.T("Losses"),
        ["roles"] = L.T("Roles"),
        ["byRole"] = L.T("Win rate by role"),
        ["gold15"] = L.T("Gold lead at 15"),
        ["vs"] = L.T("vs {0}"),
        ["other"] = L.T("Other"),
        ["share"] = L.T("Share of games"),
        ["goldAt15"] = L.T("{0} gold at 15"),
        ["cs10"] = L.T("CS lead at 10"),
        ["ahead15"] = L.T("Ahead at 15"),
        ["dmgShare"] = L.T("Damage share"),
        ["goldEach"] = L.T("Gold lead at 15 over your lane opponent, each game"),
        ["opponents"] = L.T("Lane opponents"),
        ["noLane"] = L.T("No lane figures yet: they come from game timelines, which the app fetches in the background."),
        ["lpOver"] = L.T("LP over time"),
        ["lpDay"] = L.T("LP each day"),
        ["lpGame"] = L.T("LP each game"),
        ["season"] = L.T("Season"),
        ["unranked"] = L.T("Unranked"),
        ["noLp"] = L.T("No rank checks in this period yet."),
        ["lpNote"] = L.T("* Estimated: the app's rank checks spanned several games."),
        ["lpChecks"] = L.T("From the app's rank checks: games played while it wasn't running show up together."),
        ["allNote"] = L.T("All games: every game the app has."),
        ["fewGames"] = L.T("Faded: fewer than five games."),
        ["paused"] = L.T("Paused"),
        ["updated"] = L.T("Updated {0}"),
        ["offline"] = L.T("Lost the connection to Roster Control. Trying again…"),
        ["removed"] = L.T("This dashboard was removed in Roster Control."),
        ["noPages"] = L.T("This dashboard has no pages: add some in Roster Control."),
        ["top"] = PositionInfo.All[0].DisplayName(),
        ["jungle"] = PositionInfo.All[1].DisplayName(),
        ["middle"] = PositionInfo.All[2].DisplayName(),
        ["bottom"] = PositionInfo.All[3].DisplayName(),
        ["support"] = PositionInfo.All[4].DisplayName(),
    };

    private sealed record DashboardFacts(IReadOnlyList<DashboardGameData> Games, IReadOnlyList<DashboardRankData> Ranks,
        IReadOnlyDictionary<string, List<DashboardLpPoint>> Lp, IReadOnlyList<DashboardStep> Ladder);
}

public sealed record DashboardSettingsData(IReadOnlyList<DashboardPage> Pages, int Seconds, bool AllowChanges);

/// <summary>
/// One game, kept short (the page gets hundreds): id, end time (ms), queue (<see cref="DashboardQueues"/>), win, champion
/// name and icon, K/D/A, CS, length (s), role (index in the role order, -1 none), LP change and whether it's estimated,
/// gold lead at 15 and CS lead at 10 over the lane opponent (from the timeline), damage share, and the lane opponent.
/// </summary>
public sealed record DashboardGameData(string Id, long T, string Q, bool W, string C, string? I, int K, int D, int A, int Cs, int M, int R,
    int? Lp, bool E, int? G15, int? C10, double? Ds, string? O, string? Oi);

public sealed record DashboardRankData(string Queue, string Rank, string Lp, string Emblem, int Wins, int Losses, int Value);

public sealed record DashboardLpPoint(long T, int V, string Text);

public sealed record DashboardStep(int V, string Label);

public sealed record DashboardGoalData(string Id, string Title, string Progress, double Fraction, string Percent, string Tone);
