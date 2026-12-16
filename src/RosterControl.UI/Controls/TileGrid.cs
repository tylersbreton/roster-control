using System.Collections;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Layout;

namespace RosterControl.UI.Controls;

/// <summary>
/// Tiles left to right in rows that wrap, like an ItemsControl with a WrapPanel, but only the rows on screen are built.
/// A WrapPanel builds every tile on each visit and each filter change, which takes most of a second for the 170
/// champions on a phone. The tiles share one width, the first tile's, so as many fit in a row as the width allows.
/// </summary>
public sealed class TileGrid : Control
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<TileGrid, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<IDataTemplate?> ItemTemplateProperty =
        AvaloniaProperty.Register<TileGrid, IDataTemplate?>(nameof(ItemTemplate));

    private readonly ItemsControl _rows;
    private INotifyCollectionChanged? _watched;
    private int _columns = 1;
    private double _tileWidth = double.NaN;

    public TileGrid()
    {
        _rows = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<TileRow>((_, _) => NewRow(), supportsRecycling: true),
        };
        LogicalChildren.Add(_rows);
        VisualChildren.Add(_rows);
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public IDataTemplate? ItemTemplate
    {
        get => GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    /// <summary>The tiles' controls that are built (those on screen, and a few around them).</summary>
    public IEnumerable<Control> RealizedTiles => _rows.GetRealizedContainers()
        .Select(c => (c as ContentPresenter)?.Child).OfType<ItemsControl>()
        .SelectMany(r => r.GetRealizedContainers());

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsSourceProperty)
        {
            if (_watched is not null) _watched.CollectionChanged -= OnCollectionChanged;
            _watched = ItemsSource as INotifyCollectionChanged;
            if (_watched is not null) _watched.CollectionChanged += OnCollectionChanged;
            Rebuild();
        }
        else if (change.Property == ItemTemplateProperty)
        {
            // Rows already built keep the template they were made with: start over.
            _rows.ItemsSource = null;
            Rebuild();
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private Control NewRow()
    {
        var row = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Orientation = Orientation.Horizontal }),
            ItemTemplate = ItemTemplate,
        };
        row.DataContextChanged += (_, _) => row.ItemsSource = (row.DataContext as TileRow)?.Tiles;
        return row;
    }

    private void Rebuild()
    {
        var items = ItemsSource?.Cast<object>().ToList() ?? [];
        var rows = new List<TileRow>((items.Count + _columns - 1) / _columns);
        for (var i = 0; i < items.Count; i += _columns) rows.Add(new TileRow(items.GetRange(i, Math.Min(_columns, items.Count - i))));
        _rows.ItemsSource = rows;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Fit(availableSize.Width);
        _rows.Measure(availableSize);
        // The tile width is known once one is built: the first pass shows one per row, and the rows are made again
        // before anything is drawn.
        if (double.IsNaN(_tileWidth) && RealizedTiles.FirstOrDefault() is { DesiredSize.Width: > 0 } tile)
        {
            _tileWidth = tile.DesiredSize.Width;
            if (Fit(availableSize.Width)) _rows.Measure(availableSize);
        }
        return _rows.DesiredSize;
    }

    /// <summary>Makes the rows again when a different number of tiles fits in one.</summary>
    private bool Fit(double width)
    {
        if (double.IsNaN(_tileWidth) || double.IsInfinity(width)) return false;
        var columns = Math.Max(1, (int)Math.Floor((width + 0.5) / _tileWidth));
        if (columns == _columns) return false;
        _columns = columns;
        Rebuild();
        return true;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _rows.Arrange(new Rect(finalSize));
        return finalSize;
    }

    /// <summary>One row's tiles (a class of its own, so the rows' template doesn't match the tiles).</summary>
    private sealed record TileRow(IReadOnlyList<object> Tiles);
}
