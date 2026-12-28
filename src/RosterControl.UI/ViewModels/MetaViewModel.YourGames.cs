using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Meta tab's "Your games": the player's win rate, CS a minute or KDA on this champion over their games, against their
/// average on every champion (Summoner's Rift; ARAM when they've only played it there), and their record with the range
/// their win rate is likely in.
/// </summary>
public sealed partial class MetaViewModel
{
    private StatTrendViewModel? _yourGames;

    public StatTrendViewModel YourGames => _yourGames ??= new StatTrendViewModel(shell, "champion.trend.stat", [TrendStat.WinRate, TrendStat.CsPerMinute, TrendStat.Kda]);

    [ObservableProperty]
    private bool _hasYourGames;

    [ObservableProperty]
    private string _yourGamesTitle = "";

    [ObservableProperty] private string _yourRecordText = "";
    [ObservableProperty] private string _yourRangeText = "";
    [ObservableProperty] private double _yourWinRate = double.NaN;
    [ObservableProperty] private double _yourRangeLow = double.NaN;
    [ObservableProperty] private double _yourRangeHigh = double.NaN;

    /// <summary>Called when the champion page opens and when the player's games change.</summary>
    public void UpdateYourGames()
    {
        if (shell.PlayerStats?.History is not { Account.Puuid: { } puuid } history)
        {
            HasYourGames = false;
            return;
        }
        var all = history.Matches.Where(m => !m.Remake).Select(m => (Match: m, Me: m.Player(puuid))).Where(g => g.Me is not null)
            .Select(g => (g.Match, Me: g.Me!)).ToList();
        var mode = all.Any(g => g.Me.Champion == champion.Key && RiotQueues.ModeOf(g.Match.Queue) == RiotGameMode.Rift) ? RiotGameMode.Rift : RiotGameMode.Aram;
        var scope = all.Where(g => RiotQueues.ModeOf(g.Match.Queue) == mode).ToList();
        var mine = scope.Where(g => g.Me.Champion == champion.Key).ToList();
        HasYourGames = mine.Count > 0;
        if (!HasYourGames) return;
        YourGamesTitle = mode == RiotGameMode.Rift
            ? L.F("YOUR GAMES ON {0}", champion.Name.ToUpper(L.Culture))
            : L.F("YOUR ARAM GAMES ON {0}", champion.Name.ToUpper(L.Culture));
        // Your record and the range your win rate is likely in (90%): wide with few games.
        var wins = mine.Count(g => g.Me.Win);
        var (low, high) = ChampionRanges.Wilson(wins, mine.Count);
        YourWinRate = (double)wins / mine.Count;
        YourRangeLow = low;
        YourRangeHigh = high;
        YourRecordText = L.F("Your record: {0} · {1}", PlayerStatsFormat.Record(wins, mine.Count - wins), PlayerStatsFormat.Percent(YourWinRate));
        YourRangeText = mine.Count < 2 ? L.T("One game: too few for a range.")
            : low > 0.5 ? L.F("Likely {0} to {1} over many more games: clearly above 50%.", PlayerStatsFormat.Percent(low), PlayerStatsFormat.Percent(high))
            : high < 0.5 ? L.F("Likely {0} to {1} over many more games: clearly below 50%.", PlayerStatsFormat.Percent(low), PlayerStatsFormat.Percent(high))
            : L.F("Likely {0} to {1} over many more games: too few games to say it's above or below 50%.", PlayerStatsFormat.Percent(low), PlayerStatsFormat.Percent(high));
        var names = shell.Game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Name);
        YourGames.Update(mine, scope, k => names.GetValueOrDefault(k) ?? "?", champion.Name);
    }
}
