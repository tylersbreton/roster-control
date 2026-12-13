using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Meta tab's "Your games": the player's win rate, CS a minute or KDA on this champion over their games, against their
/// average on every champion (Summoner's Rift; ARAM when they've only played it there).
/// </summary>
public sealed partial class MetaViewModel
{
    private StatTrendViewModel? _yourGames;

    public StatTrendViewModel YourGames => _yourGames ??= new StatTrendViewModel(shell, "champion.trend.stat", [TrendStat.WinRate, TrendStat.CsPerMinute, TrendStat.Kda]);

    [ObservableProperty]
    private bool _hasYourGames;

    [ObservableProperty]
    private string _yourGamesTitle = "";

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
        var names = shell.Game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Name);
        YourGames.Update(mine, scope, k => names.GetValueOrDefault(k) ?? "?", champion.Name);
    }
}
