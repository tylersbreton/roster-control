using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using RosterControl.UI.Controls;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

/// <summary>The stats table; on phones a list sorted by one stat, with the filters and a champion's stats in sheets.</summary>
public partial class ChampionStatsView : UserControl
{
    private ChampionStatsViewModel? _vm;

    public ChampionStatsView()
    {
        InitializeComponent();
        DetailSheet.Dismissed += (_, _) =>
        {
            if (_vm is not null) _vm.Detail = null;
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = DataContext as ChampionStatsViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnVmPropertyChanged;
        ApplyLayout();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChampionStatsViewModel.HasDetail)) DetailSheet.IsOpen = _vm?.HasDetail == true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (ShellInfo.IsSmallChange(change)) ApplyLayout();
    }

    private void ApplyLayout()
    {
        // Phones: the one-stat list (the table needs the width). Short screens: the table, with the filters (and the
        // level) in the sheet.
        var compact = ShellInfo.GetIsCompact(this);
        var small = ShellInfo.IsSmall(this);
        FilterCard.IsVisible = !small;
        TableCard.IsVisible = !compact;
        PhoneFilters.IsVisible = small;
        PhoneList.IsVisible = compact;
        SheetLevel.IsVisible = small && !compact;
        if (!compact && _vm is not null) _vm.Detail = null;
    }

    private void OnFiltersRequested(object? sender, EventArgs e) => FiltersSheet.IsOpen = true;
}
