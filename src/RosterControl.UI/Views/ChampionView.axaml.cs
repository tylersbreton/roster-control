using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class ChampionView : UserControl
{
    public ChampionView()
    {
        InitializeComponent();
        // Narrow screens scroll the tabs sideways: the chosen one (a page opened on its Meta tab, say) is scrolled into
        // view, once it has been laid out (a page's tab is chosen before the page is shown).
        AddHandler(ToggleButton.IsCheckedChangedEvent, (_, e) =>
        {
            if (e.Source is RadioButton { IsChecked: true } tab && tab.Classes.Contains("tab")) ShowTab(tab);
        });
        Loaded += (_, _) =>
        {
            foreach (var tab in this.GetVisualDescendants().OfType<RadioButton>())
                if (tab.IsChecked == true && tab.Classes.Contains("tab")) ShowTab(tab);
        };
    }

    private static void ShowTab(RadioButton tab)
    {
        Dispatcher.UIThread.Post(() => tab.BringIntoView(), DispatcherPriority.Background);
    }

    private void OnTagKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is ChampionDetailViewModel vm)
        {
            vm.AddTagCommand.Execute(null);
            e.Handled = true;
        }
    }
}
