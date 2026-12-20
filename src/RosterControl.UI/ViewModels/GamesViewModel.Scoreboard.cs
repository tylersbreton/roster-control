using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>What the scoreboard's bars compare.</summary>
public enum ScoreStat
{
    Damage,
    Gold,
    Vision,
    /// <summary>Not bars: each player's runes with the numbers they report (the client's post-game Runes tab).</summary>
    Runes,
}

/// <summary>
/// An opened game's scoreboard as bars: every player's damage to champions, gold or vision score, your team first, each
/// team in its result's colour, you in bold.
/// </summary>
public sealed partial class GameRowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScoreBars), nameof(ScoreText), nameof(ScoreByDamage), nameof(ScoreByGold), nameof(ScoreByVision),
        nameof(ScoreByRunes), nameof(ShowScoreBars), nameof(RuneLines))]
    private ScoreStat _scoreStat;

    public bool ScoreByDamage => ScoreStat == ScoreStat.Damage;
    public bool ScoreByGold => ScoreStat == ScoreStat.Gold;
    public bool ScoreByVision => ScoreStat == ScoreStat.Vision;
    public bool ScoreByRunes => ScoreStat == ScoreStat.Runes && HasRuneNumbers;
    public bool ShowScoreBars => !ScoreByRunes;

    /// <summary>The game has its runes' numbers (format 6) and the game data has their labels.</summary>
    public bool HasRuneNumbers => Me.Player.Runes?.Vars is not null && _game.RuneStatTexts.Count > 0;

    private IReadOnlyList<GameRunesLineViewModel>? _runeLines;

    /// <summary>Each player's runes with what they did, your team first; built the first time Runes is picked.</summary>
    public IReadOnlyList<GameRunesLineViewModel> RuneLines
    {
        get
        {
            if (!IsExpanded || !ScoreByRunes) return [];
            if (_runeLines is not null) return _runeLines;
            var mode = RiotQueues.ModeOf(Match.Queue);
            var history = _owner.Shell.PlayerStats?.History;
            var mine = mode is { } m && history is not null ? Core.Rules.RuneStats.Averages(history, Me.Player.Champion, m, _game) : [];
            return _runeLines = Teams.SelectMany((t, team) => t.Players.Select((p, i) => new GameRunesLineViewModel(_game, Match, p, p.IsYou ? mine : [], team > 0 && i == 0))).ToList();
        }
    }

    [RelayCommand]
    private void SetScoreStat(string stat) => ScoreStat = Enum.Parse<ScoreStat>(stat, ignoreCase: true);

    private int Value(RiotPlayer p) => ScoreStat switch
    {
        ScoreStat.Gold => p.Gold,
        ScoreStat.Vision => p.Vision,
        _ => p.Damage,
    };

    private string Describe(int value) => ScoreStat switch
    {
        ScoreStat.Gold => L.F("{0} gold", value.ToString("N0", L.Culture)),
        ScoreStat.Vision => L.F("{0} vision score", value.ToString("N0", L.Culture)),
        _ => L.F("{0} damage to champions", value.ToString("N0", L.Culture)),
    };

    private string TeamHex(GameTeamViewModel team) => Remake ? Palette.Muted : team.Win ? Palette.Good : Palette.Bad;

    /// <summary>Built once the game is opened (the list binds every row's).</summary>
    public IReadOnlyList<RowBarItem> ScoreBars => !IsExpanded ? [] : Teams.SelectMany(team =>
    {
        var total = Math.Max(1, team.Players.Sum(p => Value(p.Player)));
        return team.Players.Select((p, i) => new RowBarItem(
            p.IsYou ? L.F("{0} (you)", p.ChampionName) : p.ChampionName,
            Value(p.Player),
            Value(p.Player).ToString("N0", L.Culture),
            L.F("{0} · {1} · {2}, {3} of the team's", p.RiotId, p.ChampionName, Describe(Value(p.Player)),
                ((double)Value(p.Player) / total).ToString("P0", L.Culture)),
            TeamHex(team), p.IsYou, GroupStart: i == 0));
    }).ToList();

    private IReadOnlyList<BreakdownViewModel>? _breakdowns;

    /// <summary>Your damage, damage taken, CS and healing split into parts, once the game is opened.</summary>
    public IReadOnlyList<BreakdownViewModel> Breakdowns =>
        !IsExpanded || Remake ? [] : _breakdowns ??= BreakdownViewModel.From(Core.Rules.Breakdowns.Of([Me.Player]), 1);

    public bool HasBreakdowns => Breakdowns.Count > 0;

    /// <summary>"Yours: 24,310 damage to champions, 31% of your team's, 2nd of the 10."</summary>
    public string ScoreText
    {
        get
        {
            if (!IsExpanded) return "";
            if (ScoreByRunes)
                return L.F("What each rune did itself, as on the post-game Runes tab (hover a rune for all its numbers). Yours are marked against your average a minute on {0}.", Me.ChampionName);
            var me = Me.Player;
            var mine = Match.Players.Where(p => p.Team == me.Team).Sum(Value);
            var rank = Match.Players.Count(p => Value(p) > Value(me)) + 1;
            return L.F("Yours: {0}, {1} of your team's, {2} of the {3}.", Describe(Value(me)),
                ((double)Value(me) / Math.Max(1, mine)).ToString("P0", L.Culture), L.Ordinal(rank), Match.Players.Count);
        }
    }
}

