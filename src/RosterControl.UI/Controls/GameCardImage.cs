using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Controls;

/// <summary>
/// What one game's card shows: your line in it, the game, the LP it was worth when known, and whether your Riot ID is
/// on it (off unless the player turns it on).
/// </summary>
public sealed record GameCardInfo(RiotMatch Match, GamePlayerViewModel Me, string? SplashUrl, string? SplashFallbackUrl, GameLp? Lp, bool ShowRiotId = false)
{
    /// <summary>The card for the player's game, or null when they aren't in it.</summary>
    public static GameCardInfo? For(GameDataSnapshot game, RiotMatch match, string puuid, IReadOnlyDictionary<int, ChampionInfo> byKey, GameLp? lp)
    {
        if (match.Player(puuid) is not { } me) return null;
        var player = new GamePlayerViewModel(game, match, me, byKey, isYou: true);
        return new GameCardInfo(match, player,
            player.Champion is { } c ? AssetUrls.ChampionCentered(c.Id) : null,
            player.Champion is { } f ? AssetUrls.ChampionSplash(f.Id) : null, lp);
    }

    /// <summary>Your share of your team's total, as the language writes a percentage; null when the team had none.</summary>
    public string? TeamShare(Func<RiotPlayer, long> value)
    {
        var total = Match.Players.Where(p => p.Team == Me.Player.Team).Sum(value);
        return total > 0 ? ((double)value(Me.Player) / total).ToString("P0", L.Culture) : null;
    }
}

/// <summary>
/// A picture of one game to share, 1200×630 (the size link previews use): your champion's splash art behind, the result,
/// the queue and length, KDA, CS, damage and gold with your share of your team's, items, runes and spells, the LP it was
/// worth, and a small mark saying where it came from. Built off-screen and rendered to a PNG at twice this size.
/// </summary>
public static class GameCardImage
{
    public const double Width = 600;
    public const double Height = 315;
    public const string SiteText = "tylersbreton.github.io/roster-control";

    /// <summary>For a preview in the page (scaled down in a Viewbox).</summary>
    public static IDataTemplate Template { get; } = new FuncDataTemplate<GameCardInfo>((info, _) => info is null ? new Panel() : Build(info));

