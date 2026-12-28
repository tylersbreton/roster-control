using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The overview's "Your champions, with ranges": each champion's win rate (or KDA, or gold lead at 15) against the games
/// played, with the range it's likely in (90%), so a hot streak over a few games can be told from a real edge. Follows the
/// page's queue and role.
/// </summary>
public partial class InsightsViewModel
{
    /// <summary>Champions named beside their dots: the most played.</summary>
    private const int LabelledRanges = 4;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRangeWinRate), nameof(IsRangeKda), nameof(IsRangeGoldLead), nameof(RangeFloor), nameof(RangeCeiling), nameof(RangeFormat))]
    private RangeStat _rangeStat;

    public bool IsRangeWinRate => RangeStat == RangeStat.WinRate;
    public bool IsRangeKda => RangeStat == RangeStat.Kda;
    public bool IsRangeGoldLead => RangeStat == RangeStat.GoldLeadAt15;

    [ObservableProperty] private bool _showRanges;
    [ObservableProperty] private IReadOnlyList<RangePoint> _rangePoints = [];
    [ObservableProperty] private string _rangeText = "";
    [ObservableProperty] private string _rangeCaption = "";
    [ObservableProperty] private double _rangeReference = 0.5;

    public double RangeFloor => IsRangeWinRate ? 0 : IsRangeKda ? 0 : double.NaN;
    public double RangeCeiling => IsRangeWinRate ? 1 : double.NaN;
    public Func<double, string> RangeFormat => RangeStat switch
    {
        RangeStat.WinRate => PercentFormat,
        RangeStat.Kda => v => v.ToString("0.0", L.Culture),
        _ => GoldFormat,
    };

    [RelayCommand]
    private void SetRangeStat(string? stat)
    {
        RangeStat = stat switch { "kda" => RangeStat.Kda, "gold" => RangeStat.GoldLeadAt15, _ => RangeStat.WinRate };
        RefreshRanges();
    }

    internal void RefreshRanges()
    {
        if (!IsOverview || !HasGames)
        {
            ShowRanges = false;
            return;
        }
        ShowRanges = true;
        string Name(int key) => _byKey.GetValueOrDefault(key)?.Name ?? "?";
        string Value(double v) => RangeFormat(v);
        IReadOnlyList<ChampionRange> ranges;
        double reference;
        switch (RangeStat)
        {
            case RangeStat.Kda:
                ranges = ChampionRanges.Kdas(_games);
                var deaths = _games.Sum(g => g.Me.Deaths);
                reference = (double)_games.Sum(g => g.Me.Kills + g.Me.Assists) / Math.Max(1, deaths);
                RangeCaption = L.T("The dashed line: your KDA over all these games.");
                break;
            case RangeStat.GoldLeadAt15:
                var ids = _games.Select(g => g.Match.Id).ToHashSet();
                ranges = ChampionRanges.GoldLeads(Main?.LaneReports.Where(r => ids.Contains(r.Match.Id)) ?? []);
                reference = 0;
                RangeCaption = L.T("From the games with a timeline that got to 15 minutes with a lane opponent. The dashed line: no lead.");
                break;
            default:
                ranges = ChampionRanges.WinRates(_games);
                reference = 0.5;
                RangeCaption = L.T("The dashed line: 50%.");
                break;
        }
        RangeReference = reference;
        RangeCaption = L.T("Each line is where the figure would likely land (9 times in 10) over many more games: long with few games, short with many.") + " " + RangeCaption;
        RangePoints = ranges.Take(24).Select((r, i) => new RangePoint(r.Games, r.Value, r.Low, r.High, Name(r.Champion),
            L.F("{0} · {1} · {2} (likely {3} to {4})", Name(r.Champion), L.P("{0} game", "{0} games", r.Games), Value(r.Value), Value(r.Low), Value(r.High)),
            i < LabelledRanges)).ToList();
        if (ranges.Count == 0)
        {
            RangeText = L.T("Play a champion at least twice for this to say something.");
            return;
        }
        // The takeaway: who's clearly above (or below) the line, else that it's too soon to tell.
        var above = ranges.Where(r => r.Low > reference).OrderByDescending(r => r.Games).ToList();
        var below = ranges.Where(r => r.High < reference).OrderByDescending(r => r.Games).ToList();
        var line = RangeStat switch { RangeStat.WinRate => L.T("50%"), RangeStat.Kda => L.T("your average"), _ => L.T("no lead") };
        RangeText = above.Count > 0 && below.Count > 0
            ? L.F("Clearly above {0}: {1}. Clearly below: {2}.", line, string.Join(", ", above.Take(3).Select(r => Name(r.Champion))), string.Join(", ", below.Take(3).Select(r => Name(r.Champion))))
            : above.Count > 0 ? L.F("Clearly above {0}: {1}. The others' ranges cross it.", line, string.Join(", ", above.Take(3).Select(r => Name(r.Champion))))
            : below.Count > 0 ? L.F("Clearly below {0}: {1}. The others' ranges cross it.", line, string.Join(", ", below.Take(3).Select(r => Name(r.Champion))))
            : L.F("No champion is clearly above or below {0} yet: every range crosses it.", line);
    }
}
