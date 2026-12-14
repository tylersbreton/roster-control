using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RosterControl.Core.Model;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Controls;

/// <summary>
/// A shareable picture of a tier list: every tier as a row with its colour and name, every champion in it (no
/// scrolling), the list's name, role and patch. Built off-screen and rendered to a PNG by <see cref="RosterImage.RenderAsync"/>.
/// </summary>
public static class TierListImage
{
    /// <summary>Portraits per row before a tier wraps onto another line.</summary>
    private const int PerLine = 10;
    private const double Portrait = 56;
    private const double Gap = 4;

    public static Control Build(TierListsViewModel vm)
    {
        var rows = new StackPanel { Spacing = 6 };
        foreach (var tier in vm.Tiers) rows.Children.Add(Row(tier));

        var ranked = vm.Tiers.Sum(t => t.Champions.Count);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 18) };
        var title = new StackPanel { Spacing = 3 };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        if (vm.RoleIconUrl is { } roleIcon) heading.Children.Add(new AssetImage { Source = roleIcon, Width = 24, Height = 24, ShowPlaceholder = false, VerticalAlignment = VerticalAlignment.Center });
        heading.Children.Add(new TextBlock { Text = vm.ListName, FontSize = 24, FontWeight = FontWeight.Bold, LetterSpacing = 1.5, Foreground = Brush("#F0E6D2") });
        title.Children.Add(heading);
        var details = new List<string> { L.P("{0} champion", "{0} champions", ranked) };
        if (vm.ListRole is { } role) details.Add(role.DisplayName());
        details.Add(L.F("patch {0}", vm.Game.Version));
        details.Add(DateTime.Now.ToString("D", L.Culture));
        title.Children.Add(new TextBlock { Text = string.Join(" · ", details), FontSize = 12.5, Foreground = Brush("#A09B8C") });
        header.Children.Add(title);
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(24, 0, 0, 0) };
        brand.Children.Add(new Image { Source = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RosterControl.UI/Assets/roster-256.png"))), Width = 22, Height = 22 });
        brand.Children.Add(new TextBlock { Text = "ROSTER CONTROL", FontSize = 12, FontWeight = FontWeight.Bold, LetterSpacing = 1.6, Foreground = Brush("#C8AA6E"), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(brand, 1);
        header.Children.Add(brand);

        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(rows);
        return new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#0B1320"), 0), new GradientStop(Color.Parse("#060A11"), 1) },
            },
            Padding = new Thickness(28, 24),
            Child = content,
        };
    }

    private static Control Row(TierRowViewModel tier)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(new Border
        {
            Width = 86,
            MinHeight = Portrait + 16,
            Background = tier.Accent,
            Padding = new Thickness(6),
            Child = new TextBlock
            {
                Text = tier.Name,
                FontSize = tier.Name.Length <= 2 ? 26 : 15,
                FontWeight = FontWeight.Bold,
                Foreground = Brush("#060A11"),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var champions = new WrapPanel { Width = PerLine * (Portrait + Gap * 2), Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in tier.Champions)
            champions.Children.Add(new AssetImage
            {
                Source = c.IconUrl,
                Width = Portrait,
                Height = Portrait,
                Margin = new Thickness(Gap),
                CornerRadius = new CornerRadius(7),
                Zoom = 1.08,
                FallbackText = c.Name,
                Ring = Brush("#785A28"),
                RingThickness = 1,
            });
        var body = new Border { Background = tier.AccentSoft, Child = champions };
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        return new Border
        {
            Background = Brush("#0E1622"),
            BorderBrush = Brush("#1E2B3C"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = grid,
        };
    }

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}
