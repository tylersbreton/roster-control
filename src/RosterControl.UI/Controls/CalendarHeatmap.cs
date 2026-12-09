using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Controls;

/// <summary>A day on the <see cref="CalendarHeatmap"/>: games played and won.</summary>
public sealed record CalendarDay(DateOnly Day, int Games, int Wins)
{
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
}

/// <summary>
/// Days as squares, a column a week (Monday at the top), the newest week on the right: the colour is the day's win rate
/// (green above half, red below), the strength how many games. As many weeks as fit the width are shown, so a phone
/// shows fewer: no fixed size. Clicking a day raises <see cref="DayClicked"/> (Match history filters to it).
/// </summary>
public sealed class CalendarHeatmap : Control
{
    public static readonly StyledProperty<IReadOnlyDictionary<DateOnly, CalendarDay>?> DaysProperty =
        AvaloniaProperty.Register<CalendarHeatmap, IReadOnlyDictionary<DateOnly, CalendarDay>?>(nameof(Days));

    /// <summary>The last day shown (today).</summary>
    public static readonly StyledProperty<DateOnly> EndProperty = AvaloniaProperty.Register<CalendarHeatmap, DateOnly>(nameof(End), DateOnly.FromDateTime(DateTime.Today));

    public static readonly StyledProperty<DateOnly?> SelectedProperty = AvaloniaProperty.Register<CalendarHeatmap, DateOnly?>(nameof(Selected));

    public static readonly RoutedEvent<DayClickedEventArgs> DayClickedEvent =
        RoutedEvent.Register<CalendarHeatmap, DayClickedEventArgs>(nameof(DayClicked), RoutingStrategies.Bubble);

    private const double Gap = 3, Left = 26, Top = 16, MaxCell = 16, MinCell = 9;
    private DateOnly? _hover;

    static CalendarHeatmap() => AffectsRender<CalendarHeatmap>(DaysProperty, EndProperty, SelectedProperty);

    public CalendarHeatmap()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public IReadOnlyDictionary<DateOnly, CalendarDay>? Days { get => GetValue(DaysProperty); set => SetValue(DaysProperty, value); }
    public DateOnly End { get => GetValue(EndProperty); set => SetValue(EndProperty, value); }
    public DateOnly? Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }

    public event EventHandler<DayClickedEventArgs>? DayClicked
    {
        add => AddHandler(DayClickedEvent, value);
        remove => RemoveHandler(DayClickedEvent, value);
    }

    /// <summary>Cell size and how many weeks fit.</summary>
    private (double Cell, int Weeks) Layout()
    {
        var width = Math.Max(0, Bounds.Width - Left);
        var cell = Math.Clamp((Bounds.Height - Top) / 7 - Gap, MinCell, MaxCell);
        var weeks = Math.Max(1, (int)((width + Gap) / (cell + Gap)));
        return (cell, Math.Min(weeks, 53));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width;
        return new Size(width, Top + 7 * (MaxCell + Gap) * (width < 420 ? 0.8 : 1));
    }

    private DateOnly FirstMonday(int weeks)
    {
        var endMonday = End.AddDays(-(((int)End.DayOfWeek + 6) % 7));
        return endMonday.AddDays(-7 * (weeks - 1));
    }

    private DateOnly? DayAt(Point p)
    {
        var (cell, weeks) = Layout();
        var col = (int)Math.Floor((p.X - Left) / (cell + Gap));
        var row = (int)Math.Floor((p.Y - Top) / (cell + Gap));
        if (col < 0 || col >= weeks || row < 0 || row > 6) return null;
        var day = FirstMonday(weeks).AddDays(col * 7 + row);
        return day > End ? null : day;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var day = DayAt(e.GetPosition(this));
        if (day == _hover) return;
        _hover = day;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (DayAt(e.GetPosition(this)) is { } day) RaiseEvent(new DayClickedEventArgs(DayClickedEvent, day));
    }

    private IBrush Brush(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : new SolidColorBrush(Color.Parse(fallback));

    private static FormattedText Text(string text, double size, IBrush brush) =>
        new(text, L.Culture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), size, brush);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Bounds.Width < Left + 20) return;
        var (cell, weeks) = Layout();
        var first = FirstMonday(weeks);
        var days = Days ?? new Dictionary<DateOnly, CalendarDay>();
        var muted = Brush("Brush.TextMuted", "#7D7A70");
        var empty = Brush("Brush.SurfaceHover", "#1A2433");
        var good = Color.Parse(Palette.Good);
        var bad = Color.Parse(Palette.Bad);
        var mostGames = Math.Max(1, days.Values.Select(d => d.Games).DefaultIfEmpty(1).Max());

        // Weekday initials on the left (Mon, Wed, Fri), month names along the top where a month starts.
        foreach (var row in new[] { 0, 2, 4 })
        {
            var name = L.Culture.DateTimeFormat.GetShortestDayName((DayOfWeek)((row + 1) % 7));
            var label = Text(name, 9.5, muted);
            context.DrawText(label, new Point(0, Top + row * (cell + Gap) + (cell - label.Height) / 2));
        }
        var lastMonthLabelX = double.MinValue;
        for (var w = 0; w < weeks; w++)
        {
            var monday = first.AddDays(w * 7);
            var x = Left + w * (cell + Gap);
            if (monday.Day <= 7 && x - lastMonthLabelX > 28)
            {
                var month = Text(monday.ToString("MMM", L.Culture), 9.5, muted);
                context.DrawText(month, new Point(x, 0));
                lastMonthLabelX = x;
            }
            for (var d = 0; d < 7; d++)
            {
                var day = monday.AddDays(d);
                if (day > End) break;
                var rect = new Rect(x, Top + d * (cell + Gap), cell, cell);
                IBrush fill = empty;
                if (days.TryGetValue(day, out var info) && info.Games > 0)
                {
                    var c = info.WinRate >= 0.5 ? good : bad;
                    var strength = 0.35 + 0.65 * Math.Min(1, (double)info.Games / Math.Max(3, mostGames));
                    fill = new SolidColorBrush(Color.FromArgb((byte)(255 * strength), c.R, c.G, c.B));
                }
                context.DrawRectangle(fill, null, rect, 2.5, 2.5);
                if (day == Selected || day == _hover)
                    context.DrawRectangle(null, new Pen(Brush("Brush.TextPrimary", "#F0E6D2"), day == Selected ? 1.6 : 1), rect.Inflate(1), 3, 3);
            }
        }

        if (_hover is { } hover)
        {
            var info = days.GetValueOrDefault(hover);
            var text = L.MonthDay(hover.ToDateTime(TimeOnly.MinValue)) + " · " + (info is { Games: > 0 }
                ? L.P("{0} game", "{0} games", info.Games) + " · " + PlayerStatsFormat.Record(info.Wins, info.Games - info.Wins)
                : L.T("No games"));
            var label = Text(text, 11.5, Brush("Brush.TextPrimary", "#F0E6D2"));
            var box = new Rect(Math.Max(0, Bounds.Width - label.Width - 12), 0, label.Width + 12, label.Height + 4);
            context.DrawRectangle(Brush("Brush.SurfaceElevated", "#1E2328"), new Pen(Brush("Brush.Border", "#3C3C41"), 1), box, 5, 5);
            context.DrawText(label, new Point(box.X + 6, box.Y + 2));
        }
    }
}

public sealed class DayClickedEventArgs(RoutedEvent routedEvent, DateOnly day) : RoutedEventArgs(routedEvent)
{
    public DateOnly Day { get; } = day;
}