    public static Control Build(GameCardInfo info)
    {
        var me = info.Me;
        var match = info.Match;
        var resultHex = match.Remake ? Palette.Muted : me.Player.Win ? Palette.Good : Palette.Bad;
        var result = Color.Parse(resultHex);

        var root = new Panel { Width = Width, Height = Height, ClipToBounds = true, Background = Brush("#060A11") };

        // The art on the right two thirds, fading in from the left; then a shade so the text over it reads.
        var art = new AssetImage
        {
            Source = info.SplashUrl, FallbackSource = info.SplashFallbackUrl, DecodeWidth = 1280, FocusY = 0.26,
            CornerRadius = new CornerRadius(0), ShowPlaceholder = false, Width = Width * 0.68, HorizontalAlignment = HorizontalAlignment.Right,
            OpacityMask = Horizontal(("#00000000", 0), ("#C0000000", 0.35), ("#FF000000", 1)),
        };
        root.Children.Add(art);
        root.Children.Add(new Border { Background = Horizontal(("#F2060A11", 0), ("#D9060A11", 0.42), ("#40060A11", 1)) });
        root.Children.Add(new Border { Background = Horizontal((Argb(0x50, result), 0), (Argb(0, result), 0.5)) });
        root.Children.Add(new Border { Width = 5, HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(result) });

        var content = new StackPanel { Margin = new Thickness(30, 22, 24, 18), Spacing = 0 };

        // Result and LP, then the game
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        head.Children.Add(new TextBlock
        {
            Text = (match.Remake ? L.T("Remake") : me.Player.Win ? L.T("Victory") : L.T("Defeat")).ToUpper(L.Culture),
            FontSize = 26, FontWeight = FontWeight.Bold, LetterSpacing = 2, Foreground = new SolidColorBrush(result),
        });
        if (info.Lp is { } lp)
        {
            var lpHex = lp.Change > 0 ? Palette.Good : lp.Change < 0 ? Palette.Bad : Palette.Muted;
            head.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Argb(0x33, Color.Parse(lpHex))), BorderBrush = new SolidColorBrush(Argb(0x80, Color.Parse(lpHex))), BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = PlayerStatsFormat.LpChange(lp.Change, lp.Estimated), FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Brush(lpHex),
                    FontStyle = lp.Estimated ? FontStyle.Italic : FontStyle.Normal,
                },
            });
        }
        content.Children.Add(head);
        content.Children.Add(new TextBlock
        {
            Text = string.Join("  ·  ", QueueText(match.Queue), Duration(match.Duration), match.StartedAt.ToLocalTime().ToString("d", L.Culture), L.F("patch {0}", match.Patch)),
            FontSize = 11.5, Foreground = Brush("#A09B8C"), Margin = new Thickness(0, 1, 0, 0),
        });

        // Champion, level and role; your Riot ID when you chose to show it
        var champion = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 16, 0, 0) };
        champion.Children.Add(new AssetImage
        {
            Source = me.ChampionIconUrl, Width = 48, Height = 48, CornerRadius = new CornerRadius(8), Zoom = 1.1,
            Ring = Brush("#C8AA6E"), RingThickness = 1.5, FallbackText = me.ChampionName,
        });
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        name.Children.Add(new TextBlock { Text = me.ChampionName, FontSize = 22, FontWeight = FontWeight.Bold, Foreground = Brush("#F0E6D2") });
        var sub = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (me.RoleIconUrl is { } role) sub.Children.Add(new AssetImage { Source = role, Width = 14, Height = 14, ShowPlaceholder = false, VerticalAlignment = VerticalAlignment.Center });
        var subText = L.F("Level {0}", me.Level);
        if (info.ShowRiotId && me.Player.Name.Length > 0) subText += "  ·  " + me.RiotId;
        sub.Children.Add(new TextBlock { Text = subText, FontSize = 12, Foreground = Brush("#C8AA6E"), VerticalAlignment = VerticalAlignment.Center });
        name.Children.Add(sub);
        champion.Children.Add(name);
        content.Children.Add(champion);

        // KDA
        var kda = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 12, 0, 0) };
        kda.Children.Add(new TextBlock { Text = me.KdaText, FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Brush("#F0E6D2") });
        kda.Children.Add(new TextBlock { Text = me.KdaRatioText, FontSize = 13, Foreground = Brush("#A09B8C"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        content.Children.Add(kda);

        // CS, damage to champions and gold, each with a second line
        var minutes = match.Duration / 60.0;
        var stats = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 26, Margin = new Thickness(0, 8, 0, 0) };
        stats.Children.Add(Stat(L.T("CS"), me.CsText, minutes > 0 ? L.F("{0}/min", (me.Player.Cs / minutes).ToString("0.0", L.Culture)) : null));
        stats.Children.Add(Stat(L.T("Damage"), me.DamageText, info.TeamShare(p => p.Damage) is { } d ? L.F("{0} of team", d) : null));
        stats.Children.Add(Stat(L.T("Gold"), me.GoldText, info.TeamShare(p => p.Gold) is { } g ? L.F("{0} of team", g) : null));
        content.Children.Add(stats);

        // Items, then spells and runes
        var gear = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var item in me.Items) gear.Children.Add(Icon(item, 30, 5));
        gear.Children.Add(new Border { Width = 10 });
        foreach (var spell in me.Spells) gear.Children.Add(Icon(spell, 26, 5));
        if (me.Keystone is { } keystone)
        {
            gear.Children.Add(new Border { Width = 6 });
            gear.Children.Add(Icon(keystone, 30, 15, dark: true));
        }
        if (me.SecondaryTree is { } tree) gear.Children.Add(Icon(tree, 20, 10, dark: true));
        content.Children.Add(gear);
        root.Children.Add(content);

        // Where it came from: small, bottom right
        var mark = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, 10), Spacing = 1, Opacity = 0.85 };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Right };
        brand.Children.Add(new Image { Source = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RosterControl.UI/Assets/roster-256.png"))), Width = 13, Height = 13 });
        brand.Children.Add(new TextBlock { Text = "ROSTER CONTROL", FontSize = 9.5, FontWeight = FontWeight.Bold, LetterSpacing = 1.2, Foreground = Brush("#C8AA6E"), VerticalAlignment = VerticalAlignment.Center });
        mark.Children.Add(brand);
        mark.Children.Add(new TextBlock { Text = SiteText, FontSize = 8.5, Foreground = Brush("#A09B8C"), HorizontalAlignment = HorizontalAlignment.Right });
        root.Children.Add(mark);
        return root;
    }

    private static Control Stat(string label, string value, string? note)
    {
        var stack = new StackPanel { Spacing = 0 };
        stack.Children.Add(new TextBlock { Text = label.ToUpper(L.Culture), FontSize = 9.5, FontWeight = FontWeight.SemiBold, LetterSpacing = 1, Foreground = Brush("#A09B8C") });
        stack.Children.Add(new TextBlock { Text = value, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Brush("#F0E6D2") });
        if (note is not null) stack.Children.Add(new TextBlock { Text = note, FontSize = 10.5, Foreground = Brush("#A09B8C") });
        return stack;
    }

    private static Control Icon(GameIconViewModel icon, double size, double radius, bool dark = false) => icon.Url is { } url
        ? new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(radius), VerticalAlignment = VerticalAlignment.Center, Background = dark ? Brush("#B0000000") : null,
            Child = new AssetImage { Source = url, CornerRadius = new CornerRadius(radius) },
        }
        : new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), VerticalAlignment = VerticalAlignment.Center, Background = Brush("#661E2328"), BorderBrush = Brush("#33A09B8C"), BorderThickness = new Thickness(1) };

    internal static string QueueText(int queue) => queue switch
    {
        RiotQueues.RankedSolo => L.T("Ranked Solo/Duo"),
        RiotQueues.RankedFlex => L.T("Ranked Flex"),
        RiotQueues.NormalDraft => L.T("Normal draft"),
        RiotQueues.Aram => L.T("ARAM"),
        _ => L.T("Other"),
    };

    private static string Duration(int seconds) => TimeSpan.FromSeconds(seconds).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", L.Culture);

    private static LinearGradientBrush Horizontal(params (object Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative) };
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(color is Color c ? c : Color.Parse((string)color), offset));
        return brush;
    }

    private static Color Argb(byte a, Color c) => Color.FromArgb(a, c.R, c.G, c.B);

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
}
