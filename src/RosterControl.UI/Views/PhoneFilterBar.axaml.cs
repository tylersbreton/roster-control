using System.Collections;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;

namespace RosterControl.UI.Views;

/// <summary>The phone filter bar: search, a Filters button that opens the page's filter sheet, and the filters in use.</summary>
public partial class PhoneFilterBar : UserControl
{
    public static readonly StyledProperty<string?> SearchProperty =
        AvaloniaProperty.Register<PhoneFilterBar, string?>(nameof(Search), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> PlaceholderProperty = AvaloniaProperty.Register<PhoneFilterBar, string?>(nameof(Placeholder));

    public static readonly StyledProperty<ICommand?> EnterCommandProperty = AvaloniaProperty.Register<PhoneFilterBar, ICommand?>(nameof(EnterCommand));

    public static readonly StyledProperty<IList?> ChipsProperty = AvaloniaProperty.Register<PhoneFilterBar, IList?>(nameof(Chips));

    public static readonly DirectProperty<PhoneFilterBar, int> ChipCountProperty =
        AvaloniaProperty.RegisterDirect<PhoneFilterBar, int>(nameof(ChipCount), o => o.ChipCount);

    public static readonly DirectProperty<PhoneFilterBar, bool> HasChipsProperty =
        AvaloniaProperty.RegisterDirect<PhoneFilterBar, bool>(nameof(HasChips), o => o.HasChips);

    private int _chipCount;
    private bool _hasChips;

    public PhoneFilterBar()
    {
        InitializeComponent();
    }

    public string? Search { get => GetValue(SearchProperty); set => SetValue(SearchProperty, value); }
    public string? Placeholder { get => GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }
    public ICommand? EnterCommand { get => GetValue(EnterCommandProperty); set => SetValue(EnterCommandProperty, value); }
    public IList? Chips { get => GetValue(ChipsProperty); set => SetValue(ChipsProperty, value); }
    public int ChipCount { get => _chipCount; private set => SetAndRaise(ChipCountProperty, ref _chipCount, value); }
    public bool HasChips { get => _hasChips; private set => SetAndRaise(HasChipsProperty, ref _hasChips, value); }

    /// <summary>The Filters button: the page opens its filter sheet.</summary>
    public event EventHandler? FiltersRequested;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ChipsProperty) return;
        ChipCount = Chips?.Count ?? 0;
        HasChips = ChipCount > 0;
    }

    private void OnFiltersClick(object? sender, RoutedEventArgs e) => FiltersRequested?.Invoke(this, EventArgs.Empty);
}
