using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using RosterControl.Core.Localization;
using RosterControl.UI.ViewModels;

namespace RosterControl.Desktop.Services;

/// <summary>
/// The Mac's menu bar (Apple's guidelines: every app has one): the app menu (About, Settings… ⌘,; macOS adds Hide and
/// Quit), Edit, View, Go and Window. Items with a shortcut go through the same handling as the keys themselves
/// (<see cref="MainWindowViewModel.HandleShortcut"/>), since a Mac's menu bar receives those keys first. Built in the
/// app's language when the window opens and again after a language change.
/// </summary>
public static class MacMenu
{
    public static void Attach(Window window, MainWindowViewModel vm)
    {
        void Build()
        {
            if (Application.Current is { } app) NativeMenu.SetMenu(app, AppMenu(vm));
            NativeMenu.SetMenu(window, WindowMenu(window, vm));
        }
        Build();
        UI.Services.Localizer.Instance.LanguageChanged += (_, _) => Build();
    }

    private static NativeMenu AppMenu(MainWindowViewModel vm) =>
    [
        Item(L.T("About Roster Control"), () => _ = vm.NavigateAsync(Section.Settings)),
        new NativeMenuItemSeparator(),
        Item(L.T("Settings…"), () => _ = vm.NavigateAsync(Section.Settings), Cmd(Key.OemComma)),
    ];

    private static NativeMenu WindowMenu(Window window, MainWindowViewModel vm)
    {
        var typing = () => window.FocusManager?.GetFocusedElement() is TextBox;
        TextBox? Box() => window.FocusManager?.GetFocusedElement() as TextBox;
        // A key the menu bar took: the text box, when typing, else the app's own handling of that key.
        void Shortcut(Key key, KeyModifiers modifiers) => vm.HandleShortcut(key, modifiers, typing());

        return
        [
            Menu(L.T("Edit"),
            [
                Item(L.T("Undo"), () => { if (Box() is { } b) b.Undo(); else Shortcut(Key.Z, KeyModifiers.Meta); }, Cmd(Key.Z)),
                Item(L.T("Redo"), () => Box()?.Redo(), Cmd(Key.Z, KeyModifiers.Shift)),
                new NativeMenuItemSeparator(),
                Item(L.T("Cut"), () => Box()?.Cut(), Cmd(Key.X)),
                Item(L.T("Copy"), () =>
                {
                    if (window.FocusManager?.GetFocusedElement() is SelectableTextBlock text) text.Copy();
                    else Box()?.Copy();
                }, Cmd(Key.C)),
                Item(L.T("Paste"), () => Box()?.Paste(), Cmd(Key.V)),
                Item(L.T("Select All"), () => { if (Box() is { } b) b.SelectAll(); else Shortcut(Key.A, KeyModifiers.Meta); }, Cmd(Key.A)),
            ]),
            Menu(L.T("View"),
            [
                Item(L.T("Search"), () => Shortcut(Key.K, KeyModifiers.Meta), Cmd(Key.K)),
                new NativeMenuItemSeparator(),
                Item(L.T("Zoom in"), () => Shortcut(Key.OemPlus, KeyModifiers.Meta), Cmd(Key.OemPlus)),
                Item(L.T("Zoom out"), () => Shortcut(Key.OemMinus, KeyModifiers.Meta), Cmd(Key.OemMinus)),
                Item(L.T("Reset zoom"), () => Shortcut(Key.D0, KeyModifiers.Meta), Cmd(Key.D0)),
                new NativeMenuItemSeparator(),
                Item(L.T("Enter Full Screen"), () => window.WindowState = window.WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen,
                    new KeyGesture(Key.F, KeyModifiers.Control | KeyModifiers.Meta)),
            ]),
            Menu(L.T("Go"),
            [
                Item(L.T("Back"), () => Shortcut(Key.OemOpenBrackets, KeyModifiers.Meta), Cmd(Key.OemOpenBrackets)),
                new NativeMenuItemSeparator(),
                Page(L.T("Rosters"), Key.D1),
                Page(L.T("Champions"), Key.D2),
                Page(L.T("Counter Picks"), Key.D3),
                Page(L.T("Draft"), Key.D9),
                Page(L.T("Items"), Key.D5),
                Page(L.T("Runes"), Key.D6),
                Page(L.T("Champion stats"), Key.D7),
                Page(L.T("Random pick"), Key.D8),
                Page(L.T("Settings"), Key.D4),
            ]),
            Menu(L.T("Window"),
            [
                Item(L.T("Minimize"), () => window.WindowState = WindowState.Minimized, Cmd(Key.M)),
                Item(L.T("Zoom"), () => window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized),
                new NativeMenuItemSeparator(),
                Item(L.T("Quick look"), () => vm.OpenQuickLook()),
            ]),
        ];

        NativeMenuItem Page(string name, Key key) => Item(name, () => Shortcut(key, KeyModifiers.Meta), Cmd(key));
    }

    private static KeyGesture Cmd(Key key, KeyModifiers more = KeyModifiers.None) => new(key, KeyModifiers.Meta | more);

    private static NativeMenuItem Menu(string header, NativeMenu items) => new(header) { Menu = items };

    private static NativeMenuItem Item(string header, Action click, KeyGesture? gesture = null)
    {
        var item = new NativeMenuItem(header) { Gesture = gesture };
        item.Click += (_, _) => click();
        return item;
    }
}
