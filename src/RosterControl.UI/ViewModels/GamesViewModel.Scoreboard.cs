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
}

/// <summary>
/// An opened game's scoreboard as bars: every player's damage to champions, gold or vision score, your team first, each
/// team in its result's colour, you in bold.
/// </summary>
public sealed partial class GameRowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScoreBars), nameof(ScoreText), nameof(ScoreByDamage), nameof(ScoreByGold), nameof(ScoreByVision))]
    private ScoreStat _scoreStat;

    public bool ScoreByDamage => ScoreStat == ScoreStat.Damage;
    public bool ScoreByGold => ScoreStat == ScoreStat.Gold;
    public bool ScoreByVision => ScoreStat == ScoreStat.Vision;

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

    /// <summary>"Yours: 24,310 damage to champions, 31% of your team's, 2nd of the 10."</summary>
    public string ScoreText
    {
        get
        {
            if (!IsExpanded) return "";
            var me = Me.Player;
            var mine = Match.Players.Where(p => p.Team == me.Team).Sum(Value);
            var rank = Match.Players.Count(p => Value(p) > Value(me)) + 1;
            return L.F("Yours: {0}, {1} of your team's, {2} of the {3}.", Describe(Value(me)),
                ((double)Value(me) / Math.Max(1, mine)).ToString("P0", L.Culture), L.Ordinal(rank), Match.Players.Count);
        }
    }
}
