using SkiaSharp;

// Development tools for Roster Control.
//   dotnet run --project tools/RosterControl.DevTools -- icon <ico-folder> [png-folder]
//   dotnet run --project tools/RosterControl.DevTools -- ios-icon <AppIcon.appiconset folder>
//   dotnet run --project tools/RosterControl.DevTools -- android-icon <Resources folder> <play-icon.png>
// Renders the application icon (hextech-style hexagon with three roster columns) to a multi-size ICO and a 256 px
// PNG (in png-folder when given, else next to the ICO), or to the iOS app icon: 1024 px default, dark and tinted
// versions (iOS 18 and later) for an asset catalog, or Android's adaptive icon layers (background, foreground and
// monochrome for themed icons, at every density) plus the 512 px Play Store icon.

if (args.Length == 2 && args[0] == "ios-icon")
{
    var setDir = Path.GetFullPath(args[1]);
    Directory.CreateDirectory(setDir);
    File.WriteAllBytes(Path.Combine(setDir, "AppIcon.png"), RenderIos(IosVariant.Default));
    File.WriteAllBytes(Path.Combine(setDir, "AppIcon-Dark.png"), RenderIos(IosVariant.Dark));
    File.WriteAllBytes(Path.Combine(setDir, "AppIcon-Tinted.png"), RenderIos(IosVariant.Tinted));
    Console.WriteLine($"iOS icons written to {setDir}");
    return 0;
}

if (args.Length == 3 && args[0] == "android-icon")
{
    var resDir = Path.GetFullPath(args[1]);
    foreach (var (density, scale) in new[] { ("mdpi", 1f), ("hdpi", 1.5f), ("xhdpi", 2f), ("xxhdpi", 3f), ("xxxhdpi", 4f) })
    {
        var dir = Path.Combine(resDir, "mipmap-" + density);
        Directory.CreateDirectory(dir);
        var px = (int)(108 * scale);
        File.WriteAllBytes(Path.Combine(dir, "ic_launcher_background.png"), RenderAndroid(px, AndroidLayer.Background));
        File.WriteAllBytes(Path.Combine(dir, "ic_launcher_foreground.png"), RenderAndroid(px, AndroidLayer.Foreground));
        File.WriteAllBytes(Path.Combine(dir, "ic_launcher_monochrome.png"), RenderAndroid(px, AndroidLayer.Monochrome));
    }
    File.WriteAllBytes(Path.GetFullPath(args[2]), RenderIos(IosVariant.Default, 512));
    Console.WriteLine($"Android icons written to {resDir}, Play Store icon to {Path.GetFullPath(args[2])}");
    return 0;
}

if (args.Length < 2 || args[0] != "icon")
{
    Console.WriteLine("usage: icon <ico-folder> [png-folder] | ios-icon <appiconset-folder> | android-icon <res-folder> <play-icon.png>");
    return 1;
}

var outDir = Path.GetFullPath(args[1]);
var pngDir = args.Length > 2 ? Path.GetFullPath(args[2]) : outDir;
Directory.CreateDirectory(outDir);
Directory.CreateDirectory(pngDir);
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
var pngs = new List<(int Size, byte[] Data)>();
foreach (var size in sizes)
{
    var data = Render(size);
    pngs.Add((size, data));
    if (size == 256) File.WriteAllBytes(Path.Combine(pngDir, "roster-256.png"), data);
}
File.WriteAllBytes(Path.Combine(outDir, "roster.ico"), BuildIco(pngs));
Console.WriteLine(pngDir == outDir ? $"Icon written to {outDir}" : $"Icon written to {outDir} and {pngDir}");
return 0;

static byte[] Render(int size)
{
    var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var surface = SKSurface.Create(info);
    var c = surface.Canvas;
    c.Clear(SKColors.Transparent);
    c.Scale(size / 256f);
    DrawIcon(c);
    using var image = surface.Snapshot();
    using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
    return encoded.ToArray();
}

// iOS masks the icon to its own rounded square, so the default icon is square and opaque: the hexagon on a full-bleed
// dark background. Dark and tinted icons have no background (iOS supplies it); tinted ones are grayscale, which iOS
// colours with the tint the user picked.
static byte[] RenderIos(IosVariant variant, int size = 1024)
{
    var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var surface = SKSurface.Create(info);
    var c = surface.Canvas;
    c.Clear(SKColors.Transparent);
    if (variant == IosVariant.Default)
    {
        using var background = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, size),
                [new SKColor(0x16, 0x26, 0x3A), new SKColor(0x05, 0x0B, 0x14)], SKShaderTileMode.Clamp),
        };
        c.DrawRect(0, 0, size, size, background);
    }
    // The hexagon fills about 80% of the icon: inside the rounded corners, as large as Apple's icon grid allows.
    c.Translate(size / 2f, size / 2f);
    c.Scale(3.3f * size / 1024);
    c.Translate(-128, -128);
    // Tinted: gray tones (iOS colours them), the middle column brightest as the teal one is in colour.
    DrawIcon(c, drawFill: variant == IosVariant.Default, mono: variant == IosVariant.Tinted);
    using var image = surface.Snapshot();
    using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
    return encoded.ToArray();
}

