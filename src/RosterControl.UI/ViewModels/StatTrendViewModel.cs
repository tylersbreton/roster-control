using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

public sealed partial class StatTrendChoice(TrendStat stat, string label) : ObservableObject
{
    public TrendStat Stat { get; } = stat;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// A stat over the player's games (Insights' "Any stat", the champion page's "Your games"): the line is the stat over the
/// last <see cref="StatTrends.Window"/> games at each game, against a dashed line at the player's average (green above
/// it, red below). The stat picked is remembered under <c>prefKey</c>.
/// </summary>
public sealed partial class StatTrendViewModel : ObservableObject
{
    private readonly IShell _shell;
    private readonly string _prefKey;
    private IReadOnlyList<(RiotMatch Match, RiotPlayer Me)> _games = [];
    private IReadOnlyList<(RiotMatch Match, RiotPlayer Me)> _average = [];
    private Func<int, string> _championName = _ => "";
    private string? _scopeName;

    public StatTrendViewModel(IShell shell, string prefKey, IReadOnlyList<TrendStat> stats)
    {
        _shell = shell;
        _prefKey = prefKey;
        Stats = stats.Select(s => new StatTrendChoice(s, Label(s))).ToList();
        var saved = shell.Preferences.Get(prefKey, stats[0]);
        _stat = stats.Contains(saved) ? saved : stats[0];
        foreach (var c in Stats) c.IsSelected = c.Stat == _stat;
    }

    public IReadOnlyList<StatTrendChoice> Stats { get; }

    [ObservableProperty]
    private TrendStat _stat;

    [ObservableProperty] private IReadOnlyList<TrendPoint> _points = [];
    [ObservableProperty] private double _averageValue = double.NaN;
    [ObservableProperty] private double _minSpan = 1;
    [ObservableProperty] private Func<double, string> _axisFormat = v => v.ToString("0.#", L.Culture);
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private string _caption = "";
    [ObservableProperty] private bool _hasPoints;

    public Func<double, string> DateFormat { get; } = v => L.MonthDay(DateTimeOffset.FromUnixTimeSeconds((long)v).ToLocalTime().DateTime);

    /// <summary>Champions to narrow the chart to (Insights); empty hides the picker.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChampionChoice))]
    private IReadOnlyList<Choice<int?>> _championChoices = [];

    [ObservableProperty]
    private Choice<int?>? _champion;

    public bool HasChampionChoice => ChampionChoices.Count > 1;

    /// <summary>Raised when the champion picked changes, so the owner can hand over that champion's games.</summary>
    public event Action? ChampionChanged;

    partial void OnChampionChanged(Choice<int?>? value) => ChampionChanged?.Invoke();

    partial void OnStatChanged(TrendStat value)
    {
        foreach (var c in Stats) c.IsSelected = c.Stat == value;
        _shell.Preferences.Set(_prefKey, value);
        Refresh();
    }

    [RelayCommand]
    private void SelectStat(StatTrendChoice choice) => Stat = choice.Stat;

    public static string Label(TrendStat stat) => stat switch
    {
        TrendStat.WinRate => L.T("Win rate"),
        TrendStat.CsPerMinute => L.T("CS/min"),
        TrendStat.Kda => L.T("KDA"),
        TrendStat.VisionPerMinute => L.T("Vision/min"),
        TrendStat.DamageShare => L.T("Damage share"),
        TrendStat.KillParticipation => L.T("Kill participation"),
        TrendStat.GoldPerMinute => L.T("Gold/min"),
        _ => "",
    };

    private static bool IsShare(TrendStat stat) => stat is TrendStat.WinRate or TrendStat.DamageShare or TrendStat.KillParticipation;

    /// <summary>The number alone: "7.2", "3.1", "58%".</summary>
    public static string Number(TrendStat stat, double v) => double.IsNaN(v) ? "—" : stat switch
    {
        _ when IsShare(stat) => (v * 100).ToString("0", L.Culture) + "%",
        TrendStat.VisionPerMinute => v.ToString("0.00", L.Culture),
        TrendStat.GoldPerMinute => v.ToString("0", L.Culture),
        _ => v.ToString("0.0", L.Culture),
    };

    /// <summary>The number with what it is: "7.2 CS/min", "3.1 KDA", "58% win rate".</summary>
    public static string Format(TrendStat stat, double v) => stat switch
    {
        TrendStat.WinRate => L.F("{0} win rate", Number(stat, v)),
        TrendStat.CsPerMinute => L.F("{0} CS/min", Number(stat, v)),
        TrendStat.Kda => L.F("{0} KDA", Number(stat, v)),
        TrendStat.VisionPerMinute => L.F("{0} vision/min", Number(stat, v)),
        TrendStat.DamageShare => L.F("{0} of your team's damage", Number(stat, v)),
        TrendStat.KillParticipation => L.F("{0} kill participation", Number(stat, v)),
        TrendStat.GoldPerMinute => L.F("{0} gold/min", Number(stat, v)),
        _ => "",
    };

    /// <summary>
    /// The games to chart (<paramref name="games"/>) and the ones the average is over (<paramref name="average"/>: the same
    /// games, or every champion's when the chart is one champion's, named <paramref name="scopeName"/>).
    /// </summary>
    public void Update(IReadOnlyList<(RiotMatch Match, RiotPlayer Me)> games, IReadOnlyList<(RiotMatch Match, RiotPlayer Me)> average,
        Func<int, string> championName, string? scopeName = null)
    {
        _games = games;
        _average = average;
        _championName = championName;
        _scopeName = scopeName;
        Refresh();
    }

    private void Refresh()
    {
        var stat = Stat;
        var points = StatTrends.For(_games, stat);
        HasPoints = points.Count >= 3;
        AxisFormat = v => Number(stat, v);
        MinSpan = stat switch
        {
            TrendStat.WinRate => 0.2,
            TrendStat.DamageShare or TrendStat.KillParticipation => 0.1,
            TrendStat.VisionPerMinute => 0.4,
            TrendStat.GoldPerMinute => 60,
            _ => 1,
        };
        var average = StatTrends.Of(stat, _average);
        AverageValue = average;
        Points = points.Select(p => new TrendPoint(p.Match.StartedAt.ToUnixTimeSeconds(), p.Rolling,
            L.F("{0} · {1} over the last {2} games · this game {3} ({4})", L.MonthDay(p.Match.StartedAt.ToLocalTime().DateTime),
                Number(stat, p.Rolling), p.Window, Number(stat, p.Value), _championName(p.Me.Champion)))).ToList();
        if (!HasPoints)
        {
            Text = L.T("Play a few more games for this to say something.");
            Caption = "";
            return;
        }
        var last = points[^1];
        var now = last.Rolling;
        var near = Math.Abs(now - average) < MinSpan / 10;
        Text = _scopeName is { } name
            ? near ? L.F("Last {0} games on {1}: {2}, about your average on every champion.", last.Window, name, Format(stat, now))
                : L.F("Last {0} games on {1}: {2}. Your average on every champion: {3}.", last.Window, name, Format(stat, now), Number(stat, average))
            : near ? L.F("Last {0} games: {1}, about your average.", last.Window, Format(stat, now))
                : L.F("Last {0} games: {1}. Your average: {2}.", last.Window, Format(stat, now), Number(stat, average));
        Caption = L.F("The line: your last {0} games at each game (fewer at the start). Dashed: your average over {1}, green above it and red below.",
            StatTrends.Window, L.P("{0} game", "{0} games", _average.Count(g => StatTrends.Has(stat, g.Match, g.Me))));
    }
}
