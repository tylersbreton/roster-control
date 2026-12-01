using System.Globalization;
using Avalonia.Media;
using RosterControl.Core.GameData;

namespace RosterControl.Desktop.ViewModels;

/// <summary>How OP.GG's numbers read across the app (roster badges, Counter Picks, sorting, the pool check).</summary>
public static class MetaFormat
{
    /// <summary>e.g. "52.4%".</summary>
    public static string Percent(double value) => (value * 100).ToString("0.0", CultureInfo.CurrentCulture) + "%";

    /// <summary>Green from 52%, red to 48%, muted in between (the same cut-offs Counter Picks uses).</summary>
    public static string Hex(double winRate) => winRate >= MetaIndex.Good ? Palette.Good : winRate <= MetaIndex.Weak ? Palette.Bad : Palette.Muted;

    public static IBrush Brush(double winRate) => Palette.Hex(Hex(winRate));

    /// <summary>"Emerald+ ranked · patch 16.23" for tooltips.</summary>
    public static string Source(MetaIndex meta) => "OP.GG Emerald+ ranked" + (meta.Day.Patch is { } p ? $", patch {p}" : "");
}
