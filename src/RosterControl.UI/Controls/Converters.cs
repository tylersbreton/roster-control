using Avalonia.Data.Converters;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

public static class Converters
{
    public static readonly IValueConverter KeystoneFontSize = new FuncValueConverter<bool, double>(keystone => keystone ? 15 : 13);
    /// <summary>Dims champions already used (e.g. already in a matchup list or the enemy team).</summary>
    public static readonly IValueConverter UsedOpacity = new FuncValueConverter<bool, double>(used => used ? 0.35 : 1.0);

    /// <summary>True = fully visible, false = transparent (fades with an Opacity transition).</summary>
    public static readonly IValueConverter BoolToOpacity = new FuncValueConverter<bool, double>(shown => shown ? 1.0 : 0.0);
    /// <summary>Dims something marked as less certain (an estimated Meta role).</summary>
    public static readonly IValueConverter DimWhenTrue = new FuncValueConverter<bool, double>(dim => dim ? 0.72 : 1.0);
    /// <summary>Subtle background for the "All roles" tag shown in a role view.</summary>
    public static readonly IValueConverter AllRolesTagBackground = new FuncValueConverter<bool, IBrush>(shown =>
        shown ? new SolidColorBrush(Color.Parse("#1F8C99AD")) : Brushes.Transparent);
    /// <summary>
    /// Shows an English option key translated (filter and sort choices whose English text is also their saved value):
    /// used by the <c>ComboBox.tr</c> style. Anything that isn't a string shows as it is.
    /// </summary>
    public static readonly IValueConverter Translate = new FuncValueConverter<object?, string?>(v => v is string s ? L.T(s) : v?.ToString());

    /// <summary>
    /// A translated StringFormat: <c>Converter={x:Static c:Converters.TrFormat}, ConverterParameter='Open {0}'</c> fills
    /// the translation of the English format with the bound value (tools/i18n-extract.mjs collects the parameter).
    /// </summary>
    public static readonly IValueConverter TrFormat = new FuncValueConverter<object?, string?, string?>((value, format) =>
        format is null ? value?.ToString() : L.F(format.StartsWith("{}", StringComparison.Ordinal) ? format[2..] : format, value));

    public static readonly IValueConverter BoolToSemiBold = new FuncValueConverter<bool, FontWeight>(b => b ? FontWeight.SemiBold : FontWeight.Normal);
}
