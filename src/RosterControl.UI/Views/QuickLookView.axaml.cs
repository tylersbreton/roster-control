using Avalonia.Controls;
using Avalonia.Threading;

namespace RosterControl.UI.Views;

/// <summary>Quick look's content, shared by the desktop's always-on-top window and the sheet on phones and tablets.</summary>
public partial class QuickLookView : UserControl
{
    public QuickLookView()
    {
        InitializeComponent();
    }

    public void FocusSearch() => Dispatcher.UIThread.Post(() =>
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }, DispatcherPriority.Input);
}