/// <summary>A player's line in a game's Runes view: their champion, then each rune with its main number.</summary>
public sealed class GameRunesLineViewModel
{
    public GameRunesLineViewModel(GameDataSnapshot game, RiotMatch match, GamePlayerViewModel player, IReadOnlyList<Core.Rules.RuneAverage> mine, bool teamStart)
    {
        Player = player;
        TeamStart = teamStart;
        var runes = player.Player.Runes;
        Runes = runes is null ? [] : runes.Perks.Where(id => id > 0).Select(id => game.Rune(id)).OfType<RuneInfo>()
            .Select(r => new GameRuneCellViewModel(game, match, r, runes.VarsOf(r.Id), mine.FirstOrDefault(a => a.Rune == r.Id), player.ChampionName)).ToList();
    }

    public GamePlayerViewModel Player { get; }
    /// <summary>The other team's first player: a gap above.</summary>
    public bool TeamStart { get; }
    public Avalonia.Thickness Gap => new(0, TeamStart ? 10 : 1, 0, 1);
    public IReadOnlyList<GameRuneCellViewModel> Runes { get; }
}

/// <summary>
/// One rune in a game: its icon, its first number under it, every line in the tooltip and, for your own runes, how the
/// game compares with your average a minute on the champion (▲ 20% or more above, ▼ 20% or more below).
/// </summary>
public sealed class GameRuneCellViewModel
{
    public GameRuneCellViewModel(GameDataSnapshot game, RiotMatch match, RuneInfo rune, IReadOnlyList<double>? vars, Core.Rules.RuneAverage? mine, string championName)
    {
        IconUrl = AssetUrls.Rune(rune.IconPath);
        var lines = Core.Rules.RuneStats.Lines(game, rune.Id);
        var tip = new List<string> { rune.Name };
        if (vars is not null && lines.Count > 0)
        {
            ValueText = Core.Rules.RuneStats.Format(lines[0], vars, L.Culture);
            foreach (var line in lines)
                tip.Add((line.Label.Length > 0 ? line.Label + ": " : "") + Core.Rules.RuneStats.Format(line, vars, L.Culture));
            var minutes = match.Duration / 60.0;
            var compared = mine?.Lines.FirstOrDefault(a => a.Line.HasPerMinute && Core.Rules.RuneStats.Value(a.Line, vars) is not null);
            if (mine is not null && compared is not null && Core.Rules.RuneStats.Value(compared.Line, vars) is { } value
                && Core.Rules.RuneStats.Compare(compared, mine.Games, value, minutes) is { } result)
            {
                Trend = result;
                tip.Add(L.F("{0}: {1} a minute this game, your average on {2} is {3} ({4})", compared.Line.Label,
                    Core.Rules.RuneStats.Number(value / minutes, L.Culture), championName,
                    Core.Rules.RuneStats.Number(compared.PerMinute ?? 0, L.Culture), L.P("{0} game", "{0} games", mine.Games)));
            }
        }
        Tip = string.Join("\n", tip);
    }

    public string IconUrl { get; }
    public string ValueText { get; } = "";
    public string Tip { get; }
    /// <summary>1 above your average, −1 below, 0 about the same, null when not compared.</summary>
    public int? Trend { get; }
    public string TrendText => Trend switch { 1 => "▲", -1 => "▼", _ => "" };
    public Avalonia.Media.IBrush TrendBrush => Palette.Hex(Trend switch { 1 => Palette.Good, -1 => Palette.Bad, _ => Palette.Muted });
    public bool HasTrend => Trend is 1 or -1;
}