// Android's adaptive icon is two 108 dp layers the launcher masks (circle, squircle, rounded square) and moves; only the
// middle 66 dp circle is sure to show. The background is the dark gradient; the foreground is the hexagon, its corners
// on that circle. The monochrome layer is what Android 13+ tints for themed icons (only its alpha counts).
static byte[] RenderAndroid(int size, AndroidLayer layer)
{
    var info = new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var surface = SKSurface.Create(info);
    var c = surface.Canvas;
    c.Clear(SKColors.Transparent);
    if (layer == AndroidLayer.Background)
    {
        using var background = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, size),
                [new SKColor(0x16, 0x26, 0x3A), new SKColor(0x05, 0x0B, 0x14)], SKShaderTileMode.Clamp),
        };
        c.DrawRect(0, 0, size, size, background);
    }
    else
    {
        // The hexagon's outer corners (radius 118 plus half the 14 px stroke) on the 66 dp safe circle.
        c.Translate(size / 2f, size / 2f);
        c.Scale(size * 33f / 108f / 125f);
        c.Translate(-128, -128);
        DrawIcon(c, drawFill: layer == AndroidLayer.Foreground, mono: layer == AndroidLayer.Monochrome);
    }
    using var image = surface.Snapshot();
    using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
    return encoded.ToArray();
}

// The icon in a 256 x 256 box.
static void DrawIcon(SKCanvas c, bool drawFill = true, bool mono = false)
{

    // Hexagon (pointy top) with rounded joins.
    using var hex = new SKPath();
    var cx = 128f;
    var cy = 128f;
    var r = 118f;
    for (var i = 0; i < 6; i++)
    {
        var a = (float)(Math.PI / 180 * (60 * i - 90));
        var p = new SKPoint(cx + r * MathF.Cos(a), cy + r * MathF.Sin(a));
        if (i == 0) hex.MoveTo(p);
        else hex.LineTo(p);
    }
    hex.Close();

    using var fill = new SKPaint
    {
        IsAntialias = true,
        Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 256),
            [new SKColor(0x10, 0x1C, 0x2C), new SKColor(0x05, 0x0B, 0x14)], SKShaderTileMode.Clamp),
        PathEffect = SKPathEffect.CreateCorner(18),
    };
    if (drawFill) c.DrawPath(hex, fill);

    using var stroke = new SKPaint
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 14,
        StrokeJoin = SKStrokeJoin.Round,
        PathEffect = SKPathEffect.CreateCorner(18),
        Shader = SKShader.CreateLinearGradient(new SKPoint(40, 10), new SKPoint(216, 246),
            mono ? [new SKColor(0xE6, 0xE6, 0xE6), new SKColor(0xC4, 0xC4, 0xC4), new SKColor(0x96, 0x96, 0x96)]
                 : [new SKColor(0xF0, 0xE6, 0xD2), new SKColor(0xC8, 0xAA, 0x6E), new SKColor(0x78, 0x5A, 0x28)],
            [0f, 0.45f, 1f], SKShaderTileMode.Clamp),
    };
    c.DrawPath(hex, stroke);

    // Three roster columns of different heights (gold, teal, gold).
    void Column(float x, float top, SKColor a, SKColor b)
    {
        using var p = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(x, top), new SKPoint(x, 182), [a, b], SKShaderTileMode.Clamp),
        };
        c.DrawRoundRect(new SKRect(x, top, x + 34, 182), 7, 7, p);
    }
    if (mono)
    {
        Column(70, 98, new SKColor(0xC8, 0xC8, 0xC8), new SKColor(0xA0, 0xA0, 0xA0));
        Column(111, 70, SKColors.White, new SKColor(0xF2, 0xF2, 0xF2));
        Column(152, 116, new SKColor(0xC8, 0xC8, 0xC8), new SKColor(0xA0, 0xA0, 0xA0));
        return;
    }
    Column(70, 98, new SKColor(0xF0, 0xE6, 0xD2), new SKColor(0xC8, 0xAA, 0x6E));
    Column(111, 70, new SKColor(0x6F, 0xF0, 0xE6), new SKColor(0x0A, 0xC8, 0xB9));
    Column(152, 116, new SKColor(0xF0, 0xE6, 0xD2), new SKColor(0xC8, 0xAA, 0x6E));
}

static byte[] BuildIco(List<(int Size, byte[] Data)> images)
{
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write((ushort)0);
    w.Write((ushort)1);
    w.Write((ushort)images.Count);
    var offset = 6 + 16 * images.Count;
    foreach (var (size, data) in images)
    {
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0);
        w.Write((byte)0);
        w.Write((ushort)1);
        w.Write((ushort)32);
        w.Write(data.Length);
        w.Write(offset);
        offset += data.Length;
    }
    foreach (var (_, data) in images) w.Write(data);
    return ms.ToArray();
}

internal enum AndroidLayer
{
    Background,
    Foreground,
    Monochrome,
}

internal enum IosVariant
{
    Default,
    Dark,
    Tinted,
}
