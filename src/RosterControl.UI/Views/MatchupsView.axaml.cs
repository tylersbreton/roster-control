using Avalonia.Controls;
using RosterControl.UI.Controls;

namespace RosterControl.UI.Views;

public partial class MatchupsView : UserControl
{
    public MatchupsView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        ShowPicker.IsCheckedChanged += (_, _) => ApplyLayout();
    }

    /// <summary>Narrow screens: your matchups, or the champion picker to add to them (switch at the top).</summary>
    private void ApplyLayout()
    {
        var picker = Responsive.IsNarrow(this) && ShowPicker.IsChecked == true;
        PickerPane.IsVisible = !Responsive.IsNarrow(this) || picker;
        Columns.IsVisible = !picker;
    }
}
