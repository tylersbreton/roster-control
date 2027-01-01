using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Counter plan with a Riot account (riot-match-history): your record in lane with each answer against the enemy,
/// and the champions you've beaten them with in that role, as suggestions.
/// </summary>
public sealed partial class CounterPlanViewModel : IPlayerStatsPage
{
    private object? _historyFrom;

    /// <summary>New games came in while the page is shown.</summary>
    public void OnPlayerStatsChanged() => RefreshHistory();
    private readonly Dictionary<(Position, string), List<VersusGame>> _laneGames = [];

    /// <summary>A Riot account with games: your own record shows.</summary>
    public bool HasHistory => _shell.PlayerStats?.History is { Account: not null };

    partial void RefreshHistory()
    {
        var stats = _shell.PlayerStats;
        if (ReferenceEquals(stats, _historyFrom)) return;
        _historyFrom = stats;
        _laneGames.Clear();
        OnPropertyChanged(nameof(HasHistory));
        foreach (var row in _all) row.Refresh();
    }

    /// <summary>Your games with <paramref name="enemy"/> as your lane opponent in the role (Summoner's Rift), newest first.</summary>
    internal IReadOnlyList<VersusGame> LaneGames(ChampionInfo enemy)
    {
        if (_shell.PlayerStats?.History is not { Account: not null } history) return [];
        if (_laneGames.TryGetValue((Role, enemy.Id), out var found)) return found;
        found = [.. VersusGames.Find(history, enemy.Key, null, int.MaxValue).Recent.Where(g => g.InLane && g.Me.Role == Role)];
        _laneGames[(Role, enemy.Id)] = found;
        return found;
    }
}

public sealed partial class CounterAnswerViewModel
{
    /// <summary>Your record in lane with this pair ("2W 1L"), or "" without games.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecord))]
    private string _recordText = "";

    [ObservableProperty] private string _recordTip = "";
    [ObservableProperty] private IBrush _recordBrush = Palette.Hex(Palette.Muted);

    public bool HasRecord => RecordText.Length > 0;

    partial void RefreshRecord()
    {
        var games = _owner.LaneGames(_row.Enemy).Where(g => g.Me.Champion == Champion.Key).ToList();
        var wins = games.Count(g => g.Me.Win);
        RecordText = games.Count == 0 ? "" : PlayerStatsFormat.Record(wins, games.Count - wins);
        RecordBrush = games.Count == 0 ? Palette.Hex(Palette.Muted) : MetaFormat.Brush((double)wins / games.Count);
        RecordTip = games.Count == 0 ? "" : L.F("Your games as {0} against {1} in lane ({2}): {3}.", Name, _row.Name, _owner.Role.DisplayName(), RecordText);
    }
}

public sealed partial class CounterEnemyViewModel
{
    private const int GameSuggestionCount = 4;

    /// <summary>Champions you've beaten them with in lane in this role, best record first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGameSuggestions))]
    private IReadOnlyList<CounterGameSuggestionViewModel> _gameSuggestions = [];

    public bool HasGameSuggestions => GameSuggestions.Count > 0;
    public bool ShowGameSuggestions => _owner.HasHistory;
    public string GameSuggestionsEmptyText => L.F("No lane games against {0} in {1} that you won more than you lost.", Name, _owner.Role.DisplayName());

    partial void LoadGameSuggestions()
    {
        var game = _owner.Shell.Game;
        var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        var taken = Answers.Select(a => a.Champion.Key).Append(Enemy.Key).ToHashSet();
        GameSuggestions = [.. _owner.LaneGames(Enemy)
            .GroupBy(g => g.Me.Champion)
            .Where(g => !taken.Contains(g.Key) && byKey.ContainsKey(g.Key))
            .Select(g => (Champion: byKey[g.Key], Wins: g.Count(x => x.Me.Win), Games: g.Count()))
            .Where(s => s.Wins > 0 && s.Wins * 2 >= s.Games)
            .OrderByDescending(s => (double)s.Wins / s.Games).ThenByDescending(s => s.Games)
            .Take(GameSuggestionCount)
            .Select(s => new CounterGameSuggestionViewModel(this, s.Champion, _owner.Icon(s.Champion), s.Wins, s.Games - s.Wins))];
        OnPropertyChanged(nameof(ShowGameSuggestions));
        OnPropertyChanged(nameof(GameSuggestionsEmptyText));
    }
}

/// <summary>A champion you've beaten the enemy with in lane, to add with one tap.</summary>
public sealed partial class CounterGameSuggestionViewModel(CounterEnemyViewModel row, ChampionInfo champion, string iconUrl, int wins, int losses)
{
    public string Name => champion.Name;
    public string IconUrl { get; } = iconUrl;
    public string RecordText => PlayerStatsFormat.Record(wins, losses);
    public IBrush RecordBrush => MetaFormat.Brush((double)wins / (wins + losses));
    public string Tip => L.F("Add {0}: your record in lane against {1} with it is {2}.", Name, row.Name, RecordText);

    [RelayCommand]
    private Task AddAsync() => row.AddAsync(champion.Id);
}
