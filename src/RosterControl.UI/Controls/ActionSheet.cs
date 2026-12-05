using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RosterControl.UI.Controls;

/// <summary>
/// Touch screens show a control's context menu (long press) as an iOS-style action sheet instead of a desktop popup
/// menu: a card from the bottom with a header naming what it's for, the main action as a button beside the close button,
/// and the rest as rows in rounded groups (see <see cref="Views.ActionSheetView"/>). The header comes from these
/// attached properties on the control that has the menu; the rows from its <see cref="ContextMenu"/>'s items: a
/// <see cref="Separator"/> starts a new group, a <see cref="MenuItem"/> with items opens a sub-list, and the classes
/// <c>primary</c> (the header button) and <c>destructive</c> (red) mark items.
/// </summary>
public static class ActionSheet
{
    public static readonly AttachedProperty<string?> TitleProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Title", typeof(ActionSheet));
    public static readonly AttachedProperty<string?> SubtitleProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Subtitle", typeof(ActionSheet));
    public static readonly AttachedProperty<string?> ImageProperty = AvaloniaProperty.RegisterAttached<Control, string?>("Image", typeof(ActionSheet));

    public static string? GetTitle(Control c) => c.GetValue(TitleProperty);
    public static void SetTitle(Control c, string? v) => c.SetValue(TitleProperty, v);
    public static string? GetSubtitle(Control c) => c.GetValue(SubtitleProperty);
    public static void SetSubtitle(Control c, string? v) => c.SetValue(SubtitleProperty, v);
    public static string? GetImage(Control c) => c.GetValue(ImageProperty);
    public static void SetImage(Control c, string? v) => c.SetValue(ImageProperty, v);

    /// <summary>The sheet for a context menu that's opening (its items already filled in by its Opening handlers).</summary>
    public static ActionSheetModel FromMenu(ContextMenu menu, Control? owner)
    {
        var items = menu.ItemsSource?.Cast<object>() ?? menu.Items.Cast<object>();
        var groups = ToGroups(items, out var primary);
        return new ActionSheetModel(
            owner is null ? null : GetTitle(owner),
            owner is null ? null : GetSubtitle(owner),
            owner is null ? null : GetImage(owner),
            primary,
            groups);
    }

    private static List<ActionSheetGroup> ToGroups(IEnumerable<object?> items, out ActionSheetAction? primary)
    {
        primary = null;
        var groups = new List<ActionSheetGroup>();
        var current = new List<ActionSheetAction>();
        foreach (var item in items)
        {
            switch (item)
            {
                case Separator:
                    if (current.Count > 0) groups.Add(new ActionSheetGroup(current));
                    current = [];
                    break;
                case MenuItem { IsVisible: true } menuItem:
                    var action = ToAction(menuItem);
                    if (menuItem.Classes.Contains("primary") && primary is null) primary = action;
                    else current.Add(action);
                    break;
            }
        }
        if (current.Count > 0) groups.Add(new ActionSheetGroup(current));
        return groups;
    }

    private static ActionSheetAction ToAction(MenuItem item)
    {
        var header = item.Header as string ?? item.Header?.ToString() ?? "";
        var icon = item.Icon as LucideIcon;
        var children = item.Items.Count > 0 ? ToGroups(item.Items.Cast<object?>(), out _) : null;
        var destructive = item.Classes.Contains("destructive") || icon?.Kind == "trash-2";
        // An icon's own colour (good/bad thumbs) is kept; otherwise the row's text colour applies.
        var iconBrush = icon is not null && icon.IsSet(LucideIcon.ForegroundProperty) && !destructive ? icon.Foreground : null;
        var command = item.Command;
        var parameter = item.CommandParameter;
        var enabled = item.IsEnabled && (children is not null || command?.CanExecute(parameter) != false);
        return new ActionSheetAction(header, icon?.Kind, iconBrush, enabled, destructive, command, parameter, children);
    }
}

/// <summary>A row of the action sheet (or the header's button).</summary>
public sealed record ActionSheetAction(
    string Header, string? IconKind, IBrush? IconBrush, bool IsEnabled, bool IsDestructive,
    ICommand? Command, object? Parameter, IReadOnlyList<ActionSheetGroup>? Children)
{
    public bool HasIcon => IconKind is not null;
    public bool HasIconBrush => IconBrush is not null;
    public bool HasChildren => Children is not null;
}

/// <summary>Rows shown together in one rounded group.</summary>
public sealed record ActionSheetGroup(IReadOnlyList<ActionSheetAction> Actions);

/// <summary>An open action sheet: its header, its rows, and the sub-list being shown (e.g. "Move to").</summary>
public sealed partial class ActionSheetModel : ObservableObject
{
    private readonly Stack<(string? Title, IReadOnlyList<ActionSheetGroup> Groups)> _back = new();

    public ActionSheetModel(string? title, string? subtitle, string? image, ActionSheetAction? primary, IReadOnlyList<ActionSheetGroup> groups)
    {
        Title = title;
        Subtitle = subtitle;
        Image = image;
        Primary = primary;
        _groups = groups;
    }

    public string? Title { get; }
    public string? Subtitle { get; }
    public string? Image { get; }
    public ActionSheetAction? Primary { get; }
    public bool HasTitle => !string.IsNullOrEmpty(Title);
    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);
    public bool HasImage => !string.IsNullOrEmpty(Image);
    public bool HasPrimary => Primary is { IsEnabled: true };

    /// <summary>The rows shown now: the menu's, or a sub-list's.</summary>
    [ObservableProperty]
    private IReadOnlyList<ActionSheetGroup> _groups;

    /// <summary>The sub-list shown (e.g. "Move to"), with a back row; null on the main list.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InSubList))]
    private string? _subListTitle;

    public bool InSubList => SubListTitle is not null;

    /// <summary>Raised when the sheet should close (a row was chosen, or closed).</summary>
    public event EventHandler? Closed;

    [RelayCommand]
    private void Choose(ActionSheetAction? action)
    {
        if (action is not { IsEnabled: true }) return;
        if (action.Children is { } children)
        {
            _back.Push((SubListTitle, Groups));
            SubListTitle = action.Header;
            Groups = children;
            return;
        }
        Close();
        // After the sheet has gone, so a dialog or page the action opens isn't under it.
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (action.Command?.CanExecute(action.Parameter) == true) action.Command.Execute(action.Parameter);
        });
    }

    [RelayCommand]
    private void Back()
    {
        if (_back.Count == 0) return;
        (SubListTitle, Groups) = _back.Pop();
    }

    [RelayCommand]
    public void Close() => Closed?.Invoke(this, EventArgs.Empty);
}
