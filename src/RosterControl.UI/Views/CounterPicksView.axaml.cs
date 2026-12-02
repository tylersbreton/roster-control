using Avalonia.Controls;

namespace RosterControl.UI.Views;

public partial class CounterPicksView : UserControl
{
    public CounterPicksView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        ShowPicker.IsCheckedChanged += (_, _) => ApplyLayout();
    }

    /// <summary>Narrow screens: your ranked picks, or the enemy picker (switch at the top).</summary>
    private void ApplyLayout() => Controls.Responsive.ApplyPanes(this, ShowPicker.IsChecked == true, MainPane, PickerPane);
}
