using Avalonia.Controls;
using RosterControl.UI.Services;

namespace RosterControl.UI.Views;

public partial class LastGameCard : UserControl
{
    public LastGameCard() => InitializeComponent();

    /// <summary>"Share as image" on touch screens, "Save as image…" elsewhere.</summary>
    public static string ShareText => DeviceInfo.IsTouch ? L.T("Share as image") : L.T("Save as image…");
}
