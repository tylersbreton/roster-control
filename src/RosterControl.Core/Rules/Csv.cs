using System.Globalization;
using System.Text;

namespace RosterControl.Core.Rules;

/// <summary>
/// Comma-separated tables for Excel and Google Sheets: RFC 4180 quoting, CRLF line ends, numbers with a dot, and a UTF-8
/// byte order mark when saved (so Excel reads accents and apostrophes correctly).
/// </summary>
public static class Csv
{
    public const string Extension = "csv";

    public static string Write(IEnumerable<string> header, IEnumerable<IEnumerable<object?>> rows)
    {
        var sb = new StringBuilder();
        Line(sb, header);
        foreach (var row in rows) Line(sb, row.Select(Cell));
        return sb.ToString();
    }

    /// <summary>Saves <paramref name="csv"/> as UTF-8 with a byte order mark.</summary>
    public static Task SaveAsync(string path, string csv, CancellationToken ct = default) =>
        File.WriteAllTextAsync(path, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);

    public static string Cell(object? value) => value switch
    {
        null => "",
        string s => s,
        double d when double.IsNaN(d) || double.IsInfinity(d) => "",
        double d => Math.Round(d, 4).ToString("0.####", CultureInfo.InvariantCulture),
        float f => Cell((double)f),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "Yes" : "No",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    public static string Escape(string value)
    {
        // A leading =, +, - or @ makes spreadsheets run the cell as a formula: names never start with those, but notes can.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            value = "'" + value;
        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    private static void Line(StringBuilder sb, IEnumerable<string> cells)
    {
        var first = true;
        foreach (var cell in cells)
        {
            if (!first) sb.Append(',');
            sb.Append(Escape(cell));
            first = false;
        }
        sb.Append("\r\n");
    }
}
