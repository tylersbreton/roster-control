using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;

namespace RosterControl.UI.Controls;

/// <summary>
/// Width breakpoints for pages and panels on phones, the folded iPhone Duo, iPad split screen and narrow windows:
/// <list type="bullet">
/// <item><c>c:Responsive.NarrowBelow="720"</c> gives a control the <c>narrow</c> class while it is narrower than that, so
/// its styles can rearrange it. Code-behind can check <see cref="IsNarrow"/> in its own SizeChanged handler (which runs
/// after this one).</item>
/// <item><c>c:Responsive.StackBelow="700"</c> on a Grid with side-by-side columns (e.g. <c>*,24,360</c>) stacks its cells
/// top to bottom, full width, while the grid is narrower than that, and puts the columns back when it's wide again.</item>
/// </list>
/// </summary>
public static class Responsive
{
    public static readonly AttachedProperty<double> NarrowBelowProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("NarrowBelow", typeof(Responsive), double.NaN);

    public static readonly AttachedProperty<double> StackBelowProperty =
        AvaloniaProperty.RegisterAttached<Grid, double>("StackBelow", typeof(Responsive), double.NaN);

    /// <summary>Space between stacked cells.</summary>
    private const double StackSpacing = 12;

    private static readonly ConditionalWeakTable<Grid, StackedLayout> Stacked = new();

    public static double GetNarrowBelow(Control c) => c.GetValue(NarrowBelowProperty);
    public static void SetNarrowBelow(Control c, double v) => c.SetValue(NarrowBelowProperty, v);
    public static double GetStackBelow(Grid g) => g.GetValue(StackBelowProperty);
    public static void SetStackBelow(Grid g, double v) => g.SetValue(StackBelowProperty, v);

    public static bool IsNarrow(Control c) => c.Classes.Contains("narrow");

    /// <summary>Whether a <see cref="StackBelowProperty"/> grid is currently stacked.</summary>
    public static bool IsStacked(Grid g) => Stacked.TryGetValue(g, out _);

    /// <summary>Two-panel pages: wide, side by side; narrow, the one picked with the switch above them.</summary>
    public static void ApplyPanes(Control page, bool showSecond, Control first, Control second)
    {
        var narrow = IsNarrow(page);
        first.IsVisible = !narrow || !showSecond;
        second.IsVisible = !narrow || showSecond;
    }

    /// <summary>
    /// List/detail pages (Items, Runes…): wide, both show side by side; narrow, the detail replaces the list once
    /// something is selected (its back button clears the selection).
    /// </summary>
    public static void ApplyListDetail(Control page, bool hasSelection, Control detail, params Control[] list)
    {
        var narrow = IsNarrow(page);
        detail.IsVisible = !narrow || hasSelection;
        foreach (var c in list) c.IsVisible = !narrow || !hasSelection;
    }

    static Responsive()
    {
        NarrowBelowProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            if (e.OldValue is double old && !double.IsNaN(old)) return; // already hooked
            c.SizeChanged += (_, _) => Update(c);
            Update(c);
        });
        StackBelowProperty.Changed.AddClassHandler<Grid>((g, e) =>
        {
            if (e.OldValue is double old && !double.IsNaN(old)) return;
            g.SizeChanged += (_, _) => UpdateStack(g);
            UpdateStack(g);
        });
    }

    private static void Update(Control c)
    {
        var below = GetNarrowBelow(c);
        if (double.IsNaN(below) || c.Bounds.Width <= 0) return;
        var narrow = c.Bounds.Width < below;
        if (narrow == IsNarrow(c)) return;
        c.Classes.Set("narrow", narrow);
    }

    // ── Stacking grids ────────────────────────────────────────────────────────────────────────────

    private sealed record Placement(Control Control, int Row, int Column, int RowSpan, int ColumnSpan);

    private sealed record Track(GridLength Size, double Min, double Max);

    /// <summary>The wide layout, kept while stacked (definitions are copied: the grid's collections are reused).</summary>
    private sealed class StackedLayout(List<Track> columns, List<Track> rows, double rowSpacing, List<Placement> placements)
    {
        public List<Track> Columns { get; } = columns;
        public List<Track> Rows { get; } = rows;
        public double RowSpacing { get; } = rowSpacing;
        public List<Placement> Placements { get; } = placements;
    }

    /// <summary>
    /// Narrow: one column; each cell of the wide layout (in reading order: row, then column) gets its own row, sized to
    /// its content. Children that shared a cell (e.g. an editor and its empty state) still share it.
    /// </summary>
    private static void UpdateStack(Grid g)
    {
        var below = GetStackBelow(g);
        if (double.IsNaN(below) || g.Bounds.Width <= 0) return;
        var narrow = g.Bounds.Width < below;
        var stacked = Stacked.TryGetValue(g, out var saved);
        if (narrow == stacked) return;

        if (narrow)
        {
            var placements = g.Children.Select(c => new Placement(c, Grid.GetRow(c), Grid.GetColumn(c), Grid.GetRowSpan(c), Grid.GetColumnSpan(c))).ToList();
            Stacked.Add(g, new StackedLayout(
                g.ColumnDefinitions.Select(c => new Track(c.Width, c.MinWidth, c.MaxWidth)).ToList(),
                g.RowDefinitions.Select(r => new Track(r.Height, r.MinHeight, r.MaxHeight)).ToList(),
                g.RowSpacing, placements));
            var cells = placements.Select(p => (p.Row, p.Column)).Distinct().OrderBy(c => c.Row).ThenBy(c => c.Column).ToList();
            g.ColumnDefinitions.Clear();
            g.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            g.RowDefinitions.Clear();
            foreach (var _ in cells) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            g.RowSpacing = StackSpacing;
            foreach (var p in placements)
            {
                Grid.SetRow(p.Control, cells.IndexOf((p.Row, p.Column)));
                Grid.SetColumn(p.Control, 0);
                Grid.SetRowSpan(p.Control, 1);
                Grid.SetColumnSpan(p.Control, 1);
            }
        }
        else if (saved is not null)
        {
            Stacked.Remove(g);
            g.ColumnDefinitions.Clear();
            foreach (var c in saved.Columns) g.ColumnDefinitions.Add(new ColumnDefinition(c.Size) { MinWidth = c.Min, MaxWidth = c.Max });
            g.RowDefinitions.Clear();
            foreach (var r in saved.Rows) g.RowDefinitions.Add(new RowDefinition(r.Size) { MinHeight = r.Min, MaxHeight = r.Max });
            g.RowSpacing = saved.RowSpacing;
            foreach (var p in saved.Placements)
            {
                Grid.SetRow(p.Control, p.Row);
                Grid.SetColumn(p.Control, p.Column);
                Grid.SetRowSpan(p.Control, p.RowSpan);
                Grid.SetColumnSpan(p.Control, p.ColumnSpan);
            }
        }
    }
}
