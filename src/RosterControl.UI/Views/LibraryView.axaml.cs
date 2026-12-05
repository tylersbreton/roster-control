using Avalonia;
using Avalonia.Controls;
using RosterControl.UI.Controls;

namespace RosterControl.UI.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();
    }

    /// <summary>Phones: search and a Filters button (the filters open in a sheet); wider: the filter bar.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ShellInfo.IsCompactProperty) return;
        var compact = ShellInfo.GetIsCompact(this);
        FilterCard.IsVisible = !compact;
        PhoneFilters.IsVisible = compact;
    }

    private void OnFiltersRequested(object? sender, EventArgs e) => FiltersSheet.IsOpen = true;
}
