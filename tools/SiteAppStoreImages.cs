#!/usr/bin/env dotnet
#:package SkiaSharp
#:property PublishAot=false
// The iPhone and iPad screenshots on the website and in the README: smaller WebP copies of the App Store screenshots,
// in each website language.
//
//   dotnet run tools/SiteAppStoreImages.cs
//
// Reads artifacts/app-store/<store locale>/ (made by the App_Store_screenshots UI test; see README → Releasing) and
// writes docs/images/app-store/<website language>/. tools/site-i18n.mjs points each translated page at its language.
using SkiaSharp;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, FindRoot()));
// Website language (tools/site-i18n.mjs) → App Store Connect locale (store/ios/).
(string Site, string Store)[] languages =
[
    ("en", "en-US"), ("es-ES", "es-ES"), ("es-MX", "es-MX"), ("pt-BR", "pt-BR"), ("fr-FR", "fr-FR"),
    ("de-DE", "de-DE"), ("it-IT", "it"), ("pl-PL", "pl"), ("cs-CZ", "cs"), ("hu-HU", "hu"), ("ro-RO", "ro"), ("el-GR", "el"),
    ("ru-RU", "ru"), ("tr-TR", "tr"), ("ko-KR", "ko"), ("zh-CN", "zh-Hans"), ("zh-TW", "zh-Hant"), ("ja-JP", "ja"),
    ("vi-VN", "vi"),
];
// Screenshot → width on the site (the iPhone shots are 1320×2868, the iPad ones 2752×2064).
(string Name, int Width)[] shots =
[
    ("iphone-1-rosters", 660), ("iphone-2-champion", 660), ("iphone-3-draft", 660), ("iphone-6-random", 660),
    ("ipad-2-champion", 1376),
];

var missing = 0;
foreach (var (site, store) in languages)
{
    var output = Path.Combine(root, "docs", "images", "app-store", site);
    Directory.CreateDirectory(output);
    foreach (var (name, width) in shots)
    {
        var source = Path.Combine(root, "artifacts", "app-store", store, name + ".png");
        if (!File.Exists(source))
        {
            Console.Error.WriteLine($"missing {source}");
            missing++;
            continue;
        }
        using var original = SKBitmap.Decode(source);
        var height = (int)Math.Round(original.Height * (double)width / original.Width);
        using var resized = original.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Webp, 92);
        var target = Path.Combine(output, name + ".webp");
        File.WriteAllBytes(target, data.ToArray());
        Console.WriteLine($"{Path.GetRelativePath(root, target)}  {width}×{height}  {data.Size / 1024} KB");
    }
}
if (missing > 0)
{
    Console.Error.WriteLine("Make the App Store screenshots first: ROSTER_APP_STORE_SHOTS=1 with the UI tests (README → Releasing).");
    return 1;
}
return 0;

// The repository root: the folder above tools/, wherever dotnet run builds this.
static string FindRoot()
{
    for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "Directory.Build.props")) && Directory.Exists(Path.Combine(dir.FullName, "docs")))
            return dir.FullName;
    throw new InvalidOperationException("Run this from the repository.");
}
