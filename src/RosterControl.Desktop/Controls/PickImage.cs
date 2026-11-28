using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RosterControl.Desktop.Services;
using RosterControl.Desktop.ViewModels;

namespace RosterControl.Desktop.Controls;

/// <summary>
/// Shareable pictures of a random pick (the champion's splash, name and groups) or a rolled team (five columns of art
/// with roles and players), with a small Roster Control footer. Built off-screen and rendered like the roster image.
/// </summary>
public static class PickImage
{
    /// <summary>The website's address without the scheme, for the footer.</summary>
    public static string WebsiteText => AppUpdateService.WebsiteUrl.Replace("https://", "").TrimEnd('/');

    public static Control Single(PickResultViewModel pick)
    {
        const double width = 960, height = 540;
        var art = new Panel { Width = width, Height = height, ClipToBounds = true };
        art.Children.Add(new AssetImage { Source = pick.SplashUrl, FallbackSource = pick.SplashFallbackUrl, DecodeWidth = 1920, CornerRadius = new CornerRadius(0), FocusY = 0.3, Width = width, Height = height });
        art.Children.Add(new Border { Background = Fade(0, 0, 1, 0, ("#E6060A11", 0), ("#99060A11", 0.45), ("#00060A11", 0.8)) });
        art.Children.Add(new Border { Background = Fade(0, 0, 0, 1, ("#00060A11", 0.45), ("#F2060A11", 1)) });

        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(36, 0, 36, 30) };
        text.Children.Add(new TextBlock { Text = "RANDOM PICK", FontSize = 12, FontWeight = FontWeight.Bold, LetterSpacing = 2, Foreground = Brush("#C8AA6E") });
        text.Children.Add(new TextBlock { Text = pick.Name, FontSize = 52, FontWeight = FontWeight.Bold, Foreground = Brush("#F0E6D2") });
        text.Children.Add(new TextBlock { Text = pick.ChampionTitle, FontSize = 17, Foreground = Brush("#CDBE91") });
        text.Children.Add(new TextBlock { Text = pick.ClassText, FontSize = 13, Foreground = Brush("#A09B8C") });
        if (pick.HasPlacements)
        {
            var chips = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var p in pick.Placements)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (p.RoleIconUrl is { } icon) row.Children.Add(new AssetImage { Source = icon, Width = 16, Height = 16, CornerRadius = new CornerRadius(0), ShowPlaceholder = false, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = p.GroupName, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = Brush("#F0E6D2"), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = p.PriorityLabel, FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 0.8, Foreground = p.PriorityBrush, VerticalAlignment = VerticalAlignment.Center });
                chips.Children.Add(new Border { Background = Brush("#B3101A28"), BorderBrush = Brush("#33C8AA6E"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6), Child = row });
            }
            text.Children.Add(chips);
        }
        art.Children.Add(text);

        var content = new StackPanel();
        content.Children.Add(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = art });
        content.Children.Add(Footer());
        return Frame(content);
    }

    public static Control Team(IReadOnlyList<TeamSeatViewModel> seats)
    {
        const double columnWidth = 200, artHeight = 300;
        var columns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var seat in seats)
        {
            var art = new Panel { Width = columnWidth, Height = artHeight, ClipToBounds = true };
            art.Children.Add(new AssetImage { Source = seat.CenteredUrl, FallbackSource = seat.SplashUrl, DecodeWidth = 1280, CornerRadius = new CornerRadius(0), FocusY = 0.3, Width = columnWidth, Height = artHeight });
            art.Children.Add(new Border { Background = Fade(0, 0, 0, 1, ("#00060A11", 0.5), ("#F2060A11", 1)) });
            var role = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            role.Children.Add(new AssetImage { Source = seat.RoleIconUrl, Width = 15, Height = 15, CornerRadius = new CornerRadius(0), ShowPlaceholder = false, VerticalAlignment = VerticalAlignment.Center });
            role.Children.Add(new TextBlock { Text = seat.RoleName.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 1.2, Foreground = Brush("#F0E6D2"), VerticalAlignment = VerticalAlignment.Center });
            art.Children.Add(new Border { Background = Brush("#B3060A11"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = role });

            var text = new StackPanel { Spacing = 2, Margin = new Thickness(12, 0, 12, 12), VerticalAlignment = VerticalAlignment.Bottom };
            if (seat.HasPlayer) text.Children.Add(new TextBlock { Text = seat.PlayerName, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Brush("#C8AA6E"), TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = seat.ChampionName, FontSize = 20, FontWeight = FontWeight.Bold, Foreground = Brush("#F0E6D2"), TextTrimming = TextTrimming.CharacterEllipsis });
            art.Children.Add(text);

            columns.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                ClipToBounds = true,
                BorderBrush = Palette.Soft(Palette.RoleHex(seat.Seat.Role), 0x99),
                BorderThickness = new Thickness(1),
                Child = art,
            });
        }

        var header = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 0, 16) };
        header.Children.Add(new TextBlock { Text = "TEAM ROLL", FontSize = 22, FontWeight = FontWeight.Bold, LetterSpacing = 1.5, Foreground = Brush("#F0E6D2") });
        header.Children.Add(new TextBlock { Text = $"{seats.Count} champion{(seats.Count == 1 ? "" : "s")}, one per role · {DateTime.Now:d MMM yyyy}", FontSize = 12.5, Foreground = Brush("#A09B8C") });

        var content = new StackPanel();
        content.Children.Add(header);
        content.Children.Add(columns);
        content.Children.Add(Footer());
        return Frame(content);
    }

    /// <summary>Renders <paramref name="image"/> (built by <see cref="Single"/> or <see cref="Team"/>) inside the off-screen host.</summary>
    public static Task<RenderTargetBitmap> RenderAsync(Control image, Panel host, TimeSpan timeout) => RosterImage.RenderAsync(image, host, timeout);

    private static Control Footer()
    {
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(2, 16, 2, 0) };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        brand.Children.Add(new Image { Source = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RosterControl/Assets/roster-256.png"))), Width = 20, Height = 20 });
        brand.Children.Add(new TextBlock { Text = "ROSTER CONTROL", FontSize = 11.5, FontWeight = FontWeight.Bold, LetterSpacing = 1.6, Foreground = Brush("#C8AA6E"), VerticalAlignment = VerticalAlignment.Center });
        footer.Children.Add(brand);
        var site = new TextBlock { Text = WebsiteText, FontSize = 11.5, Foreground = Brush("#A09B8C"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(site, 2);
        footer.Children.Add(site);
        return footer;
    }

    private static Border Frame(Control content) => new()
    {
        Background = Fade(0, 0, 1, 1, ("#0B1320", 0), ("#060A11", 1)),
        Padding = new Thickness(24, 22, 24, 18),
        Child = content,
    };

    private static LinearGradientBrush Fade(double x1, double y1, double x2, double y2, params (string Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(x1, y1, RelativeUnit.Relative),
            EndPoint = new RelativePoint(x2, y2, RelativeUnit.Relative),
        };
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(color), offset));
        return brush;
    }

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}
