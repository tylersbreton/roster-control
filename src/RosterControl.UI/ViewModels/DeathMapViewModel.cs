using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>A phase in the death map's legend: its colour, name and count.</summary>
public sealed record MapLegendItem(string Label, IBrush Brush, string CountText);

/// <summary>
/// The death map: the map's picture with a dot where the player died (or, switched, where they got kills and assists),
/// coloured by when in the game (early, mid, late), with a legend and a one-line summary. Used for one game and, in
/// Insights, for many.
/// </summary>
public sealed partial class DeathMapViewModel : ObservableObject
{
    public const string EarlyHex = "#5BC0F8";
    public const string MidHex = "#F2C94C";
    public const string LateHex = "#EE5A6F";

    private readonly int _map;
    private readonly IReadOnlyList<MapMark> _deaths;
    private readonly IReadOnlyList<MapMark> _takedowns;
    private readonly Func<MapMark, string> _detail;

    /// <param name="detail">A mark's hover text (its time; in Insights, the champion and day too).</param>
    public DeathMapViewModel(string version, int map, IReadOnlyList<MapMark> deaths, IReadOnlyList<MapMark> takedowns, Func<MapMark, string> detail)
    {
        _map = map;
        _deaths = deaths;
        _takedowns = takedowns;
        _detail = detail;
        MapUrl = AssetUrls.Map(version, map == 12 ? 12 : 11);
    }

    public string MapUrl { get; }
    public bool HasMarks => _deaths.Count + _takedowns.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Dots), nameof(Legend), nameof(Summary), nameof(ShowDeaths))]
    private bool _showTakedowns;

    public bool ShowDeaths => !ShowTakedowns;

    private IReadOnlyList<MapMark> Marks => ShowTakedowns ? _takedowns : _deaths;

    public static string PhaseHex(GamePhase phase) => phase switch { GamePhase.Early => EarlyHex, GamePhase.Mid => MidHex, _ => LateHex };

    public static string PhaseText(GamePhase phase, int map) => (phase, map == 12) switch
    {
        (GamePhase.Early, false) => L.T("Before 14:00"),
        (GamePhase.Mid, false) => L.T("14:00–25:00"),
        (GamePhase.Late, false) => L.T("After 25:00"),
        (GamePhase.Early, true) => L.T("Before 7:00"),
        (GamePhase.Mid, true) => L.T("7:00–15:00"),
        _ => L.T("After 15:00"),
    };

    public IReadOnlyList<MapDot> Dots
    {
        get
        {
            var (minX, minY, maxX, maxY) = MapMarks.Bounds(_map);
            return Marks.Select(m => new MapDot(
                Math.Clamp((double)(m.X - minX) / (maxX - minX), 0, 1),
                Math.Clamp(1 - (double)(m.Y - minY) / (maxY - minY), 0, 1),
                PhaseHex(m.Phase), _detail(m))).ToList();
        }
    }

    public IReadOnlyList<MapLegendItem> Legend => Enum.GetValues<GamePhase>()
        .Select(p => new MapLegendItem(PhaseText(p, _map), Palette.Hex(PhaseHex(p)), Marks.Count(m => m.Phase == p).ToString(L.Culture))).ToList();

    public string Summary
    {
        get
        {
            var marks = Marks;
            if (marks.Count == 0) return ShowTakedowns ? L.T("No kills or assists with a place.") : L.T("No deaths with a place.");
            var most = Enum.GetValues<GamePhase>().MaxBy(p => marks.Count(m => m.Phase == p));
            return ShowTakedowns
                ? L.F("{0} · most: {1}", L.P("{0} kill or assist", "{0} kills and assists", marks.Count), PhaseText(most, _map))
                : L.F("{0} · most: {1}", L.P("{0} death", "{0} deaths", marks.Count), PhaseText(most, _map));
        }
    }

    [RelayCommand]
    private void ShowDeathMarks() => ShowTakedowns = false;

    [RelayCommand]
    private void ShowTakedownMarks() => ShowTakedowns = true;
}
