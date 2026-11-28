using System.Globalization;
using System.Text;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

/// <summary>Spreadsheet exports (1.8): quoting, numbers, formula-safe cells and the byte order mark.</summary>
public class CsvTests
{
    [Test]
    public void Cells_are_quoted_only_when_needed()
    {
        var csv = Csv.Write(["Name", "Note"], [
            ["Kog'Maw", "plain"],
            ["Ahri", "Charm, then Q"],
            ["Zed", "Says \"hi\""],
            ["Lux", "line one\nline two"],
        ]);
        Assert.That(csv, Is.EqualTo(
            "Name,Note\r\n" +
            "Kog'Maw,plain\r\n" +
            "Ahri,\"Charm, then Q\"\r\n" +
            "Zed,\"Says \"\"hi\"\"\"\r\n" +
            "Lux,\"line one\nline two\"\r\n"));
    }

    [Test]
    public void Numbers_use_a_dot_whatever_the_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            Assert.That(Csv.Cell(1234.5), Is.EqualTo("1234.5"));
            Assert.That(Csv.Cell(0.6251234), Is.EqualTo("0.6251"));
            Assert.That(Csv.Cell(3500), Is.EqualTo("3500"));
            Assert.That(Csv.Cell(double.NaN), Is.EqualTo(""));
            Assert.That(Csv.Cell(null), Is.EqualTo(""));
            Assert.That(Csv.Cell(true), Is.EqualTo("Yes"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Test]
    public void Text_that_looks_like_a_formula_is_kept_as_text()
    {
        Assert.That(Csv.Escape("=HYPERLINK(\"x\")"), Is.EqualTo("\"'=HYPERLINK(\"\"x\"\")\""));
        Assert.That(Csv.Escape("+1 armor"), Is.EqualTo("'+1 armor"));
        Assert.That(Csv.Escape("- bullet note"), Is.EqualTo("'- bullet note"));
        Assert.That(Csv.Escape("-12.5"), Is.EqualTo("-12.5"), "negative numbers stay numbers");
    }

    [Test]
    public async Task Saved_files_start_with_a_byte_order_mark()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rc-csv-{Guid.NewGuid():N}.csv");
        try
        {
            await Csv.SaveAsync(path, "Champion\r\nKai'Sa\r\n");
            var bytes = await File.ReadAllBytesAsync(path);
            Assert.That(bytes.Take(3), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
            Assert.That(Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), Is.EqualTo("Champion\r\nKai'Sa\r\n"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
