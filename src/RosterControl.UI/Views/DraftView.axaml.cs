using Avalonia.Controls;

namespace RosterControl.UI.Views;

public partial class DraftView : UserControl
{
    public DraftView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        ShowPicker.IsCheckedChanged += (_, _) => ApplyLayout();
    }

    /// <summary>Narrow screens: the draft and your options, or the champion picker (switch at the top).</summary>
    private void ApplyLayout() => Controls.Responsive.ApplyPanes(this, ShowPicker.IsChecked == true, MainPane, PickerPane);
}
