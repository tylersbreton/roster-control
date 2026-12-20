using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Your games against the opponent from your match history (with a Riot account): your record in lane and in any game
/// with them on the enemy team (only on your champion when one is picked), and the latest of those games.
/// </summary>
public sealed partial class MatchupOverviewViewModel
{
    private const int RecentCount = 5;
    private object? _historyFrom;
    private (string?, string?) _historyFor;

    /// <summary>With a Riot account and an opponent picked.</summary>
    [ObservableProperty] private bool _showHistory;

    [ObservableProperty] private string _historyTitle = "";
    [ObservableProperty] private IReadOnlyList<VersusRow> _historyRows = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentGames))]
    private IReadOnlyList<VersusGameRow> _recentGames = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHistoryNote))]
    private string _historyNote = "";

    public bool HasRecentGames => RecentGames.Count > 0;
    public bool HasHistoryNote => HistoryNote.Length > 0;

    partial void OnUpdated() => RefreshHistory();

    /// <summary>Works the games out again if the match history or the champions changed since the last time.</summary>
    public void RefreshHistory()
    {
        var stats = _shell.PlayerStats;
        var key = (Mine?.Id, Theirs?.Id);
        if (ReferenceEquals(stats, _historyFrom) && key == _historyFor) return;
        _historyFrom = stats;
        _historyFor = key;
        if (stats?.History is not { Account: not null } history || Theirs is not { } theirs)
        {
            ShowHistory = false;
            HistoryRows = [];
            RecentGames = [];
            HistoryNote = "";
            return;
        }
        var mine = Mine;
        var found = VersusGames.Find(history, theirs.Key, mine?.Key, RecentCount);
        HistoryTitle = L.F("YOUR GAMES AGAINST {0}", theirs.Name.ToUpper(L.Culture));
        HistoryRows = found.All.Games == 0 ? [] :
        [
            VersusRow.Of(mine is null ? L.T("In lane") : L.F("As {0}, in lane", mine.Name), found.Lane),
            VersusRow.Of(mine is null ? L.T("Every game against them") : L.F("As {0}, every game", mine.Name), found.All),
        ];
        var byKey = Game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        RecentGames = found.Recent.Select(g => new VersusGameRow(this, g, byKey.GetValueOrDefault(g.Me.Champion), Game.Version)).ToList();
        if (found.All.Games > 0) HistoryNote = "";
        else if (mine is not null && VersusGames.Find(history, theirs.Key, null, 0).All is { Games: > 0 } any)
            HistoryNote = L.F("No games as {0} against {1} yet. With your other champions: {2}.", mine.Name, theirs.Name, PlayerStatsFormat.Record(any.Wins, any.Losses));
        else HistoryNote = L.F("No games against {0} in your match history yet.", theirs.Name);
        ShowHistory = true;
    }

    /// <summary>Opens a game in Match history.</summary>
    internal void OpenGame(string matchId)
    {
        if (_shell is MainWindowViewModel main) _ = main.OpenGameAsync(matchId);
    }
}

/// <summary>Your record in lane or in every game against them.</summary>
public sealed record VersusRow(string Label, string GamesText, string RecordText, string WinRateText, IBrush WinRateBrush, string KdaText, bool HasGames)
{
    public static VersusRow Of(string label, VersusRecord r) => new(label, L.P("{0} game", "{0} games", r.Games),
        r.Games > 0 ? PlayerStatsFormat.Record(r.Wins, r.Losses) : "—", PlayerStatsFormat.Percent(r.WinRate), PlayerStatsFormat.Brush(r.WinRate),
        r.Games > 0 ? L.F("{0} KDA", r.Kda.ToString("0.0", L.Culture)) : "", r.Games > 0);
}

/// <summary>One of your recent games against them: your champion, the result, your KDA, when and which queue.</summary>
public sealed partial class VersusGameRow(MatchupOverviewViewModel owner, VersusGame game, ChampionInfo? champion, string version)
{
    public string MatchId => game.Match.Id;
    public string? IconUrl { get; } = champion is null ? null : AssetUrls.ChampionSquare(version, champion.ImageFile);
    public string ChampionName { get; } = champion?.Name ?? "";
    public string ResultText { get; } = game.Me.Win ? L.T("Victory") : L.T("Defeat");
    public IBrush ResultBrush { get; } = Palette.Hex(game.Me.Win ? Palette.Good : Palette.Bad);
    public string KdaText { get; } = $"{game.Me.Kills}/{game.Me.Deaths}/{game.Me.Assists}";

    public string DetailText { get; } = string.Join(" · ", new[]
    {
        game.Match.StartedAt.ToLocalTime().ToString("m", L.Culture),
        GameCardImage.QueueText(game.Match.Queue),
        game.InLane ? L.T("In lane") : "",
    }.Where(s => s.Length > 0));

    [RelayCommand]
    private void Open() => owner.OpenGame(MatchId);
}
