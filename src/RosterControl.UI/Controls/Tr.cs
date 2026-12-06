using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using RosterControl.UI.Services;

namespace RosterControl.UI.Controls;

/// <summary>
/// Translated texts in XAML, written in English: <c>l:Tr.Text="What's new"</c> instead of <c>Text="What's new"</c>.
/// Each attached property binds the control's own property to the translation (<see cref="Localizer"/>), which follows
/// language changes. Plain strings, so any text works (apostrophes, commas, braces) without markup-extension quoting.
/// </summary>
public sealed class Tr
{
    /// <summary>TextBlock/SelectableTextBlock/Run Text.</summary>
    public static readonly AttachedProperty<string?> TextProperty = AvaloniaProperty.RegisterAttached<Tr, AvaloniaObject, string?>("Text");
    /// <summary>ToolTip.Tip.</summary>
    public static readonly AttachedProperty<string?> TipProperty = AvaloniaProperty.RegisterAttached<Tr, AvaloniaObject, string?>("Tip");
    /// <summary>MenuItem, Expander, TabItem and other headers.</summary>
    public static readonly AttachedProperty<string?> HeaderProperty = AvaloniaProperty.RegisterAttached<Tr, AvaloniaObject, string?>("Header");
    /// <summary>A button's, check box's or other content control's text.</summary>
    public static readonly AttachedProperty<string?> ContentProperty = AvaloniaProperty.RegisterAttached<Tr, AvaloniaObject, string?>("Content");
    /// <summary>A text box's or combo box's placeholder; the phone filter bar's.</summary>
    public static readonly AttachedProperty<string?> PlaceholderProperty = AvaloniaProperty.RegisterAttached<Tr, AvaloniaObject, string?>("Placeholder");
    /// <summary>A sheet's or window's title.</summary>
    public static readonly AttachedProperty<string?> TitleProperty = AvaloniaProperty.RegisterAttached<Tr, AvaloniaObject, string?>("Title");
    /// <summary>The accessible name read by screen readers (AutomationProperties.Name).</summary>
    public static readonly AttachedProperty<string?> NameProperty = AvaloniaProperty.RegisterAttached<Tr, AvaloniaObject, string?>("Name");

    static Tr()
    {
        TextProperty.Changed.AddClassHandler<AvaloniaObject>((o, e) => Bind(o, o switch
        {
            TextBlock => TextBlock.TextProperty,
            Run => Run.TextProperty,
            _ => null,
        }, e.NewValue as string, "Text"));
        TipProperty.Changed.AddClassHandler<AvaloniaObject>((o, e) => Bind(o, ToolTip.TipProperty, e.NewValue as string, "Tip"));
        HeaderProperty.Changed.AddClassHandler<AvaloniaObject>((o, e) => Bind(o, o switch
        {
            MenuItem => MenuItem.HeaderProperty,
            HeaderedContentControl => HeaderedContentControl.HeaderProperty,
            HeaderedItemsControl => HeaderedItemsControl.HeaderProperty,
            HeaderedSelectingItemsControl => HeaderedSelectingItemsControl.HeaderProperty,
            _ => null,
        }, e.NewValue as string, "Header"));
        ContentProperty.Changed.AddClassHandler<AvaloniaObject>((o, e) => Bind(o, o is ContentControl ? ContentControl.ContentProperty : null, e.NewValue as string, "Content"));
        PlaceholderProperty.Changed.AddClassHandler<AvaloniaObject>((o, e) => Bind(o, o switch
        {
            TextBox => TextBox.PlaceholderTextProperty,
            ComboBox => ComboBox.PlaceholderTextProperty,
            Views.PhoneFilterBar => Views.PhoneFilterBar.PlaceholderProperty,
            NotesEditor => NotesEditor.PlaceholderTextProperty,
            _ => null,
        }, e.NewValue as string, "Placeholder"));
        TitleProperty.Changed.AddClassHandler<AvaloniaObject>((o, e) => Bind(o, o switch
        {
            Sheet => Sheet.TitleProperty,
            Window => Window.TitleProperty,
            _ => null,
        }, e.NewValue as string, "Title"));
        NameProperty.Changed.AddClassHandler<AvaloniaObject>((o, e) => Bind(o, AutomationProperties.NameProperty, e.NewValue as string, "Name"));
    }

    private static void Bind(AvaloniaObject target, AvaloniaProperty? property, string? english, string what)
    {
        if (property is null) throw new InvalidOperationException($"Tr.{what} isn't supported on {target.GetType().Name}.");
        if (english is null) target.ClearValue(property);
        else target.Bind(property, Localizer.Instance.Observe(english));
    }

    public static string? GetText(AvaloniaObject o) => o.GetValue(TextProperty);
    public static void SetText(AvaloniaObject o, string? v) => o.SetValue(TextProperty, v);
    public static string? GetTip(AvaloniaObject o) => o.GetValue(TipProperty);
    public static void SetTip(AvaloniaObject o, string? v) => o.SetValue(TipProperty, v);
    public static string? GetHeader(AvaloniaObject o) => o.GetValue(HeaderProperty);
    public static void SetHeader(AvaloniaObject o, string? v) => o.SetValue(HeaderProperty, v);
    public static string? GetContent(AvaloniaObject o) => o.GetValue(ContentProperty);
    public static void SetContent(AvaloniaObject o, string? v) => o.SetValue(ContentProperty, v);
    public static string? GetPlaceholder(AvaloniaObject o) => o.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(AvaloniaObject o, string? v) => o.SetValue(PlaceholderProperty, v);
    public static string? GetTitle(AvaloniaObject o) => o.GetValue(TitleProperty);
    public static void SetTitle(AvaloniaObject o, string? v) => o.SetValue(TitleProperty, v);
    public static string? GetName(AvaloniaObject o) => o.GetValue(NameProperty);
    public static void SetName(AvaloniaObject o, string? v) => o.SetValue(NameProperty, v);
}
