using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using QRCoder;

namespace RosterControl.UI.Controls;

/// <summary>
/// A QR code for <see cref="Text"/>, drawn as squares (sharp at any size). Always dark on white with the standard quiet
/// border, whatever the theme, so phone cameras read it.
/// </summary>
public sealed class QrCode : Control
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<QrCode, string?>(nameof(Text));

    static QrCode() => AffectsRender<QrCode>(TextProperty);

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private string? _for;
    private bool[,]? _modules;

    /// <summary>The modules (true = dark), including the 4-module quiet border; null without text.</summary>
    public bool[,]? Modules
    {
        get
        {
            if (Text == _for) return _modules;
            _for = Text;
            _modules = null;
            if (string.IsNullOrEmpty(Text)) return null;
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(Text, QRCodeGenerator.ECCLevel.M);
            var rows = data.ModuleMatrix;
            var size = rows.Count;
            _modules = new bool[size, size];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    _modules[x, y] = rows[y][x];
            return _modules;
        }
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        context.FillRectangle(Brushes.White, new Rect(0, 0, size, size), 8);
        if (Modules is not { } modules) return;
        var count = modules.GetLength(0);
        var cell = size / count;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            for (var y = 0; y < count; y++)
                for (var x = 0; x < count; x++)
                {
                    if (!modules[x, y]) continue;
                    // A hair larger, so neighbouring squares don't show seams.
                    var r = new Rect(x * cell, y * cell, cell + 0.4, cell + 0.4);
                    g.BeginFigure(r.TopLeft, true);
                    g.LineTo(r.TopRight);
                    g.LineTo(r.BottomRight);
                    g.LineTo(r.BottomLeft);
                    g.EndFigure(true);
                }
        }
        context.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x10, 0x14, 0x1A)), null, geometry);
    }
}
