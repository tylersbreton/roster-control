using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RosterControl.UI.Services;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class TierListsView : UserControl
{
    private TierListsViewModel? _vm;

    public static readonly DirectProperty<TierListsView, bool> IsNarrowLayoutProperty =
        AvaloniaProperty.RegisterDirect<TierListsView, bool>(nameof(IsNarrowLayout), o => o.IsNarrowLayout);

    private bool _isNarrowLayout;

    /// <summary>The tiers fill the page and the pool is a sheet ("Add champions").</summary>
    public bool IsNarrowLayout { get => _isNarrowLayout; private set => SetAndRaise(IsNarrowLayoutProperty, ref _isNarrowLayout, value); }

    /// <summary>The image: saved on desktop, shared (share sheet) on phones and tablets.</summary>
    public static string ImageMenuText => DeviceInfo.IsTouch ? L.T("Share as image") : L.T("Save as image…");

    public TierListsView()
    {
        InitializeComponent();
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
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private object? _menuContext;

    private object? MenuContext(ContextMenu menu) => menu.DataContext ?? _menuContext;

    private void ApplyNarrow()
    {
        var narrow = Controls.Responsive.IsNarrow(this);
        IsNarrowLayout = narrow;
        AddTierButton.IsVisible = !narrow;
        PoolSheet.Collapsed = narrow;
        if (_vm is null) return;
        _vm.IsNarrow = narrow;
        PoolSheet.IsOpen = narrow && _vm.ShowPool;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = DataContext as TierListsViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnVmPropertyChanged;
        ApplyNarrow();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Switched, created or renamed a list: close the list menu.
        if (e.PropertyName is nameof(TierListsViewModel.CurrentId) or nameof(TierListsViewModel.ListName) or nameof(TierListsViewModel.ListRole))
            ListSwitcher.Flyout?.Hide();
        if (e.PropertyName == nameof(TierListsViewModel.ShowPool)) ApplyNarrow();
    }

    // ── Menus ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A pool champion: open it, or rank it in a tier (moving it if it's in another).</summary>
    private void OnPoolTileMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || MenuContext(menu) is not ChampionTileViewModel tile || _vm is not { } vm) return;
        var items = new List<Control> { Primary(MenuItem(L.T("Open"), "book-open", () => vm.OpenChampion(tile.Id))) };
        if (vm.HasList)
        {
            items.Add(new Separator());
            var current = vm.RowOf(tile.Id);
            foreach (var row in vm.Tiers)
            {
                var here = ReferenceEquals(row, current);
                var item = MenuItem(here ? L.F("Already in {0}", row.Name) : current is null ? L.F("Add to {0}", row.Name) : L.F("Move to {0}", row.Name),
                    "plus", () => vm.Place(tile.Champion, row));
                item.IsEnabled = !here;
                items.Add(item);
            }
        }
        menu.ItemsSource = items;
    }

    /// <summary>A ranked champion: open it, move it to another tier, or take it out.</summary>
    private void OnTierChampionMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || MenuContext(menu) is not TierChampionViewModel champion || _vm is not { } vm) return;
        var items = new List<Control> { Primary(MenuItem(L.T("Open"), "book-open", () => vm.OpenChampion(champion.Id))) };
        var others = vm.Tiers.Where(r => !ReferenceEquals(r, champion.Row)).ToList();
        if (others.Count > 0)
        {
            var move = new MenuItem { Header = L.T("Move to"), Icon = Icon("move") };
            foreach (var row in others) move.Items.Add(MenuItem(row.Name, null, () => vm.Place(champion.Champion, row)));
            items.Add(move);
        }
        items.Add(new Separator());
        items.Add(MenuItem(L.F("Remove from {0}", champion.Row.Name), "x", () => vm.Remove(champion)));
        menu.ItemsSource = items;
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

    // ── Renaming a tier in place ───────────────────────────────────────────────────────────────────

    private void OnTierNameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as Control)?.DataContext is TierRowViewModel row) row.BeginRenameCommand.Execute(null);
    }

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if ((sender as Control)?.DataContext is not TierRowViewModel row) return;
        if (e.Key == Key.Enter)
        {
            row.CommitRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            row.CancelRenameCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is TierRowViewModel { IsEditing: true } row) row.CommitRenameCommand.Execute(null);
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

    // ── Save as an image ─────────────────────────────────────────────────────────────────────────

    private async void OnSaveImageClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm) return;
        try
        {
            SaveImageButton.IsEnabled = false;
            using var bitmap = await RenderImageAsync(TimeSpan.FromSeconds(4));
            var safeName = string.Concat(vm.ListName.Split(Path.GetInvalidFileNameChars()));
            var saved = await vm.Shell.SaveFileAsync(L.T("Save tier list image"), L.F("Tier list - {0}.png", safeName), "png", L.T("PNG image"), path =>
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
            Serilog.Log.Error(ex, "Tier list image export failed");
            vm.Shell.ShowToast(L.T("Couldn't save the image: ") + ex.Message, ToastKind.Error);
        }
        finally
        {
            SaveImageButton.IsEnabled = true;
        }
    }

    /// <summary>Renders the list as an image (also used by the tests, without asking where to save it).</summary>
    public Task<Avalonia.Media.Imaging.RenderTargetBitmap> RenderImageAsync(TimeSpan? timeout = null) =>
        Controls.RosterImage.RenderAsync(Controls.TierListImage.Build(_vm!), ExportHost, timeout ?? TimeSpan.FromSeconds(8));
}
