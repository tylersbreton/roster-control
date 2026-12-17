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

    /// <summary>Phones and short screens: search and a Filters button (the filters open in a sheet); otherwise the filter bar.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (!ShellInfo.IsSmallChange(change)) return;
        var compact = ShellInfo.IsSmall(this);
        FilterCard.IsVisible = !compact;
        PhoneFilters.IsVisible = compact;
    }

    private void OnFiltersRequested(object? sender, EventArgs e) => FiltersSheet.IsOpen = true;
}
