using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RosterControl.UI.Services;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class RostersView : UserControl
{
    private const double MinColumnWidth = 198;
    private const double MaxColumnWidth = 300;
    private const double ColumnGap = 12;
    private RostersViewModel? _vm;

    public static readonly DirectProperty<RostersView, bool> IsNarrowLayoutProperty =
        AvaloniaProperty.RegisterDirect<RostersView, bool>(nameof(IsNarrowLayout), o => o.IsNarrowLayout);

    private bool _isNarrowLayout;

    /// <summary>The groups fill the page and the pool is a sheet ("Add champions"); view options are in a menu.</summary>
    public bool IsNarrowLayout { get => _isNarrowLayout; private set => SetAndRaise(IsNarrowLayoutProperty, ref _isNarrowLayout, value); }

    /// <summary>The roster image: saved on desktop, shared (share sheet) on phones and tablets.</summary>
    public static string ImageMenuText => Services.DeviceInfo.IsTouch ? L.T("Share as image") : L.T("Save as image…");

    public RostersView()
    {
        InitializeComponent();
        // Touch: the selection bar floats over the groups' bottom edge; the groups end above it instead of moving down.
        Classes.Set("touch", DeviceInfo.IsTouch);
        SelectionBar.SizeChanged += (_, _) => KeepClearOfSelectionBar();
        SelectionBar.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty) KeepClearOfSelectionBar();
        };
        GroupsScroller.SizeChanged += (_, _) => UpdateColumnWidth();
        HeaderGrid.SizeChanged += (_, _) => UpdateHeaderExtras();
        SizeChanged += (_, _) => ApplyNarrow();
        PoolSheet.Dismissed += (_, _) =>
        {
            if (_vm is not null) _vm.ShowPool = false;
        };
        // A context menu gets its data context only once it's open, but its items are built while it opens: note which
        // champion the menu is for as the request starts (tunnelling, before the menu's own handler opens it).
        AddHandler(ContextRequestedEvent, (_, e) =>
        {
            var owner = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => c.ContextMenu is not null);
            _menuContext = owner?.DataContext;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void KeepClearOfSelectionBar()
    {
        if (!DeviceInfo.IsTouch) return;
        var bottom = SelectionBar.IsVisible ? SelectionBar.Bounds.Height + 8 : 0;
        if (Math.Abs(GroupsScroller.Margin.Bottom - bottom) <= 0.5) return;
        GroupsScroller.Margin = new Thickness(0, 0, 0, bottom);
        // The bar now covers the bottom of the groups: if the card just tapped is under it, scroll it clear so the next
        // tap reaches it (after this layout pass, once the groups have their new height).
        if (bottom > 0 && _vm?.SelectionAnchor is { } anchor)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                var card = GroupsScroller.GetVisualDescendants().OfType<Border>()
                    .FirstOrDefault(b => b.Classes.Contains("rostercard") && ReferenceEquals(b.DataContext, anchor) && b.IsEffectivelyVisible);
                card?.BringIntoView();
            }, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>What the context menu being opened is for (see the constructor).</summary>
    private object? _menuContext;

    private object? MenuContext(ContextMenu menu) => menu.DataContext ?? _menuContext;

    private bool? _narrow;

    /// <summary>
    /// Narrow screens: the groups stacked top to bottom, each as wide as the screen, scrolling with the page; the pool opens
    /// in a sheet ("Add champions": a bottom sheet on phones, a card on tablets).
    /// </summary>
    private void ApplyNarrow()
    {
        var narrow = Controls.Responsive.IsNarrow(this);
        IsNarrowLayout = narrow;
        NewGroupButton.Classes.Set("primary", !narrow);
        PoolSheet.Collapsed = narrow;
        if (_vm is not null)
        {
            _vm.IsNarrow = narrow;
            PoolSheet.IsOpen = narrow && _vm.ShowPool;
        }
        if (_narrow == narrow) return;
        _narrow = narrow;
        GroupsScroller.HorizontalScrollBarVisibility = narrow ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        // Narrow: the groups grow to their full height, and the page around them scrolls (GroupsArea, a PageScroll).
        GroupsScroller.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        if (GroupsScroller.Content is ItemsControl groups)
            groups.ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Orientation = narrow ? Orientation.Vertical : Orientation.Horizontal, Spacing = 12 });
        UpdateColumnWidth();
    }

    private double _extrasWidth;

    /// <summary>Shows the priority legend only when it fits next to the title and buttons.</summary>
    private void UpdateHeaderExtras()
    {
        if (HeaderExtras.IsVisible)
        {
            HeaderExtras.Measure(Size.Infinity);
            _extrasWidth = Math.Max(_extrasWidth, HeaderExtras.DesiredSize.Width);
        }
        var available = HeaderGrid.Bounds.Width - HeaderTitle.DesiredSize.Width - HeaderActions.DesiredSize.Width - 8;
        HeaderExtras.IsVisible = _extrasWidth <= available;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.Groups.CollectionChanged -= OnGroupsChanged;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = DataContext as RostersViewModel;
        if (_vm is not null)
        {
            _vm.Groups.CollectionChanged += OnGroupsChanged;
            _vm.PropertyChanged += OnVmPropertyChanged;
        }
        ApplyNarrow();
        UpdateColumnWidth();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Switched, renamed or created a roster: close the roster menu.
        if (e.PropertyName == nameof(RostersViewModel.RosterName)) RosterSwitcher.Flyout?.Hide();
        if (e.PropertyName == nameof(RostersViewModel.ShowPool)) ApplyNarrow();
    }

    // ── Save the roster as an image ────────────────────────────────────────────────────────────────

    private async void OnExportImageClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm) return;
        try
        {
            ExportImageButton.IsEnabled = false;
            using var bitmap = await Controls.RosterImage.RenderAsync(Controls.RosterImage.Build(vm), ExportHost, TimeSpan.FromSeconds(4));
            var safeName = string.Concat(vm.RosterName.Split(Path.GetInvalidFileNameChars()));
            var saved = await vm.Shell.SaveFileAsync(L.T("Save roster image"), L.F("Roster - {0}.png", safeName), "png", L.T("PNG image"), path =>
            {
                bitmap.Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                return Task.CompletedTask;
            });
            if (saved is null) return;
            if (saved.Path is { } savedPath)
                vm.Shell.ShowToast(L.F("Saved {0}", saved.Name), ToastKind.Success, L.T("Open"), () =>
                {
                    vm.Shell.Launcher.OpenFile(savedPath);
                    return Task.CompletedTask;
                });
            else
                vm.Shell.ShowToast(L.F("Shared {0}", saved.Name), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Roster image export failed");
            vm.Shell.ShowToast(L.T("Couldn't save the image: ") + ex.Message, ToastKind.Error);
        }
        finally
        {
            ExportImageButton.IsEnabled = true;
        }
    }

    /// <summary>For tests: renders the roster image without asking where to save it.</summary>
    public Task<Avalonia.Media.Imaging.RenderTargetBitmap> RenderImageAsync() =>
        Controls.RosterImage.RenderAsync(Controls.RosterImage.Build(_vm!), ExportHost, TimeSpan.FromSeconds(8));

    // ── Selection bar menus (one entry per group) ──────────────────────────────────────────────────

    private void OnMoveSelectionMenuOpening(object? sender, EventArgs e) => FillGroupMenu(sender as MenuFlyout, _vm, copy: false);

    private void OnCopySelectionMenuOpening(object? sender, EventArgs e) => FillGroupMenu(sender as MenuFlyout, _vm, copy: true);

    /// <summary>Fills a "Move to" or "Copy to" menu with the groups (also used by the selection toolbar).</summary>
    internal static void FillGroupMenu(MenuFlyout? menu, RostersViewModel? vm, bool copy)
    {
        if (menu is null || vm is null) return;
        var items = vm.Groups.Select(group => (object)MenuItem(group.Name, null, () =>
        {
            if (copy) vm.CopySelectionCommand.Execute(group);
            else vm.MoveSelectionCommand.Execute(group);
        })).ToList();
        menu.ItemsSource = items;
    }

    private void OnGroupsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => UpdateColumnWidth();

    /// <summary>
    /// Groups share the available width; below the minimum width the board scrolls horizontally. Stacked (narrow), each
    /// group is as wide as the board.
    /// </summary>
    private void UpdateColumnWidth()
    {
        if (_vm is null) return;
        var available = GroupsScroller.Bounds.Width;
        if (_narrow == true)
        {
            if (available > 0) _vm.ColumnWidth = Math.Floor(available);
            return;
        }
        var count = Math.Max(1, _vm.Groups.Count);
        if (available <= 0) return;
        var width = Math.Floor((available - ColumnGap * (count - 1) - 1) / count);
        _vm.ColumnWidth = Math.Clamp(width, MinColumnWidth, MaxColumnWidth);
    }

    // ── Right-click menus (built when opened, one entry per roster group) ─────────────────────────

    private void OnPoolTileMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || MenuContext(menu) is not ChampionTileViewModel tile || _vm is not { } vm) return;
        var items = new List<Control>
        {
            Primary(MenuItem(L.T("Open"), "book-open", () => vm.OpenChampionCommand.Execute(tile))),
            new Separator(),
        };
        foreach (var group in vm.Groups)
        {
            var contains = group.Entries.Any(x => x.ChampionId == tile.Id);
            var item = MenuItem(contains ? L.F("Already in {0}", group.Name) : L.F("Add to {0}", group.Name), "plus", () => vm.AddToGroup(tile.Champion, group));
            item.IsEnabled = !contains;
            items.Add(item);
        }
        menu.ItemsSource = items;
    }

    private void OnCardMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || MenuContext(menu) is not RosterEntryViewModel entry || _vm is not { } vm) return;
        // The current priority is checked; quick look is a sheet on touch screens, not an always-on-top window.
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.CommandParameter is Core.Model.ChampionPriority priority)
                item.Icon = priority == entry.Priority ? Icon("check") : null;
            else if (ReferenceEquals(item.Command, entry.QuickLookCommand))
                item.Header = DeviceInfo.IsTouch ? L.T("Quick look") : L.T("Quick look (always on top)");
        }
        // Remove the submenus added last time, then rebuild them for the current groups.
        foreach (var old in menu.Items.OfType<Control>().Where(c => Equals(c.Tag, "dynamic")).ToList()) menu.Items.Remove(old);
        var others = vm.Groups.Where(g => !ReferenceEquals(g, entry.Group)).ToList();
        if (others.Count == 0) return;
        var move = new MenuItem { Header = L.T("Move to"), Tag = "dynamic", Icon = Icon("move") };
        var copy = new MenuItem { Header = L.T("Copy to"), Tag = "dynamic", Icon = Icon("copy") };
        foreach (var group in others)
        {
            move.Items.Add(MenuItem(group.Name, null, () => vm.MoveOrCopy(entry, group, copy: false)));
            copy.Items.Add(MenuItem(group.Name, null, () => vm.MoveOrCopy(entry, group, copy: true)));
        }
        var index = Math.Max(0, menu.Items.Count - 2); // just above "Remove from group"
        menu.Items.Insert(index, new Separator { Tag = "dynamic" });
        menu.Items.Insert(index, copy);
        menu.Items.Insert(index, move);
    }

    /// <summary>The menu's main action: the button in a touch screen's action sheet header.</summary>
    private static MenuItem Primary(MenuItem item)
    {
        item.Classes.Add("primary");
        return item;
    }

    private static MenuItem MenuItem(string header, string? icon, Action action) => new()
    {
        Header = header,
        Icon = icon is null ? null : Icon(icon),
        Command = new CommunityToolkit.Mvvm.Input.RelayCommand(action),
    };

    private static Controls.LucideIcon Icon(string kind) => new() { Kind = kind };

    // ── Hover tracking for keyboard shortcuts (1–5 rate, Delete removes) ──────────────────────────

    private void OnCardPointerEntered(object? sender, PointerEventArgs e)
    {
        if (_vm is null || (sender as Control)?.DataContext is not RosterEntryViewModel entry) return;
        _vm.HoveredEntry = entry;
        _ = entry.LoadPreviewAsync(); // ready by the time the tooltip shows
    }

    private void OnCardPointerExited(object? sender, PointerEventArgs e)
    {
        if (_vm is not null && (sender as Control)?.DataContext is RosterEntryViewModel entry && ReferenceEquals(_vm.HoveredEntry, entry)) _vm.HoveredEntry = null;
    }

    private void OnPoolCheckBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is not null) _vm.PoolCheck = null;
    }

    private void OnGroupNameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is RosterGroupViewModel g) g.BeginRenameCommand.Execute(null);
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if ((sender as Control)?.DataContext is not RosterGroupViewModel g) return;
        if (e.Key == Key.Enter)
        {
            g.CommitRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            g.CancelRenameCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is RosterGroupViewModel { IsEditing: true } g) g.CommitRenameCommand.Execute(null);
    }

    private void OnRenameAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not TextBox box) return;
        box.PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty && box.IsVisible)
                Dispatcher.UIThread.Post(() =>
                {
                    box.Focus();
                    box.SelectAll();
                }, DispatcherPriority.Input);
        };
        if (box.IsVisible) Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }
}
