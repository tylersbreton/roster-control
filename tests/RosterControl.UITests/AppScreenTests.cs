using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Localization;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.Data;
using RosterControl.Desktop.Views;
using RosterControl.UI.Controls;
using RosterControl.UI.Services;
using RosterControl.UI.ViewModels;
using RosterControl.UI.Views;

// The screens are captured in a deliberate order on one shared session; [Order] is deprecated in NUnit 5 but still works.
#pragma warning disable CS0618

namespace RosterControl.UITests;

/// <summary>
/// Drives the real application through every page with realistic data and writes screenshots to artifacts/screenshots
/// (used for visual validation). Requires network access on first run (Data Dragon); cached afterwards.
/// </summary>
[NonParallelizable]
public class AppScreenTests
{
    private static MainWindow? _window;
    private static string? _windowTest;
    private static bool _initialized;
    private static bool _seeded;

    private static MainWindowViewModel Vm => UiTestHost.Services.GetRequiredService<MainWindowViewModel>();
    private static RosterRepository Repo => UiTestHost.Services.GetRequiredService<RosterRepository>();
    private static GameDataSnapshot Game => Vm.Game;

    /// <summary>
    /// A new window per test (the headless test runner closes windows between tests); the view model, database and
    /// caches are shared, like a real session.
    /// </summary>
    private static MainWindow Window(int width = 1600, int height = 960)
    {
        if (!_initialized)
        {
            _initialized = true;
            RosterControl.UI.App.InitializeServices(UiTestHost.Services);
            UiTestHost.Run(() => Vm.InitializeAsync());
            Assert.That(Vm.LoadError, Is.Null, Vm.LoadError);
        }
        var test = TestContext.CurrentContext.Test.ID;
        if (_window is null || _windowTest != test || Math.Abs(_window.Width - width) > 0.5 || Math.Abs(_window.Height - height) > 0.5)
        {
            CloseWindow(_window);
            _window = new MainWindow { DataContext = Vm, Width = width, Height = height };
            _windowTest = test;
            _window.Show();
        }
        if (!_seeded)
        {
            _seeded = true;
            UiTestHost.Run(SeedAsync);
            UiTestHost.Run(() => Vm.Rosters!.ReloadAsync());
            WarmImages();
        }
        // The test data's patch is older than the live one, so a "new patch" notification is always there: read, so the
        // bell's unread badge doesn't show in every screenshot.
        Vm.MarkNotificationsRead();
        UiTestHost.Settle();
        return _window;
    }

    /// <summary>
    /// Closes a test window and detaches it from the shared view model first: a closed window that still follows it
    /// would keep building pages for every navigation, slowing every later test.
    /// </summary>
    private static void CloseWindow(Window? window)
    {
        if (window is null) return;
        // Cached page views have their own data context (their page), so clear those too.
        foreach (var host in window.GetLogicalDescendants().OfType<PageHost>().ToList())
            foreach (var view in host.Children.ToList()) view.DataContext = null;
        if (window.Content is Control content) content.DataContext = null;
        window.DataContext = null;
        window.Close();
    }

    private static void WarmImages()
    {
        var images = UiTestHost.Services.GetRequiredService<AssetImageService>();
        var urls = Game.Champions.Select(c => AssetUrls.ChampionSquare(Game.Version, c.ImageFile))
            .Concat(Game.ShopItems.Select(i => AssetUrls.Item(Game.Version, i.Id)))
            .Concat(Game.SummonerSpells.Select(s => AssetUrls.Spell(Game.Version, s.ImageFile)))
            .Concat(PositionInfo.All.Select(AssetUrls.PositionIcon))
            .ToList();
        UiTestHost.Run(() => images.WarmAsync(urls, 96, TimeSpan.FromSeconds(150)), 200);
        var runeUrls = Game.RuneTrees.SelectMany(t => t.Rows.SelectMany(r => r).Select(r => AssetUrls.Rune(r.IconPath)).Append(AssetUrls.Rune(t.IconPath)))
            .Concat(Game.Shards.Values.Select(s => s.IconUrl));
        UiTestHost.Run(() => Task.WhenAll(runeUrls.Distinct().SelectMany(u => new[] { images.GetAsync(u, 96, false), images.GetAsync(u, 96, true) })), 120);
        UiTestHost.Run(() => images.WarmAsync([AssetUrls.ChampionCentered("Ahri")], 1600, TimeSpan.FromSeconds(60)), 90);
    }

    /// <summary>
    /// Frames until no image has been loading for a few in a row (a frame can start new ones) and the longest
    /// animation (0.42 s) has had time to finish; at most <paramref name="rounds"/> × 50 ms.
    /// </summary>
    private static void WaitForImages(int rounds = 30)
    {
        var images = UiTestHost.Services.GetRequiredService<AssetImageService>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var quiet = 0;
        while (clock.ElapsedMilliseconds < rounds * 50 && (quiet < 3 || clock.ElapsedMilliseconds < 450))
        {
            UiTestHost.Settle(2);
            quiet = UiTestHost.ImagesLoading(images) == 0 ? quiet + 1 : 0;
            Thread.Sleep(10);
        }
    }

    private static string CaptureWindow(Window window, string name)
    {
        WaitForImages();
        var frame = window.CaptureRenderedFrame();
        var path = Path.Combine(UiTestHost.ScreenshotDirectory, name + ".png");
        frame?.Save(path);
        TestContext.Out.WriteLine(path);
        return path;
    }

    /// <summary>Shots used in README.md (tools/readme-screenshots.txt): captured without leftover toasts.</summary>
    private static readonly Lazy<HashSet<string>> ReadmeShots = new(() =>
        File.ReadAllLines(Path.Combine(UiTestHost.ScreenshotDirectory, "..", "..", "tools", "readme-screenshots.txt"))
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet());

    private static string Capture(string name)
    {
        if (ReadmeShots.Value.Contains(name))
        {
            Vm.Toasts.Clear();
            UiTestHost.Settle(2);
        }
        WaitForImages();
        var frame = _window!.CaptureRenderedFrame();
        var path = Path.Combine(UiTestHost.ScreenshotDirectory, name + ".png");
        frame?.Save(path);
        TestContext.Out.WriteLine(path);
        return path;
    }

    // ── Seed data ──────────────────────────────────────────────────────────────────────────────────

    private static async Task SeedAsync()
    {
        var groups = await Repo.GetGroupsAsync();
        int Group(string name) => groups.First(g => g.Name == name).Id;
        var placements = new (string Group, string Champion, ChampionPriority Priority, int Proficiency)[]
        {
            ("Top", "Darius", ChampionPriority.Main, 5), ("Top", "Garen", ChampionPriority.Secondary, 4), ("Top", "Sett", ChampionPriority.Pocket, 3),
            ("Top", "Malphite", ChampionPriority.Pocket, 3),
            ("Jungle", "LeeSin", ChampionPriority.Main, 4), ("Jungle", "Vi", ChampionPriority.Secondary, 3), ("Jungle", "Amumu", ChampionPriority.Learning, 2),
            ("Middle", "Ahri", ChampionPriority.Main, 5), ("Middle", "Orianna", ChampionPriority.Secondary, 4), ("Middle", "Syndra", ChampionPriority.Learning, 2),
            ("Middle", "Malphite", ChampionPriority.Pocket, 3),
            ("Bottom", "Jinx", ChampionPriority.Main, 4), ("Bottom", "Caitlyn", ChampionPriority.Secondary, 3),
            ("Support", "Thresh", ChampionPriority.Main, 5), ("Support", "Lulu", ChampionPriority.Secondary, 4), ("Support", "Nautilus", ChampionPriority.Pocket, 3),
        };
        foreach (var p in placements) await Repo.AddEntryAsync(Group(p.Group), p.Champion, p.Proficiency, p.Priority);

        // A complete Ahri build.
        var runes = new RunePageData();
        var domination = Game.RuneTrees.First(t => t.Key == "Domination");
        var sorcery = Game.RuneTrees.First(t => t.Key == "Sorcery");
        RunePageRules.SelectPrimaryTree(runes, domination.Id);
        RuneInfo Pick(RuneTreeInfo tree, int row, string key) => tree.Rows[row].FirstOrDefault(r => r.Key.Contains(key, StringComparison.OrdinalIgnoreCase)) ?? tree.Rows[row][0];
        RunePageRules.SelectPrimaryRune(runes, Game, Pick(domination, 0, "Electrocute").Id);
        RunePageRules.SelectPrimaryRune(runes, Game, Pick(domination, 1, "TasteOfBlood").Id);
        RunePageRules.SelectPrimaryRune(runes, Game, Pick(domination, 2, "Grisly").Id);
        RunePageRules.SelectPrimaryRune(runes, Game, Pick(domination, 3, "Ultimate").Id);
        RunePageRules.SelectSubTree(runes, sorcery.Id);
        RunePageRules.SelectSubRune(runes, Game, Pick(sorcery, 1, "Manaflow").Id);
        RunePageRules.SelectSubRune(runes, Game, Pick(sorcery, 3, "Scorch").Id);
        for (var i = 0; i < Game.ShardRows.Count; i++)
            RunePageRules.SelectShard(runes, Game, i, Game.ShardRows[i].Options[i == 0 ? 0 : i == 1 ? 0 : 0].Id);

        // Names change between patches (Luden's Companion became Luden's Echo): the first one that exists.
        string Item(params string[] names) => names.Select(n => Game.ShopItems.FirstOrDefault(i => i.Name == n)?.Id).FirstOrDefault(id => id is not null) ?? Game.ShopItems[0].Id;
        var build = new Build
        {
            ChampionId = "Ahri",
            Name = "Standard",
            Role = Position.Middle,
            GameVersion = Game.Version,
            Runes = runes,
            Items = new ItemSetData
            {
                Blocks =
                [
                    new ItemBlockData { Name = "Starting Items", Items = [Item("Doran's Ring"), Item("Health Potion"), Item("Health Potion")] },
                    new ItemBlockData { Name = "Core Build", Items = [Item("Luden's Echo", "Luden's Companion"), Item("Sorcerer's Shoes"), Item("Shadowflame"), Item("Rabadon's Deathcap"), Item("Zhonya's Hourglass")] },
                    new ItemBlockData { Name = "Situational", Items = [Item("Banshee's Veil"), Item("Void Staff"), Item("Morellonomicon")] },
                ],
            },
            SummonerSpells = ["SummonerFlash", "SummonerDot"],
            SkillOrder = "QWEQQRQWQWRWWEEREE",
            Notes = "Level 2 all-in with E → Q when they walk up for a minion.",
        };
        await Repo.SaveBuildAsync(build);
        // Saved on an older patch: items that changed since are flagged in the item editor.
        await Repo.SaveBuildAsync(new Build
        {
            ChampionId = "Ahri", Name = "vs Assassins", Role = Position.Middle, GameVersion = "16.10.1", Runes = runes.Clone(),
            SummonerSpells = ["SummonerFlash", "SummonerBarrier"],
            Items = new ItemSetData
            {
                Blocks =
                [
                    new ItemBlockData { Name = "Starting Items", Items = [Item("Doran's Ring"), Item("Health Potion")] },
                    new ItemBlockData { Name = "Core Build", Items = [Item("Luden's Echo", "Luden's Companion"), Item("Zhonya's Hourglass"), Item("Rabadon's Deathcap"), Item("Shadowflame"), Item("Banshee's Veil")] },
                ],
            },
        });

        await Repo.SetMatchupAsync("Ahri", "Veigar", MatchupKind.GoodAgainst, "Charm through the cage edge; he can't trade back early.");
        await Repo.SetMatchupAsync("Ahri", "Xerath", MatchupKind.GoodAgainst, "Dash in after he uses E.");
        await Repo.SetMatchupAsync("Ahri", "Lux", MatchupKind.GoodAgainst, "");
        await Repo.SetMatchupAsync("Ahri", "Fizz", MatchupKind.WeakAgainst, "Hold R for his E. Rush Zhonya's.");
        await Repo.SetMatchupAsync("Ahri", "Kassadin", MatchupKind.WeakAgainst, "Push and roam before 6.");
        await Repo.SetMatchupAsync("Darius", "Garen", MatchupKind.GoodAgainst, "Win short trades; keep 5 stacks.");
        await Repo.SetMatchupAsync("Darius", "Vayne", MatchupKind.WeakAgainst, "Ghost + flash or don't fight.");
        await Repo.SetMatchupAsync("Sett", "Garen", MatchupKind.GoodAgainst, "");
        await Repo.SetMatchupAsync("Malphite", "Vayne", MatchupKind.GoodAgainst, "Armor stack, ult onto her.");
        await Repo.SetMatchupAsync("Malphite", "Garen", MatchupKind.GoodAgainst, "");
        await Repo.SetMatchupAsync("Malphite", "Garen", MatchupKind.WeakAgainst, "Top only: he out-sustains you before Sunfire.", Position.Top);
        await Repo.SetMatchupAsync("Veigar", "Syndra", MatchupKind.GoodAgainst, "");
        await Repo.SetMatchupAsync("Thresh", "Vayne", MatchupKind.GoodAgainst, "Hook on her Q dash end.");
        await Repo.SetMatchupAsync("Jinx", "Vayne", MatchupKind.WeakAgainst, "");
        await Repo.SaveProfileAsync("Ahri", "Look for picks with charm from fog. Hold R to dodge key abilities.", ["Pick", "Roam", "Blind pick"]);
    }

    // ── Pages ──────────────────────────────────────────────────────────────────────────────────────


    [AvaloniaTest, Order(1)]
    public void Rosters_page()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var groups = Vm.Rosters!.Groups;
        Assert.That(groups.Select(g => g.Name), Is.EqualTo(new[] { "Top", "Jungle", "Middle", "Bottom", "Support" }));
        Assert.That(groups.First(g => g.Name == "Middle").Entries.Select(e => e.ChampionId), Does.Contain("Ahri"));
        Capture("01-rosters-1600x960");
        // Narrow columns: each card's priority is the whole word, on its own line when it doesn't fit beside the stars.
        var tags = Window().GetVisualDescendants().OfType<Button>().Where(b => b.Name == "CardPriority" && b.IsEffectivelyVisible).ToList();
        Assert.That(tags, Has.Count.EqualTo(groups.Sum(g => g.Entries.Count)), "every card shows its priority, the ones with a win rate too");
        foreach (var tag in tags)
        {
            var text = (TextBlock)tag.Content!;
            Assert.That(text.TextLayout.TextLines.Any(l => l.HasCollapsed), Is.False, $"{text.Text} isn't cut off");
        }
    }

    [AvaloniaTest, Order(2)]
    public void Rosters_page_full_hd()
    {
        Window(1920, 1080);
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        Capture("01b-rosters-1920x1080");
        Window();
    }

    [AvaloniaTest, Order(3)]
    public void Dragging_a_champion_from_the_pool_adds_it_to_a_group()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        UiTestHost.Settle();

        var tile = window.GetVisualDescendants().OfType<Border>().First(b => Dnd.GetPayload(b) is ChampionDragData d && d.Champion.Id == "Akali" && d.Origin is null);
        var middle = window.GetVisualDescendants().OfType<Border>().First(b => Dnd.GetTarget(b) is RosterGroupViewModel g && g.Name == "Middle");
        var start = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), window)!.Value;
        var end = middle.TranslatePoint(new Point(middle.Bounds.Width / 2, middle.Bounds.Height - 60), window)!.Value;

        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        try
        {
            for (var i = 1; i <= 12; i++)
            {
                window.MouseMove(new Point(start.X + (end.X - start.X) * i / 12, start.Y + (end.Y - start.Y) * i / 12), RawInputModifiers.LeftMouseButton);
                UiTestHost.Settle(1);
            }
            Assert.That(Dnd.IsDragging, Is.True, "drag should have started: " + string.Join(" | ", Dnd.Diagnostics));
            Assert.That(tile.IsSet(InputElement.CursorProperty) && window.IsSet(InputElement.CursorProperty), Is.True, "the cursor is hidden while dragging");
            Capture("02-drag-in-progress");
        }
        finally
        {
            window.MouseUp(end, MouseButton.Left);
            UiTestHost.Settle(20);
        }

        Assert.That(window.IsSet(InputElement.CursorProperty), Is.False, "the cursor is restored after the drop");
        var group = Vm.Rosters!.Groups.First(g => g.Name == "Middle");
        Assert.That(group.Entries.Select(e => e.ChampionId), Does.Contain("Akali"));
        var stored = UiTestHost.Run(() => Repo.GetGroupsAsync());
        Assert.That(stored.First(g => g.Name == "Middle").Entries.Select(e => e.ChampionId), Does.Contain("Akali"));
    }

    [AvaloniaTest, Order(4)]
    public void Champion_page_runes()
    {
        Window();
        Vm.OpenChampion("Ahri");
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(page.Builds, Has.Count.EqualTo(2));
        Assert.That(page.SelectedBuild!.Runes.IsComplete, Is.True);
        Capture("03-champion-runes");
    }

    [AvaloniaTest, Order(5)]
    public void Champion_page_items()
    {
        Window();
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        page.SelectedBuild!.EditorTab = 1;
        Assert.That(page.SelectedBuild.Items.ItemCount, Is.EqualTo(11));
        var core = page.SelectedBuild.Items.Blocks.Single(b => b.IsCore);
        Assert.That(core.Name, Is.EqualTo("Core Build"), "the core block carries the totals");
        Assert.That(core.CoreStats.Select(st => st.Name), Does.Contain("Ability Power"));
        Assert.That(core.CoreTotals!.Gold, Is.EqualTo(core.Items.Sum(i => i.Item!.TotalGold)));
        Capture("04-champion-items");
    }

    [AvaloniaTest, Order(5)]
    public void Build_from_an_older_patch_flags_changed_items()
    {
        Window();
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var old = page.Builds.First(b => b.Name == "vs Assassins");
        Assert.That(old.IsFromOlderPatch, Is.True);
        page.SelectedBuild = old;
        old.EditorTab = 1;
        var items = old.Items;
        UiTestHost.WaitUntil(() => items.HasPatchChanges, 5);
        TestContext.Out.WriteLine(items.PatchChangeSummary);
        Assert.That(items.HasPatchChanges, Is.True, "some of these items changed between 16.10 and the current patch");
        Capture("04b-items-changed-since-patch");
        page.SelectedBuild = page.Builds[0];
    }

    [AvaloniaTest, Order(6)]
    public void Champion_page_spells_and_skills()
    {
        Window();
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        page.SelectedBuild!.EditorTab = 2;
        UiTestHost.Settle(20);
        Assert.That(page.SelectedBuild.SpellsSkills.MaxOrderText, Does.StartWith("Q"));
        Capture("05-champion-spells-skills");
    }

    [AvaloniaTest, Order(7)]
    public void Champion_page_matchups()
    {
        Window();
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        page.SelectedTab = 1;
        UiTestHost.Settle(10);
        Assert.That(page.Matchups.Good.Items, Has.Count.EqualTo(3));
        Assert.That(page.Matchups.Weak.Items, Has.Count.EqualTo(2));
        Capture("06-champion-matchups");
    }

    [AvaloniaTest, Order(8)]
    public void Champion_page_notes()
    {
        Window();
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        page.SelectedTab = 2;
        Assert.That(page.UserTags, Has.Count.EqualTo(3));
        Capture("07-champion-notes");
    }

    [AvaloniaTest, Order(12)]
    public void Full_screen_toggles_with_F11_and_exits_with_Escape()
    {
        var window = Window();
        window.WindowState = WindowState.Maximized;
        UiTestHost.Settle(3);
        window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        UiTestHost.Settle(3);
        Assert.That(window.WindowState, Is.EqualTo(WindowState.FullScreen));
        Assert.That(window.AppView.FindControl<Button>("ExitFullScreenButton")!.IsVisible, Is.True, "a visible way out of full screen");
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        UiTestHost.Settle(3);
        Assert.That(window.WindowState, Is.EqualTo(WindowState.Maximized), "restores the previous state");
        Assert.That(window.AppView.FindControl<Button>("ExitFullScreenButton")!.IsVisible, Is.False);
        window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
        UiTestHost.Settle(3);
        Assert.That(window.WindowState, Is.EqualTo(WindowState.Maximized), "F11 toggles back");
    }

    [AvaloniaTest, Order(13)]
    public void Matchups_per_role()
    {
        Window();
        Vm.OpenChampion("Malphite", ChampionTab.Matchups);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var matchups = page.Matchups;
        Assert.That(matchups.Good.Items.Select(i => i.OpponentId), Does.Contain("Garen"), "all-roles view lists every matchup");
        matchups.SelectRoleCommand.Execute(matchups.RoleOptions.First(o => Equals(o.Value, Position.Top)));
        UiTestHost.Settle(10);
        Assert.That(matchups.Good.Items.Select(i => i.OpponentId), Does.Not.Contain("Garen"), "Top-only matchup replaces it in Top");
        Assert.That(matchups.Weak.Items.Single(i => i.OpponentId == "Garen").Role, Is.EqualTo(Position.Top));
        Capture("06b-matchups-role-top");
    }

    [AvaloniaTest, Order(14)]
    public void Item_tooltip_shows_build_path()
    {
        RosterControl.UI.App.InitializeServices(UiTestHost.Services);
        Window();
        var ie = Game.ShopItems.First(i => i.Name == "Infinity Edge");
        var images = UiTestHost.Services.GetRequiredService<AssetImageService>();
        var details = new ItemDetailsViewModel(Game, ie);
        UiTestHost.Run(() => images.WarmAsync(ie.From.Concat(ie.Into).Append(ie.Id).Concat(Game.Items.Values.SelectMany(i => i.From)).Distinct()
            .Select(id => AssetUrls.Item(Game.Version, id)), 96, TimeSpan.FromSeconds(60)), 90);
        Assert.That(details.HasRecipe, Is.True);
        var window = new Window
        {
            Width = 460, Height = 520, Background = Avalonia.Media.Brushes.Transparent,
            Content = new Border
            {
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#F0101823")),
                BorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#785A28")),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10),
                Margin = new Thickness(10), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                Child = new ItemTooltipView { DataContext = details },
            },
        };
        window.Show();
        for (var i = 0; i < 40; i++) UiTestHost.Settle(2);
        window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "04c-item-tooltip-build-path.png"));
        CloseWindow(window);
    }

    [AvaloniaTest, Order(9)]
    public void Counter_picks()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Counters));
        var counters = Vm.Counters!;
        foreach (var id in new[] { "Garen", "Vayne", "Veigar" }) counters.AddEnemyCommand.Execute(counters.Picker.Find(id)!);
        UiTestHost.Settle();
        Assert.That(counters.Strong.Select(s => s.Champion.Id), Does.Contain("Malphite").And.Contain("Ahri"));
        Assert.That(counters.Strong.Single(s => s.Champion.Id == "Malphite").Candidate.Role, Is.EqualTo(Position.Middle));
        Assert.That(counters.Risky.Select(s => (s.Champion.Id, s.Candidate.Role)), Does.Contain(("Malphite", (Position?)Position.Top)), "Top-only matchup applies to his Top placement");
        Assert.That(counters.Risky.Select(s => s.Champion.Id), Does.Contain("Jinx"));
        Assert.That(counters.Bans.First().Champion.Id, Is.EqualTo("Vayne"), "counters two Mains");
        Capture("08-counter-picks");
    }

    [AvaloniaTest, Order(10)]
    public void Library()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Champions));
        Capture("09-champions-library");
    }

    [AvaloniaTest, Order(11)]
    public void Settings()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        Capture("10-settings");
    }

    [AvaloniaTest, Order(12)]
    public void Small_window()
    {
        Window(1280, 760);
        Vm.OpenChampion("Ahri");
        UiTestHost.Settle(30);
        Capture("11-champion-1280x760");
        Window();
    }

    // ── Quality of life ────────────────────────────────────────────────────────────────────────────

    [AvaloniaTest, Order(15)]
    public void Command_palette_opens_with_ctrl_k_and_enter_opens_the_champion()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control);
        UiTestHost.Settle(3);
        Assert.That(Vm.Palette.IsOpen, Is.True);
        Vm.Palette.Query = "thre";
        UiTestHost.Settle(3);
        Assert.That(Vm.Palette.Results.First().Title, Is.EqualTo("Thresh"));
        Capture("12-command-palette");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        UiTestHost.Settle(30);
        Assert.That(Vm.Palette.IsOpen, Is.False);
        Assert.That((Vm.CurrentPage as ChampionDetailViewModel)?.Champion.Id, Is.EqualTo("Thresh"));
        window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control);
        UiTestHost.Settle(3);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        UiTestHost.Settle(3);
        Assert.That(Vm.Palette.IsOpen, Is.False, "Esc closes the palette");
    }

    [AvaloniaTest, Order(16)]
    public void Champion_opened_from_a_group_steps_through_the_group()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var middle = Vm.Rosters!.Groups.First(g => g.Name == "Middle");
        var ids = middle.Entries.Select(e => e.ChampionId).ToList();
        middle.Entries[0].OpenCommand.Execute(null);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(page.HasSequence, Is.True);
        Assert.That(page.SequenceText, Does.StartWith($"1 / {ids.Count}").And.Contain("Middle"));
        Capture("13-champion-in-sequence");
        Assert.That(Vm.HandleShortcut(Key.Right, KeyModifiers.Control, typing: false), Is.True);
        UiTestHost.Settle(30);
        Assert.That(((ChampionDetailViewModel)Vm.CurrentPage!).Champion.Id, Is.EqualTo(ids[1]));
        ((ChampionDetailViewModel)Vm.CurrentPage!).PreviousCommand.Execute(null);
        UiTestHost.Settle(30);
        Assert.That(((ChampionDetailViewModel)Vm.CurrentPage!).Champion.Id, Is.EqualTo(ids[0]));
    }

    [AvaloniaTest, Order(17)]
    public void Hovered_card_keys_rate_and_remove_and_ctrl_z_undoes()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var rosters = Vm.Rosters!;
        Assert.That(Vm.HandleShortcut(Key.D2, KeyModifiers.None, typing: false), Is.False, "no hovered card: digits do nothing");
        var support = rosters.Groups.First(g => g.Name == "Support");
        var lulu = support.Entries.First(e => e.ChampionId == "Lulu");
        rosters.HoveredEntry = lulu;
        Assert.That(Vm.HandleShortcut(Key.D2, KeyModifiers.None, typing: false), Is.True);
        Assert.That(lulu.Proficiency, Is.EqualTo(2));
        Assert.That(Vm.HandleShortcut(Key.D2, KeyModifiers.None, typing: true), Is.False, "ignored while typing");

        rosters.HoveredEntry = lulu;
        Vm.HandleShortcut(Key.Delete, KeyModifiers.None, typing: false);
        UiTestHost.Settle(10);
        Assert.That(support.Entries.Select(e => e.ChampionId), Does.Not.Contain("Lulu"));
        Assert.That(Vm.Toasts.Any(t => t.ActionText == "Undo"), Is.True, "removal offers Undo");

        Assert.That(Vm.HandleShortcut(Key.Z, KeyModifiers.Control, typing: false), Is.True);
        UiTestHost.Settle(20);
        support = Vm.Rosters!.Groups.First(g => g.Name == "Support");
        Assert.That(support.Entries.Select(e => e.ChampionId), Does.Contain("Lulu"), "Ctrl+Z restores the card");
        var stored = UiTestHost.Run(() => Repo.GetGroupsAsync());
        Assert.That(stored.First(g => g.Name == "Support").Entries.Select(e => e.ChampionId), Does.Contain("Lulu"));
    }

    [AvaloniaTest, Order(18)]
    public void Right_click_add_and_compact_cards_and_empty_filters()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var rosters = Vm.Rosters!;
        var top = rosters.Groups.First(g => g.Name == "Top");
        rosters.AddToGroup(Game.Champion("Ornn")!, top);
        UiTestHost.Settle(10);
        Assert.That(top.Entries.Select(e => e.ChampionId), Does.Contain("Ornn"));

        rosters.Compact = true;
        UiTestHost.Settle(5);
        Capture("01c-rosters-compact");
        rosters.Compact = false;

        rosters.Pool.Search = "zzzz";
        UiTestHost.Settle(3);
        Assert.That(rosters.Pool.IsEmpty, Is.True);
        rosters.Pool.ClearFiltersCommand.Execute(null);
        UiTestHost.Settle(3);
        Assert.That(rosters.Pool.IsEmpty, Is.False);
        Assert.That(rosters.Pool.Search, Is.Empty);
    }

    [AvaloniaTest, Order(19)]
    public void Zoom_scales_the_whole_window()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        Assert.That(Vm.HandleShortcut(Key.OemPlus, KeyModifiers.Control, typing: false), Is.True);
        Assert.That(Vm.UiScale, Is.EqualTo(1.1).Within(0.001));
        Vm.UiScale = 1.25;
        UiTestHost.Settle(5);
        Capture("01d-rosters-zoom-125");
        Vm.HandleShortcut(Key.D0, KeyModifiers.Control, typing: false);
        Assert.That(Vm.UiScale, Is.EqualTo(1.0));
    }

    [AvaloniaTest, Order(20)]
    public void Build_can_be_copied_to_another_champion()
    {
        Window();
        Vm.OpenChampion("Ahri");
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var source = page.SelectedBuild!;
        page.CopyQuery = "lux";
        Assert.That(page.CopyTargets.First().Champion.Id, Is.EqualTo("Lux"));
        UiTestHost.Run(() => page.CopyBuildToCommand.ExecuteAsync(page.CopyTargets.First()));
        var copies = UiTestHost.Run(() => Repo.GetBuildsAsync("Lux"));
        var copy = copies.Single(b => b.Name == source.Name);
        Assert.That(copy.SkillOrder, Is.Empty, "skill order is champion-specific");
        Assert.That(copy.Runes.PrimaryPerks, Is.EqualTo(source.Model.Runes.PrimaryPerks));
        Assert.That(Vm.UndoLast(), Is.False, "the Open action of the copy toast is not an undo");
    }

    // ── Builds, notes and search ───────────────────────────────────────────────────────────────────

    [AvaloniaTest, Order(21)]
    public void Notes_show_formatting_and_checkboxes_tick_without_editing()
    {
        var window = Window();
        Vm.OpenChampion("Ahri", ChampionTab.Notes);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        page.Notes = "**Laning**\n- Look for picks with charm from fog\n- Hold R to dodge key abilities\n  - Zed R, Malzahar R\n\n**Checklist**\n[x] Buy control ward\n[ ] Ward river at 2:45\n\nRoam bot after first back.";
        UiTestHost.Settle(10);
        var editor = window.GetVisualDescendants().OfType<NotesEditor>().First(e => e.IsEffectivelyVisible);
        Assert.That(editor.IsEditing, Is.False, "shows the formatted view");
        Capture("07b-notes-formatted");
        var parts = editor.GetVisualDescendants().ToList();
        Assert.That(parts.OfType<TextBlock>().Any(t => ReferenceEquals(t.Foreground, Brushes.Gray) || (t.Inlines?.Any(i => ReferenceEquals(i.Foreground, Brushes.Gray)) ?? false))
                    || parts.OfType<Border>().Any(b => ReferenceEquals(b.Background, Brushes.Gray)), Is.False,
            "every colour comes from the theme (a missing theme resource falls back to grey)");

        var unticked = window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && Equals(b.Tag, "notecheck") && Equals(ToolTip.GetTip(b), "Mark as done"));
        var point = unticked.TranslatePoint(new Point(unticked.Bounds.Width / 2, unticked.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        UiTestHost.Settle(5);
        Assert.That(page.Notes, Does.Contain("[x] Ward river at 2:45"));
        Assert.That(editor.IsEditing, Is.False, "ticking doesn't open the editor");
    }

    [AvaloniaTest, Order(22)]
    public void Default_build_opens_first_and_builds_reorder_by_dragging()
    {
        Window();
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var assassins = page.Builds.First(b => b.Name == "vs Assassins");
        Assert.That(page.SelectedBuild!.Name, Is.EqualTo("Standard"), "no default yet: the first build");
        UiTestHost.Run(() => page.ToggleDefaultCommand.ExecuteAsync(assassins));
        Assert.That(assassins.IsDefault, Is.True);

        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        Vm.Rosters!.Groups.First(g => g.Name == "Middle").Entries.First(e => e.ChampionId == "Ahri").OpenCommand.Execute(null);
        UiTestHost.Settle(30);
        page = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(page.SelectedBuild!.Name, Is.EqualTo("vs Assassins"), "the default build opens first");
        page.SelectedTab = (int)ChampionTab.Builds;
        Capture("03b-default-build");

        var first = page.Builds[0];
        page.BuildDrop.Drop(page.Builds[1].DragData, first, after: false, copy: false);
        UiTestHost.Settle(10);
        Assert.That(page.Builds.Select(b => b.Name), Is.EqualTo(new[] { "vs Assassins", "Standard" }));
        var stored = UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri"));
        Assert.That(stored.Select(b => b.Name), Is.EqualTo(new[] { "vs Assassins", "Standard" }), "order saved");
        Assert.That(stored.Single(b => b.IsDefault).Name, Is.EqualTo("vs Assassins"));
    }

    [AvaloniaTest, Order(23)]
    public void Share_code_copies_and_pastes_a_build()
    {
        Window();
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var source = page.Builds.First(b => b.Name == "Standard");
        UiTestHost.Run(() => page.CopyShareCodeCommand.ExecuteAsync(source));
        UiTestHost.Settle(3);
        Assert.That(Vm.Toasts.Select(t => t.Message), Has.Some.StartsWith("Build code for \"Standard\" copied"));
        var count = page.Builds.Count;
        UiTestHost.Run(() => page.PasteShareCodeCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        Assert.That(page.Builds, Has.Count.EqualTo(count + 1));
        var pasted = page.Builds.Last();
        Assert.That(pasted.Name, Is.EqualTo("Standard"));
        Assert.That(pasted.Model.Runes.PrimaryPerks, Is.EqualTo(source.Model.Runes.PrimaryPerks));
        Assert.That(pasted.Model.Items.Blocks.SelectMany(b => b.Items), Is.EqualTo(source.Model.Items.Blocks.SelectMany(b => b.Items)));
        Assert.That(pasted.IsDefault, Is.False);
        Assert.That(page.SelectedBuild, Is.SameAs(pasted));
    }

    [AvaloniaTest, Order(24)]
    public void Quick_search_finds_text_in_notes()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        Vm.Palette.Open();
        Vm.Palette.Query = "charm";
        UiTestHost.WaitUntil(() => Vm.Palette.Results.Any(r => r.Subtitle.Contains("notes")), 5);
        var hit = Vm.Palette.Results.FirstOrDefault(r => r.Subtitle == "Ahri · champion notes");
        Assert.That(hit, Is.Not.Null, string.Join(" | ", Vm.Palette.Results.Select(r => r.Title + " / " + r.Subtitle)));
        Assert.That(hit!.Title, Does.Contain("charm"));
        Capture("12b-search-notes");
        Vm.Palette.ExecuteCommand.Execute(hit);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(page.Champion.Id, Is.EqualTo("Ahri"));
        Assert.That(page.IsNotesTab, Is.True);
    }

    // ── 1.3: rosters, selection, sorting, image, compare, what's new, diagnostics ─────────────────

    private static RostersView RostersView(Window window) => window.GetVisualDescendants().OfType<RostersView>().First(v => v.IsEffectivelyVisible);

    [AvaloniaTest, Order(25)]
    public void Rosters_can_be_created_and_switched()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var rosters = Vm.Rosters!;
        Assert.That(rosters.Rosters.Select(r => r.Name), Is.EqualTo(new[] { "My roster" }));
        var original = rosters.Groups.Select(g => g.Name).ToList();

        rosters.NewRosterName = "ARAM";
        UiTestHost.Run(() => rosters.NewRosterCommand.ExecuteAsync("Empty"));
        UiTestHost.Settle(10);
        Assert.That(rosters.RosterName, Is.EqualTo("ARAM"));
        Assert.That(rosters.Groups, Is.Empty);
        Assert.That(rosters.Rosters.Single(r => r.IsActive).Name, Is.EqualTo("ARAM"));

        var switcher = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "RosterSwitcher");
        switcher.Flyout!.ShowAt(switcher);
        UiTestHost.Settle(5);
        Capture("01e-roster-switcher");
        switcher.Flyout.Hide();

        UiTestHost.Run(() => rosters.SwitchRosterCommand.ExecuteAsync(rosters.Rosters.First(r => r.Name == "My roster")));
        UiTestHost.Settle(10);
        Assert.That(rosters.Groups.Select(g => g.Name), Is.EqualTo(original), "back to the first roster");
        Assert.That(UiTestHost.Run(() => Repo.GetRostersAsync()), Has.Count.EqualTo(2));

        // Delete the empty one again (without the confirmation dialog: straight through the repository).
        var aram = rosters.Rosters.First(r => r.Name == "ARAM");
        Assert.That(UiTestHost.Run(() => Repo.DeleteRosterAsync(aram.Id)), Is.True);
        UiTestHost.Run(() => rosters.ReloadAsync());
        Assert.That(rosters.Rosters, Has.Count.EqualTo(1));
    }

    [AvaloniaTest, Order(26)]
    public void Ctrl_click_selects_cards_and_the_selection_moves_together()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        UiTestHost.Settle(5);
        var rosters = Vm.Rosters!;
        rosters.ClearSelection();
        var cards = window.GetVisualDescendants().OfType<Border>()
            .Where(b => b.Classes.Contains("rostercard") && b.DataContext is RosterEntryViewModel { Group.Name: "Support" } && b.IsEffectivelyVisible)
            .ToList();
        Assert.That(cards, Has.Count.GreaterThanOrEqualTo(2));
        foreach (var card in cards.Take(2))
        {
            var point = card.TranslatePoint(new Point(card.Bounds.Width / 2, 12), window)!.Value;
            window.MouseDown(point, MouseButton.Left, RawInputModifiers.Control);
            window.MouseUp(point, MouseButton.Left, RawInputModifiers.Control);
            UiTestHost.Settle(2);
        }
        Assert.That(rosters.SelectionCount, Is.EqualTo(2), "Ctrl+click selects instead of opening");
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Rosters));
        Capture("01f-multi-select");

        var picked = rosters.SelectedEntries.Select(e => e.ChampionId).ToList();
        var bottom = rosters.Groups.First(g => g.Name == "Bottom");
        UiTestHost.Run(() => rosters.CopySelectionCommand.ExecuteAsync(bottom));
        UiTestHost.Settle(10);
        Assert.That(bottom.Entries.Select(e => e.ChampionId), Is.SupersetOf(picked), "copied together");
        Assert.That(rosters.Groups.First(g => g.Name == "Support").Entries.Select(e => e.ChampionId), Is.SupersetOf(picked), "copy keeps the originals");
        Assert.That(rosters.HasSelection, Is.False);

        // Select the copies and remove them in one go (Delete key), then undo.
        foreach (var e in bottom.Entries.Where(e => picked.Contains(e.ChampionId))) e.IsSelected = true;
        rosters.UpdateSelection();
        Assert.That(Vm.HandleShortcut(Key.Delete, KeyModifiers.None, typing: false), Is.True);
        UiTestHost.Settle(10);
        Assert.That(bottom.Entries.Select(e => e.ChampionId), Has.None.AnyOf(picked.ToArray()));
        Assert.That(Vm.HandleShortcut(Key.Z, KeyModifiers.Control, typing: false), Is.True);
        UiTestHost.Settle(20);
        Assert.That(Vm.Rosters!.Groups.First(g => g.Name == "Bottom").Entries.Select(e => e.ChampionId), Is.SupersetOf(picked), "undo restores all of them");
        // Leave Bottom as it was for later tests.
        foreach (var e in Vm.Rosters!.Groups.First(g => g.Name == "Bottom").Entries.Where(e => picked.Contains(e.ChampionId))) e.IsSelected = true;
        Vm.Rosters!.UpdateSelection();
        UiTestHost.Run(() => Vm.Rosters!.RemoveSelectionCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
    }

    [AvaloniaTest, Order(27)]
    public void Pool_sorts_by_newest_and_the_roster_saves_as_an_image()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var pool = Vm.Rosters!.Pool;
        pool.SetSortCommand.Execute("Newest");
        Assert.That(pool.Tiles[0].Champion.Key, Is.EqualTo(Game.Champions.Max(c => c.Key)));
        pool.SetSortCommand.Execute("Class");
        Assert.That(pool.Tiles[0].Champion.Tags.First(), Is.EqualTo("Assassin"));
        pool.SetSortCommand.Execute("A–Z");
        Assert.That(pool.Tiles[0].Name, Is.EqualTo("Aatrox"));

        using var bitmap = UiTestHost.Run(() => RostersView(window).RenderImageAsync(), 30);
        Assert.That(bitmap.PixelSize.Width, Is.GreaterThan(1000));
        bitmap.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "14-roster-image.png"));
    }

    [AvaloniaTest, Order(28)]
    public void Compare_shows_two_champions_and_their_head_to_head()
    {
        Window();
        Vm.OpenCompare("Ahri", "Veigar");
        UiTestHost.Settle(40);
        var page = (CompareViewModel)Vm.CurrentPage!;
        Assert.That(page.Left.Champion!.Id, Is.EqualTo("Ahri"));
        Assert.That(page.Right.Champion!.Id, Is.EqualTo("Veigar"));
        Assert.That(page.Left.HasBuild, Is.True);
        Assert.That(page.Left.Blocks, Is.Not.Empty);
        Assert.That(page.HeadToHead.Select(h => h.Text), Has.Some.StartsWith("Ahri is good against Veigar"));
        Capture("15-compare");
        UiTestHost.Run(() => page.SwapCommand.ExecuteAsync(null));
        Assert.That(page.Left.Champion!.Id, Is.EqualTo("Veigar"));
    }

    [AvaloniaTest, Order(29)]
    public void Whats_new_diagnostics_saved_indicator_and_reduce_motion()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        Vm.ShowWhatsNew();
        UiTestHost.Settle(5);
        Assert.That(Vm.WhatsNew, Is.Not.Null);
        Assert.That(Vm.WhatsNew!.Entries.First().Version, Is.EqualTo(typeof(RosterControl.UI.App).Assembly.GetName().Version!.ToString(3)), "the newest changelog section is this version");
        Capture("16-whats-new");
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        UiTestHost.Settle(3);
        Assert.That(Vm.WhatsNew, Is.Null, "Esc closes it");

        var diagnostics = UiTestHost.Run(() => Vm.Settings!.BuildDiagnosticsAsync());
        Assert.That(diagnostics, Does.StartWith("Roster Control diagnostics"));
        Assert.That(diagnostics, Does.Contain("Version:").And.Contain("roster(s)"));
        Assert.That(diagnostics, Does.Not.Contain(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "the Windows user name is hidden");

        UiTestHost.Run(() => Repo.SaveProfileAsync("Thresh", "Hook from fog.", []));
        UiTestHost.Settle(3);
        Assert.That(Vm.ShowSaved, Is.True, "Saved indicator after a write");

        Vm.ReduceMotion = true;
        UiTestHost.Settle(2);
        Assert.That(window.AppView.Classes, Does.Contain("reducedmotion"));
        Vm.ReduceMotion = false;
        Assert.That(window.AppView.Classes, Does.Not.Contain("reducedmotion"));
    }

    // ── Hover preview, patch review, edge scrolling ───────────────────────────────────────────────

    [AvaloniaTest, Order(30)]
    public void Hovering_a_roster_card_previews_its_default_build()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        UiTestHost.Settle(5);
        var ahri = Vm.Rosters!.Groups.First(g => g.Name == "Middle").Entries.First(e => e.ChampionId == "Ahri");
        UiTestHost.Run(() => ahri.LoadPreviewAsync());
        var preview = ahri.Preview!;
        Assert.That(preview.HasBuild, Is.True);
        Assert.That(preview.BuildName, Is.EqualTo("vs Assassins"), "the default build for Middle (set in an earlier test)");
        Assert.That(preview.IsDefault, Is.True);
        Assert.That(preview.Items, Is.Not.Empty);
        Assert.That(preview.Spells, Has.Count.EqualTo(2));

        var amumu = Vm.Rosters!.Groups.First(g => g.Name == "Jungle").Entries.First(e => e.ChampionId == "Amumu");
        UiTestHost.Run(() => amumu.LoadPreviewAsync());
        Assert.That(amumu.Preview!.HasBuild, Is.False);

        var card = window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("rostercard") && b.DataContext == ahri);
        ToolTip.SetIsOpen(card, true);
        UiTestHost.Settle(5);
        Capture("01g-card-preview");
        ToolTip.SetIsOpen(card, false);
    }

    [AvaloniaTest, Order(31)]
    public void Builds_changed_by_a_patch_are_listed_for_review()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        UiTestHost.Run(() => Vm.RefreshPatchReviewAsync(), 60);
        var review = Vm.Review;
        var entry = review.Entries.FirstOrDefault(e => e.ChampionName == "Ahri" && e.BuildName == "vs Assassins");
        Assert.That(entry, Is.Not.Null, "saved on 16.10 with items that changed since");
        Assert.That(entry!.Changes, Is.Not.Empty);
        Assert.That(review.ShowBanner, Is.True);
        Capture("01h-patch-review-banner");

        Vm.OpenPatchReview();
        UiTestHost.Settle(30);
        var page = (PatchReviewViewModel)Vm.CurrentPage!;
        Capture("17-patch-review");

        var before = review.Count;
        UiTestHost.Run(() => page.MarkReviewedCommand.ExecuteAsync(entry));
        UiTestHost.Settle(3);
        Assert.That(review.Count, Is.EqualTo(before - 1));
        Assert.That(UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Single(b => b.Name == "vs Assassins").GameVersion, Is.EqualTo(Game.Version));

        Assert.That(Vm.HandleShortcut(Key.Z, KeyModifiers.Control, typing: false), Is.True, "Ctrl+Z undoes it");
        UiTestHost.Settle(30);
        Assert.That(review.Entries.Select(e => e.BuildName), Does.Contain("vs Assassins"));
        Assert.That(UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Single(b => b.Name == "vs Assassins").GameVersion, Is.EqualTo("16.10.1"));
    }

    /// <summary>
    /// The fake Worker's patch changes (Ahri nerfed, Annie buffed, Zed adjusted) and OP.GG days split across this patch
    /// and the last, with Ahri mid 3 points down; off again for the tests after.
    /// </summary>
    private static void ShowPatchChanges(bool on)
    {
        var fake = (FakePatchChanges)UiTestHost.Services.GetRequiredService<IPatchChangesService>();
        var meta = (FakeMetaStats)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IMetaStatsService>();
        var patch = MainWindowViewModel.PatchOf(Game.Version);
        fake.Enabled = on;
        meta.PatchSplit = on ? (FakePatchChanges.PreviousOf(patch), patch, 4, 0.03) : null;
        UiTestHost.Services.GetRequiredService<PreferencesStore>().Set(MainWindowViewModel.ChampionsSeenKey, "");
        if (!on) UiTestHost.Run(() => Vm.RefreshPatchReviewAsync(), 60);
    }

    [AvaloniaTest, Order(31)]
    public void Patch_review_lists_champion_changes_yours_first()
    {
        var window = Window();
        var patch = MainWindowViewModel.PatchOf(Game.Version);
        ShowPatchChanges(true);
        try
        {
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            UiTestHost.Run(() => Vm.RefreshPatchReviewAsync(), 60);
            var review = Vm.Review;
            Assert.That(review.Changes!.Patch, Is.EqualTo(patch));
            Assert.That(review.YourChampions.Select(c => c.ChampionId), Is.EqualTo(new[] { "Ahri" }), "on a roster: first");
            Assert.That(review.OtherChampions.Select(c => c.ChampionId), Is.EqualTo(new[] { "Annie", "Zed" }));

            var ahri = review.YourChampions[0];
            Assert.That((ahri.IsNerf, ahri.OverallText), Is.EqualTo((true, "Nerfed")));
            Assert.That(ahri.Lines.Select(l => $"{l.SlotText} · {l.Label}: {l.ChangeText}"), Is.EqualTo(new[]
            {
                "Stats · Armor: 21 → 19",
                "Q · Total damage: 40/65/90/115/140 (+45% AP) → 35/60/85/110/135 (+45% AP)",
            }));
            var annie = review.OtherChampions[0];
            Assert.That((annie.IsBuff, annie.Lines.Single().Label, annie.Lines.Single().ChangeText), Is.EqualTo((true, "Cooldown", "8 → 8/7.5/7/6.5/6")));
            var zed = review.OtherChampions[1];
            Assert.That((zed.IsAdjusted, zed.Lines[1].ChangeText), Is.EqualTo((true, "new: 25% AD")));

            // OP.GG: in the role you play it, last patch's final numbers against this patch so far; 3 points down is flagged.
            Assert.That(ahri.Moves.Select(m => m.Position), Is.EqualTo(new[] { Position.Middle }));
            Assert.That(ahri.Moves[0].IsDown, Is.True);
            Assert.That(ahri.HasDrop, Is.True);
            Assert.That(ahri.DropText, Does.StartWith("Win rate down ").And.EndWith($" points in {Position.Middle.DisplayName()} since last patch"));
            Assert.That(annie.Moves.Select(m => m.Position), Is.EqualTo(new[] { Position.Middle }), "not yours: its main role");
            Assert.That(annie.HasDrop, Is.False, "only yours are flagged");
            Assert.That(review.MetaNote, Does.Contain("(4 days)"));

            // The banner counts your changed champions until Patch review is opened.
            Assert.That(review.ShowBanner, Is.True);
            Assert.That(review.BannerText, Does.StartWith($"1 of your champions changed in patch {patch}"));
            UiTestHost.Settle(5);
            Capture("17b-patch-banner-champions");

            Vm.OpenPatchReview();
            UiTestHost.Settle(30);
            var page = (PatchReviewViewModel)Vm.CurrentPage!;
            ahri = review.YourChampions[0]; // worked out again when the page opened
            Assert.That(review.ChampionsSeen, Is.True);
            Assert.That(review.BannerText, Does.Not.Contain("of your champions"));
            Assert.That(window.GetVisualDescendants().OfType<Border>().Count(b => b.Tag is "Ahri" or "Annie" or "Zed" && b.IsEffectivelyVisible), Is.EqualTo(3));
            Assert.That(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "FindAlternatives" && b.IsEffectivelyVisible).DataContext, Is.SameAs(ahri));
            Capture("17a-patch-review-champions");

            // Items, runes and summoner spells: A–Z, the same cards as Next patch; the chips pick what's listed.
            Assert.That(review.Items.Select(r => r.Name), Is.EqualTo(new[] { "Abyssal Mask", "Iceborn Gauntlet" }));
            Assert.That((review.Runes.Single().Name, review.Spells.Single().Name), Is.EqualTo(("Electrocute", "Flash")));
            var iceborn = review.Items[1];
            Assert.That((iceborn.IsBuff, iceborn.Lines.Single().ChangeText), Is.EqualTo((true, "15 → 20")));
            Assert.That(iceborn.TextParts.Where(p => p.Kind == WordChange.Added).Select(p => p.Text.Trim()), Is.EqualTo(new[] { "larger" }));
            Assert.That(iceborn.CanOpen, Is.False, "items have nothing to open");
            Assert.That(review.OthersCaption, Does.Contain($"since {FakePatchChanges.PreviousOf(patch)}"));
            bool Shown(string name) => window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);
            Assert.That(Shown("ItemChanges") && Shown("RuneChanges") && Shown("SpellChanges") && Shown("ChampionChanges"), Is.True, "nothing picked: everything");
            page.ShowItems = true;
            UiTestHost.Settle(5);
            Assert.That((Shown("ItemChanges"), Shown("RuneChanges"), Shown("ChampionChanges")), Is.EqualTo((true, false, false)));
            window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "ReviewScroll").Offset = default;
            UiTestHost.Settle(5);
            Capture("17d-patch-review-items");
            page.ShowItems = false;
            UiTestHost.Settle(5);

            // "Find alternatives": the Meta table for the role, best win rate first.
            UiTestHost.Run(() => page.FindAlternativesCommand.ExecuteAsync(ahri));
            UiTestHost.Settle(5);
            Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Stats));
            Assert.That((Vm.Stats!.SelectedRole, Vm.Stats.SortKey, Vm.Stats.Descending), Is.EqualTo((Position.Middle.DisplayName(), "winrate", true)));

            // The champion page says what changed; its pill opens Patch review at it.
            Vm.OpenChampion("Ahri", ChampionTab.Abilities);
            UiTestHost.Settle(20);
            var detail = (ChampionDetailViewModel)Vm.CurrentPage!;
            Assert.That(detail.PatchChangeText, Is.EqualTo($"Nerfed in patch {patch}"));
            Assert.That(detail.PatchChangeTip, Does.Contain("Q · Total damage: 40/65/90/115/140 (+45% AP) → 35/60/85/110/135 (+45% AP)"));
            Assert.That(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "HeroPatchChange").IsEffectivelyVisible, Is.True);
            Capture("17c-champion-patch-pill");
            detail.OpenPatchChangesCommand.Execute(null);
            UiTestHost.Settle(30);
            Assert.That(((PatchReviewViewModel)Vm.CurrentPage!).Focus, Is.EqualTo("Ahri"));

            Vm.OpenChampion("Garen", ChampionTab.Abilities);
            UiTestHost.Settle(10);
            Assert.That(((ChampionDetailViewModel)Vm.CurrentPage!).HasPatchChange, Is.False, "unchanged: no pill");
        }
        finally
        {
            ShowPatchChanges(false);
        }
        Assert.That((Vm.Review.Changes, Vm.Review.YourChampions.Count), Is.EqualTo(((PatchChanges?)null, 0)));
    }

    [AvaloniaTest, Order(32)]
    public void Dragging_past_the_edge_scrolls_the_board()
    {
        Assert.That(Dnd.Speed(200, 400), Is.Zero, "middle: no scrolling");
        Assert.That(Dnd.Speed(40, 400), Is.LessThan(0).And.GreaterThan(-10), "inside the edge zone: slow");
        Assert.That(Dnd.Speed(-200, 400), Is.EqualTo(-38), "far past the edge: fastest");
        Assert.That(Dnd.Speed(399, 400), Is.GreaterThan(Dnd.Speed(360, 400)), "faster nearer the edge");

        var window = Window(1280, 760);
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        UiTestHost.Settle(10);
        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "GroupsScroller");
        Assert.That(scroller.Extent.Width, Is.GreaterThan(scroller.Viewport.Width), "the groups overflow at this size");
        scroller.Offset = new Vector(0, 0);
        var tile = window.GetVisualDescendants().OfType<Border>().First(b => Dnd.GetPayload(b) is ChampionDragData { Origin: null, Champion.Id: "Annie" });
        var start = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), window)!.Value;
        var outside = new Point(window.Bounds.Width + 60, 400); // past the window's right edge
        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        try
        {
            for (var i = 1; i <= 10; i++)
            {
                window.MouseMove(new Point(start.X + (outside.X - start.X) * i / 10, start.Y + (outside.Y - start.Y) * i / 10), RawInputModifiers.LeftMouseButton);
                UiTestHost.Settle(1);
            }
            UiTestHost.WaitUntil(() => scroller.Offset.X > 0, 5);
            Assert.That(scroller.Offset.X, Is.GreaterThan(0), "kept scrolling with the pointer outside the window");
        }
        finally
        {
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None); // cancel the drag
            window.MouseUp(outside, MouseButton.Left);
            UiTestHost.Settle(5);
        }
        Assert.That(Vm.Rosters!.Groups.SelectMany(g => g.Entries).Count(e => e.ChampionId == "Annie"), Is.Zero, "cancelled, nothing added");
        Window();
    }

    [AvaloniaTest, Order(33)]
    public void Not_in_roster_filter_shows_unplaced_champions()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Champions));
        var library = Vm.Library!;
        var placed = Vm.Rosters!.Groups.SelectMany(g => g.Entries).Select(e => e.ChampionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.That(placed, Is.Not.Empty);
        try
        {
            library.OnlyRoster = true;
            library.NotInRoster = true;
            Assert.That(library.OnlyRoster, Is.False, "the two roster filters exclude each other");
            UiTestHost.Settle(5);
            var shown = library.Browser.Tiles.Select(t => t.Id).ToList();
            Assert.That(shown, Has.Count.EqualTo(Game.Champions.Count - placed.Count));
            Assert.That(shown.Intersect(placed, StringComparer.OrdinalIgnoreCase), Is.Empty);
            Assert.That(library.Browser.HasActiveFilters, Is.True);
            Capture("33-not-in-roster");
            library.Browser.ClearFiltersCommand.Execute(null);
            Assert.That(library.NotInRoster, Is.False, "Clear filters resets it");
        }
        finally
        {
            library.OnlyRoster = false;
            library.NotInRoster = false;
        }
    }

    [AvaloniaTest, Order(34)]
    public void Abilities_tab_shows_numbers_from_the_game_files()
    {
        Window();
        Vm.OpenChampion("Ahri", ChampionTab.Abilities);
        UiTestHost.Settle(5);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(page.IsAbilitiesTab, Is.True);
        var abilities = page.Abilities;
        UiTestHost.WaitUntil(() => abilities.Abilities.Any(a => a.HasValues), 17);
        Assert.That(abilities.Abilities.Select(a => a.Slot), Is.EqualTo(new[] { 'P', 'Q', 'W', 'E', 'R' }));
        var q = abilities.Abilities.Single(a => a.Slot == 'Q');
        Assert.That(q.Stats.Select(st => st.Label), Is.EqualTo(new[] { "Cooldown", "Cost", "Range" }));
        Assert.That(q.Values.Select(v => v.Text), Has.Some.Contains("% AP"), "damage with its AP ratio");
        Assert.That(abilities.Note, Does.Contain("game files"));
        Capture("34-champion-abilities");

        // The same numbers show in the skill order tooltips.
        page.SelectedTab = (int)ChampionTab.Builds;
        page.SelectedBuild!.EditorTab = 2;
        var spells = page.SelectedBuild.SpellsSkills;
        UiTestHost.WaitUntil(() => spells.SkillRows[0].Detail?.HasValues == true, 9);
        Assert.That(spells.SkillRows[0].Detail!.Values, Is.Not.Empty);
        page.SelectedBuild.EditorTab = 0;
        page.SelectedTab = (int)ChampionTab.Builds;
    }

    [AvaloniaTest, Order(35)]
    public void Quick_look_window_shows_the_default_build()
    {
        var window = Window();
        Vm.OpenQuickLook("Ahri", Position.Middle);
        UiTestHost.Settle(10);
        var quick = Vm.QuickLook;
        UiTestHost.WaitUntil(() => quick.SelectedBuild is not null, 9);
        var ql = window.QuickLookWindow!;
        Assert.That(ql.IsVisible, Is.True);
        Assert.That(ql.Topmost, Is.True, "always on top by default");
        Assert.That(quick.ChampionName, Is.EqualTo("Ahri"));
        var expected = BuildSelection.PickDefault(UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")), Position.Middle)!;
        Assert.That(quick.SelectedBuild!.Build.Id, Is.EqualTo(expected.Id), "the Mid default, like opening Ahri from the Mid group");
        Assert.That(quick.Builds, Has.Count.GreaterThan(1), "build switcher");

        // Switch to the full build (the seeded default "vs Assassins" has no skill order).
        quick.SelectBuildCommand.Execute(quick.Builds.First(b => b.Build.Name == "Standard"));
        Assert.That(quick.SelectedBuild!.Build.Name, Is.EqualTo("Standard"));
        UiTestHost.WaitUntil(() => quick.MaxOrder.Any(m => m.HasAbility), 9);
        Assert.That(quick.Blocks.Single(b => b.IsCore).Name, Is.EqualTo("Core Build"));
        Assert.That(quick.CoreTotals, Does.Contain("gold"));
        Assert.That(quick.SkillCells, Has.Count.EqualTo(18));
        Assert.That(quick.MaxOrder.First().Slot, Is.EqualTo('Q'));
        Assert.That(quick.MaxOrder.First().Ability!.Values, Is.Not.Empty, "hover shows the ability's numbers");
        UiTestHost.Settle(5);
        CaptureWindow(ql, "35-quick-look");

        quick.Search = "lux";
        Assert.That(quick.Results.First().Name, Is.EqualTo("Lux"));
        UiTestHost.Run(() => quick.PickFirstCommand.ExecuteAsync(null));
        Assert.That(quick.ChampionName, Is.EqualTo("Lux"));
        Assert.That(quick.Builds, Has.Count.EqualTo(UiTestHost.Run(() => Repo.GetBuildsAsync("Lux")).Count));
        Assert.That(quick.Search, Is.Empty);
        ql.Hide();
        Window();
    }

    [AvaloniaTest, Order(36)]
    public void Quick_look_shortcut_can_be_changed()
    {
        Window();
        Assert.That(Vm.QuickLookHotkey, Is.EqualTo(MainWindowViewModel.DefaultQuickLookHotkey));
        Vm.RecordHotkeyCommand.Execute(null);
        Assert.That(Vm.IsRecordingHotkey, Is.True);
        Vm.RecordHotkeyKey(Key.LeftCtrl, KeyModifiers.Control);
        Assert.That(Vm.IsRecordingHotkey, Is.True, "modifiers alone: still waiting");
        Vm.RecordHotkeyKey(Key.Q, KeyModifiers.None);
        Assert.That(Vm.HotkeyStatus, Does.Contain("Ctrl, Alt or Win"), "a shortcut needs a modifier");
        Vm.RecordHotkeyKey(Key.F9, KeyModifiers.Control | KeyModifiers.Alt);
        Assert.That(Vm.IsRecordingHotkey, Is.False);
        Assert.That(Vm.QuickLookHotkey, Is.EqualTo("Ctrl+Alt+F9"));
        Assert.That(Vm.Preferences.Get("quicklook.hotkey", ""), Is.EqualTo("Ctrl+Alt+F9"));
        Vm.RecordHotkeyCommand.Execute(null);
        Vm.RecordHotkeyKey(Key.Escape, KeyModifiers.None);
        Assert.That(Vm.QuickLookHotkey, Is.EqualTo("Ctrl+Alt+F9"), "Esc cancels");
        Vm.ResetHotkeyCommand.Execute(null);
        Assert.That(Vm.QuickLookHotkey, Is.EqualTo("Ctrl+Shift+Space"));

        Assert.That(HotkeyText.TryParse("Ctrl+Shift+Space", out var gesture), Is.True);
        Assert.That(HotkeyText.Format(gesture), Is.EqualTo("Ctrl+Shift+Space"));
        Assert.That(HotkeyText.TryParse("Q", out _), Is.False);
        Assert.That(HotkeyText.TryParse("nonsense+", out _), Is.False);
        Assert.That(HotkeyText.VirtualKey(Key.A), Is.EqualTo(0x41u));
        Assert.That(HotkeyText.VirtualKey(Key.F1), Is.EqualTo(0x70u));
        Assert.That(HotkeyText.VirtualKey(Key.D5), Is.EqualTo(0x35u));

        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        Capture("36-settings-quick-look");
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
    }

    [AvaloniaTest, Order(37)]
    public void Ability_calculator_shows_numbers_for_a_level_and_items()
    {
        Window();
        Vm.OpenChampion("Ahri", ChampionTab.Abilities);
        UiTestHost.Settle(5);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var calc = page.Abilities.Calculator!;
        Assert.That(calc, Is.Not.Null, "Ahri has base stats");
        UiTestHost.WaitUntil(() => page.Abilities.RuneNumbers is not null && page.Abilities.Abilities.Any(a => a.HasValues), 17);
        calc.SelectedChoice = calc.BuildChoices.First(c => c.Name == "Standard");
        calc.Level = 11;
        UiTestHost.Settle(3);

        // Core block ticked by default: Luden's, Sorcerer's Shoes, Shadowflame, Rabadon's, Zhonya's.
        Assert.That(calc.Items.Count(i => i.IsOn), Is.EqualTo(5));
        var ap = calc.Stats.Single(s => s.Label == "Ability power");
        Assert.That(double.Parse(ap.Value.Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture), Is.GreaterThan(300), "item AP plus the adaptive shard");
        Assert.That(calc.RanksText, Does.Contain("Q 5").And.Contain("R 2"), "QWEQQRQWQWR… at level 11");
        var q = page.Abilities.Abilities.Single(a => a.Slot == 'Q');
        Assert.That(q.RankText, Is.EqualTo("Rank 5 of 5 at level 11"));
        Assert.That(q.Rows.Where(r => r.HasResult), Is.Not.Empty, "Q's damage is calculated");
        var haste = calc.Stats.Single(s => s.Label == "Ability haste").Value;
        var w = page.Abilities.Abilities.Single(a => a.Slot == 'W');
        if (haste != "0") Assert.That(w.Stats.Single(s => s.Label == "Cooldown").Value, Does.Contain($"with {haste} haste"), "cooldown with the items' ability haste");
        else Assert.That(w.Stats.Single(s => s.Label == "Cooldown").Value, Does.StartWith(w.Info.CooldownText.Split('/')[2].TrimEnd('s') + "s"), "W rank 3 at level 11");
        var electrocute = calc.Runes.Single(r => r.IsKeystone);
        Assert.That(electrocute.Name, Is.EqualTo("Electrocute"));
        Assert.That(electrocute.Rows.Where(r => r.HasResult), Is.Not.Empty, "keystone damage from the game files");
        Capture("37-ability-calculator");

        // Fewer items: less AP; level 1: R isn't learned yet.
        var before = q.Rows.First(r => r.HasResult).Result;
        calc.NoItemsCommand.Execute(null);
        Assert.That(calc.ItemsText, Is.EqualTo("No items counted"));
        Assert.That(q.Rows.First(r => r.HasResult).Result, Is.Not.EqualTo(before));
        calc.Level = 1;
        Assert.That(page.Abilities.Abilities.Single(a => a.Slot == 'R').IsNotLearned, Is.True);
        Assert.That(Vm.Preferences.Get(AbilityCalculatorPrefsKey, new AbilityCalculatorViewModel.CalculatorPrefs()).Level, Is.EqualTo(1), "the level is remembered");
        calc.AllItemsCommand.Execute(null);
        calc.Level = 11;
        page.SelectedTab = (int)ChampionTab.Builds;
    }

    private const string AbilityCalculatorPrefsKey = "abilities.calc";

    private static void Sort(ItemsViewModel items, string key) => items.SelectedSortOption = items.SortOptions.Single(o => o.Key == key);

    [AvaloniaTest, Order(38)]
    public void Items_page_shows_gold_efficiency_and_the_builds_using_an_item()
    {
        var window = Window();
        Vm.Palette.Open();
        Vm.Palette.Query = "rabadon";
        UiTestHost.Settle(3);
        var result = Vm.Palette.Results.First(r => r.Subtitle.StartsWith("Item"));
        Assert.That(result.Title, Is.EqualTo("Rabadon's Deathcap"));
        Vm.Palette.ExecuteCommand.Execute(result);
        UiTestHost.Settle(10);
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Items));
        var items = Vm.Items!;
        Assert.That(items.Selected!.Name, Is.EqualTo("Rabadon's Deathcap"));
        Assert.That(items.HasEfficiency, Is.True, "AP is valued from Amplifying Tome");
        Assert.That(items.EfficiencyText, Does.Contain("gold efficient"));
        Assert.That(items.UsageRows.Select(u => u.Text), Has.Some.EqualTo("Ahri · Standard"));
        Assert.That(items.Selected.BuildCount, Is.EqualTo(items.UsageRows.Count));

        // Stat filters combine; "In my builds" keeps only used items.
        items.ClearFiltersCommand.Execute(null);
        var all = items.Tiles.Count;
        var apFilter = items.StatFilters.First(f => f.Name == "Ability Power");
        var ap = apFilter.Column;
        apFilter.IsOn = true;
        Assert.That(items.Tiles.Count, Is.LessThan(all));
        Assert.That(items.Tiles.All(t => t.Value(ap) > 0), Is.True);
        items.OnlyInBuilds = true;
        Assert.That(items.Tiles.All(t => t.BuildCount > 0), Is.True);
        Assert.That(items.Tiles.Select(t => t.Name), Has.Some.EqualTo("Rabadon's Deathcap"));
        items.OnlyInBuilds = false;
        Sort(items, "Gold efficiency");
        var percents = items.Tiles.Where(t => t.HasEfficiency).Select(t => t.Efficiency!.Percent).ToList();
        Assert.That(percents, Is.Ordered.Descending);
        Capture("38-items");

        // A minimum: at least 100 AP.
        var withAp = items.Tiles.Count;
        apFilter.MinimumText = "100";
        Assert.That(items.Tiles.Count, Is.LessThan(withAp).And.GreaterThan(0));
        Assert.That(items.Tiles.All(t => t.Value(ap) >= 100), Is.True);
        Assert.That(items.FilterChips.Select(c => c.Label), Has.Member("AP ≥ 100"));
        apFilter.MinimumText = "";
        Assert.That(items.Tiles, Has.Count.EqualTo(withAp), "an empty minimum is any amount");

        // Sorting by a stat (most first), its value on each tile; then per 1,000 gold, the cheapest sources first.
        items.ClearFiltersCommand.Execute(null);
        Sort(items, "Ability Power");
        Assert.That(items.Descending, Is.True);
        var amounts = items.Tiles.Select(t => t.Value(ap)).TakeWhile(v => v is not null).ToList();
        Assert.That(amounts, Is.Ordered.Descending);
        Assert.That(amounts, Has.Count.EqualTo(items.Tiles.Count(t => t.Value(ap) is not null)), "items without AP last");
        Assert.That(items.Tiles[0].SortValueText, Does.EndWith(" AP"));
        Assert.That(items.Tiles[^1].SortValueText, Is.EqualTo("—"));
        items.PerThousandGold = true;
        var perGold = items.Tiles.Select(t => t.Value(ap, perThousandGold: true)).TakeWhile(v => v is not null).ToList();
        Assert.That(perGold, Is.Ordered.Descending);
        Assert.That(perGold[0], Is.EqualTo(items.Tiles[0].Value(ap)!.Value * 1000 / items.Tiles[0].Item.TotalGold).Within(1e-9));
        Assert.That(items.Tiles[0].SortValueText, Does.EndWith("AP per 1k gold"));
        items.PerThousandGold = false;
        items.ToggleDirectionCommand.Execute(null);
        Assert.That(items.Tiles.Select(t => t.Value(ap)).TakeWhile(v => v is not null), Is.Ordered.Ascending, "least first; still without AP last");

        // The table: the picked columns plus the ones filtered or sorted by; a header sorts, again flips.
        items.IsTableView = true;
        var lethality = items.StatFilters.First(f => f.Name == "Lethality");
        lethality.IsOn = true;
        Assert.That(items.ShownHeaders.Select(h => h.Column.Key), Is.SupersetOf(new[] { "Attack Damage", "Ability Power", "Health", "Lethality" }));
        Assert.That(items.Tiles.All(t => t.Cells.Count == items.ShownHeaders.Count), Is.True);
        var header = items.ShownHeaders.First(h => h.Column.Name == "Lethality");
        header.SortCommand.Execute(null);
        Assert.That((items.SortKey, items.Descending, header.Text), Is.EqualTo(("Lethality", true, "Lethality ▼")));
        header.SortCommand.Execute(null);
        Assert.That(items.Descending, Is.False);
        lethality.IsOn = false;
        items.ColumnChoices.First(c => c.Column.Key == "Armor").IsOn = false;
        Assert.That(items.ShownHeaders.Select(h => h.Column.Key), Does.Not.Contain("Armor"));
        items.ResetColumnsCommand.Execute(null);
        Assert.That(items.ShownHeaders.Select(h => h.Column.Key), Does.Contain("Armor"));

        // Effects from the passives, and the stats passives grant in their own columns (never in the item's stats).
        var onHit = items.EffectFilters.First(f => f.Effect == ItemEffect.OnHit);
        onHit.IsOn = true;
        Assert.That(items.Tiles.Select(t => t.Name), Has.Member("Blade of The Ruined King").And.Member("Kraken Slayer"));
        Assert.That(items.Tiles.All(t => t.Effects.Contains(ItemEffect.OnHit)), Is.True);
        onHit.IsOn = false;
        Sort(items, "passive:Move Speed");
        Assert.That(items.Tiles[0].PassiveStats.Any(s => s.Name == "Move Speed" && !s.IsPercent), Is.True);
        Assert.That(items.Columns.Single(c => c.Key == "passive:Move Speed").Header, Is.EqualTo("MS (passive)"));
        var force = items.Tiles.First(t => t.Name == "Force of Nature");
        Assert.That(force.PassiveText, Is.EqualTo("70 Magic Resist, 6% Move Speed"));
        Assert.That(force.Value(items.Columns.First(c => c.Key == "Magic Resist")), Is.EqualTo(55), "the passive's MR isn't added to its stats");

        // What changed since the previous patch, compared once its items are downloaded (cached here).
        Assert.That(Game.PreviousPatch, Is.Not.Null);
        WaitFor(() => items.Tiles.Any(t => t.IsChanged));
        Sort(items, "Changed this patch");
        Assert.That(items.Tiles[0].IsChanged, Is.True);
        Assert.That(items.Tiles[0].ChangeText, Does.StartWith("Changed since patch ").Or.StartWith("New since patch "));
        var rabadon = Game.ShopItems.First(i => i.Name == "Rabadon's Deathcap");
        var before = Game.Items.ToDictionary(kv => kv.Key, kv => kv.Value);
        before[rabadon.Id] = rabadon with { TotalGold = rabadon.TotalGold - 100 };
        before.Remove(Game.ShopItems.First(i => i.Name == "Kraken Slayer").Id);
        items.ApplyChanges("16.0.1", before);
        Assert.That(items.Tiles.Where(t => t.IsChanged).Select(t => t.ChangeText), Is.EquivalentTo(new[]
        {
            $"Changed since patch 16.0: Cost {rabadon.TotalGold - 100:N0} → {rabadon.TotalGold:N0}",
            "New since patch 16.0",
        }));
        items.Show(rabadon.Id);
        UiTestHost.Settle(3);
        items.IsTableView = true;
        Sort(items, "Ability Power");
        Capture("38b-items-table");
        items.IsTableView = false;

        // Filters saved before 1.17 named the stat only: Move Speed then meant flat or percent.
        Vm.Preferences.Set("items.filters", new ItemsViewModel.ItemFilterPrefs { Stats = ["Move Speed", "Ability Power"], Sort = "Gold efficiency" });
        var restored = new ItemsViewModel(Vm);
        Assert.That(restored.StatFilters.Where(f => f.IsOn).Select(f => f.Column.Key), Is.EquivalentTo(new[] { "Ability Power", "Move Speed", "Move Speed %" }));
        Assert.That((restored.SortKey, restored.Descending, restored.IsTableView), Is.EqualTo(("Gold efficiency", true, false)));
        restored.ClearFiltersCommand.Execute(null);
        items.SelectedSortOption = items.SortOptions[0];
        items.ClearFiltersCommand.Execute(null);

        // Opening a build from the list.
        items.OpenUsageCommand.Execute(items.UsageRows.First(u => u.Text == "Ahri · Standard"));
        UiTestHost.Settle(20);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(page.SelectedBuild!.Name, Is.EqualTo("Standard"));

        // The build's items as a League client item set.
        UiTestHost.Run(() => page.CopyItemSetCommand.ExecuteAsync(page.SelectedBuild));
        UiTestHost.Settle(3);
        Assert.That(Vm.Toasts.Select(t => t.Message), Has.Some.StartsWith("Item set \"Ahri · Standard\" copied"));
        var text = UiTestHost.Run(() => Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(window.Clipboard!));
        using var json = System.Text.Json.JsonDocument.Parse(text!);
        Assert.That(json.RootElement.GetProperty("title").GetString(), Is.EqualTo("Ahri · Standard"));
        Assert.That(json.RootElement.GetProperty("associatedChampions")[0].GetInt32(), Is.EqualTo(Game.Champion("Ahri")!.Key));
        var starting = json.RootElement.GetProperty("blocks")[0];
        Assert.That(starting.GetProperty("type").GetString(), Is.EqualTo("Starting Items"));
        Assert.That(starting.GetProperty("items")[1].GetProperty("count").GetInt32(), Is.EqualTo(2), "two potions → ×2");

        items.SelectedSortOption = items.SortOptions[0];
        items.ClearFiltersCommand.Execute(null);
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
    }

    [AvaloniaTest]
    public void Search_waits_for_typing_to_pause_and_Enter_uses_the_latest_text()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Items));
        UiTestHost.Settle(5);
        var items = Vm.Items!;
        items.ClearFiltersCommand.Execute(null);
        var box = window.GetVisualDescendants().OfType<TextBox>().First(b => b.Name == "ItemSearch" && b.IsEffectivelyVisible);
        try
        {
            box.Focus();
            box.Text = "infinity";
            Assert.That(items.Search, Is.Empty, "the list waits until typing pauses");
            Assert.That(UiTestHost.WaitUntil(() => items.Search == "infinity", 3), Is.True, "then it filters");
            Assert.That(items.Tiles.Select(t => t.Name), Does.Contain("Infinity Edge").And.Not.Contain("Rabadon's Deathcap"));

            // Enter straight after typing acts on what was typed, not on the last search.
            box.Text = "rabadon";
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.That(items.Search, Is.EqualTo("rabadon"));
            Assert.That(items.Selected?.Name, Is.EqualTo("Rabadon's Deathcap"));
        }
        finally
        {
            items.ClearFiltersCommand.Execute(null);
            items.Selected = null;
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        }
    }

    [AvaloniaTest]
    public void Search_finds_items_by_what_their_text_says()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Items));
        UiTestHost.Settle(5);
        var items = Vm.Items!;
        items.ClearFiltersCommand.Execute(null);
        try
        {
            // "Spellblade" is a passive's name: it's in the items' text, not their names.
            items.Search = "spellblade";
            Assert.That(items.Tiles.Select(t => t.Name), Is.SupersetOf(new[] { "Sheen", "Trinity Force", "Lich Bane" }).And.Not.Contain("Infinity Edge"));

            // Enter picks an item named like the search before one that only mentions it.
            items.Search = "sheen";
            items.SelectFirstCommand.Execute(null);
            Assert.That(items.Selected?.Name, Is.EqualTo("Sheen"));
        }
        finally
        {
            items.ClearFiltersCommand.Execute(null);
            items.Selected = null;
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        }
    }

    [AvaloniaTest, Order(39)]
    public void Roster_shares_as_a_file_and_imports_as_a_new_roster_or_merged()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var rosters = Vm.Rosters!;
        var sourceId = rosters.ActiveRosterId;
        var sourceName = rosters.RosterName;
        var placed = rosters.AllEntries.Count();
        var path = Path.Combine(UiTestHost.Root, "shared-roster.rcroster");

        // Share: ratings and builds.
        UiTestHost.Run(() => rosters.ShareRosterCommand.ExecuteAsync(null));
        var export = rosters.ShareDialog!;
        Assert.That(export.IsExport, Is.True);
        Assert.That(export.CanIncludeBuilds, Is.True, "Ahri has builds");
        Capture("39-share-roster");
        UiTestHost.Run(() => export.SaveToAsync(path));
        Assert.That(rosters.ShareDialog, Is.Null);
        Assert.That(SharedRosterFile.TryParse(File.ReadAllText(path), out var file, out _), Is.True);
        Assert.That(file.ChampionCount, Is.EqualTo(rosters.AllEntries.Select(e => e.ChampionId).Distinct().Count()));
        Assert.That(file.Builds.Select(b => b.ChampionId), Has.Some.EqualTo("Ahri"));
        Assert.That(file.Builds.All(b => b.Notes.Length == 0), Is.True, "notes are never shared");

        // Import as a new roster: same groups and champions; identical builds aren't duplicated.
        var buildsBefore = UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Count;
        UiTestHost.Run(() => rosters.OpenSharedRosterFileAsync(path));
        var import = rosters.ShareDialog!;
        Assert.That(import.IsImport, Is.True);
        Assert.That(import.NewName, Is.EqualTo(sourceName + " 2"), "a free name");
        Capture("39-import-roster");
        UiTestHost.Run(() => import.ImportCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        Assert.That(rosters.RosterName, Is.EqualTo(sourceName + " 2"));
        Assert.That(rosters.AllEntries.Count(), Is.EqualTo(placed));
        Assert.That(UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Count, Is.EqualTo(buildsBefore), "identical builds skipped");

        // Merge into the original: nothing new, so nothing changes.
        UiTestHost.Run(() => Vm.SwitchRosterAsync(sourceId));
        UiTestHost.Run(() => rosters.OpenSharedRosterFileAsync(path));
        UiTestHost.Settle(3);
        rosters.ShareDialog!.Merge = true;
        UiTestHost.Settle(3);
        Assert.That(rosters.ShareDialog!.AsNewRoster, Is.False, "merge chosen");
        UiTestHost.Run(() => rosters.ShareDialog!.ImportCommand.ExecuteAsync(null));
        UiTestHost.Settle(3);
        Assert.That(rosters.AllEntries.Count(), Is.EqualTo(placed), "already there: no duplicates");
        Assert.That(Vm.Toasts.Select(t => t.Message), Has.Some.StartsWith("Merged: 0 new placements"));

        // Not a roster file.
        File.WriteAllText(path, "{\"hello\": 1}");
        UiTestHost.Run(() => rosters.OpenSharedRosterFileAsync(path));
        Assert.That(rosters.ShareDialog, Is.Null);

        // Clean up: remove the imported roster.
        var imported = UiTestHost.Run(() => Repo.GetRostersAsync()).First(r => r.Name == sourceName + " 2");
        UiTestHost.Run(() => Repo.DeleteRosterAsync(imported.Id));
        UiTestHost.Run(() => rosters.ReloadAsync());
    }

    [AvaloniaTest, Order(40)]
    public void Light_theme_and_accent_colour_apply_instantly()
    {
        var window = Window();
        var app = Avalonia.Application.Current!;
        try
        {
            Vm.IsLightTheme = true;
            UiTestHost.Settle(5);
            Assert.That(app.ActualThemeVariant, Is.EqualTo(Avalonia.Styling.ThemeVariant.Light));
            Assert.That(Vm.Preferences.Get("ui.theme", ThemeMode.Dark), Is.EqualTo(ThemeMode.Light));
            Assert.That(window.TryFindResource("Brush.AppBackground", window.ActualThemeVariant, out var bg) && bg is ISolidColorBrush { Color.R: > 200 }, Is.True, "light background");
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            Capture("40-light-rosters");

            // A selected role filter takes the role's colour.
            var pool = Vm.Rosters!.Pool;
            var middle = pool.RoleOptions.First(o => o.Value is Position.Middle);
            pool.SelectRoleCommand.Execute(middle);
            UiTestHost.Settle(5);
            var chip = window.GetVisualDescendants().OfType<Button>().First(b => ReferenceEquals(b.DataContext, middle) && b.Classes.Contains("chip"));
            Assert.That(chip.BorderBrush, Is.SameAs(Palette.Hex(Palette.RoleHex(Position.Middle))), "Middle's colour");
            Capture("40-light-role-filter");
            pool.SelectRoleCommand.Execute(pool.RoleOptions[0]);
            UiTestHost.Settle(5);

            // Data colours (win/loss, roles, proficiencies, abilities) are chosen for dark backgrounds: on the light theme
            // the same brushes darken until they're readable, and go back when the theme does.
            var surface = Avalonia.Media.Color.Parse("#FAF8F3");
            var good = (ISolidColorBrush)Palette.Hex(Palette.Good);
            foreach (var hex in new[] { Palette.Good, Palette.Bad, Palette.RoleHex(Position.Bottom), Palette.PriorityHex(ChampionPriority.Main), "#E5C35C" })
                Assert.That(AppTheme.Contrast(((ISolidColorBrush)Palette.Hex(hex)).Color, surface), Is.GreaterThanOrEqualTo(4.9), hex);
            Assert.That(Palette.Fixed(Palette.Good) is ISolidColorBrush { Color: var fixedGood } && fixedGood == Avalonia.Media.Color.Parse(Palette.Good),
                Is.True, "dark-only surfaces keep the bright colour");
            foreach (var page in new[] { Section.Counters, Section.TierLists, Section.Draft })
            {
                UiTestHost.Run(() => Vm.NavigateAsync(page));
                UiTestHost.Settle(10);
                Capture($"40-light-{page.ToString().ToLowerInvariant()}");
            }
            Vm.OpenChampion("Ahri", ChampionTab.Abilities);
            UiTestHost.Settle(20);
            Capture("40-light-abilities");

            Vm.OpenChampion("Ahri", ChampionTab.Builds);
            UiTestHost.Settle(20);
            Capture("40-light-champion");
            ((ChampionDetailViewModel)Vm.CurrentPage!).SelectedBuild!.EditorTab = 1;
            UiTestHost.Settle(10);
            Capture("40-light-items-editor");
            ((ChampionDetailViewModel)Vm.CurrentPage!).SelectedBuild!.EditorTab = 0;
            UiTestHost.Run(() => Vm.OpenItemAsync(Game.ShopItems.First(i => i.Name == "Rabadon's Deathcap").Id));
            Capture("40-light-items");

            // A custom accent: generated for both themes.
            Vm.SetAccentCommand.Execute("#5B9BF0");
            UiTestHost.Settle(5);
            Assert.That(Vm.AccentText, Is.EqualTo("Arcane blue"));
            Assert.That(window.TryFindResource("Brush.Gold", window.ActualThemeVariant, out var gold) && gold is ISolidColorBrush { Color.B: > 150 }, Is.True, "blue accent");
            Vm.CustomAccentColor = Avalonia.Media.Color.Parse("#E07A10");
            Assert.That(Vm.Accent, Is.EqualTo("#E07A10"));
            Assert.That(Vm.AccentText, Is.EqualTo("Custom #E07A10"));
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
            Capture("40-light-settings");

            Vm.IsDarkTheme = true;
            UiTestHost.Settle(5);
            Assert.That(app.ActualThemeVariant, Is.EqualTo(Avalonia.Styling.ThemeVariant.Dark));
            Assert.That(good.Color, Is.EqualTo(Avalonia.Media.Color.Parse(Palette.Good)), "the same brush is bright again");
            Assert.That(window.TryFindResource("Brush.Gold", window.ActualThemeVariant, out var accent) && accent is ISolidColorBrush accentBrush
                && ((ISolidColorBrush)Palette.Hex(Palette.Gold)).Color == accentBrush.Color, Is.True, "gold follows the accent");

            // Ability descriptions: the plain words keep the text's own colour (they once turned black on the dark theme),
            // and only the words Riot coloured get a colour of their own.
            Vm.OpenChampion("Ahri", ChampionTab.Abilities);
            UiTestHost.Settle(20);
            var descriptions = window.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrEmpty(RiotText.GetMarkup(t)) && t.Inlines is { Count: > 0 }).ToList();
            Assert.That(descriptions, Is.Not.Empty, "ability descriptions");
            var plain = descriptions.SelectMany(t => t.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(r => (t, r)))
                .Where(x => !x.r.IsSet(Avalonia.Controls.Documents.TextElement.ForegroundProperty)).ToList();
            Assert.That(plain, Is.Not.Empty, "plain words inherit the text colour");
            foreach (var (text, run) in plain)
                Assert.That(run.Foreground is ISolidColorBrush { Color: var ink } && AppTheme.Contrast(ink, Avalonia.Media.Color.Parse("#1E2328")) >= 4.5, Is.True,
                    $"readable on dark: {run.Text}");
            Capture("40-dark-abilities");
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            Capture("40-dark-orange-accent");

            // Android 12+: "Match my wallpaper" follows Material You's colour, also when the wallpaper changes; where
            // there's none (other platforms, older Android, a restored setting) it's the default gold.
            Avalonia.Media.Color? wallpaper = null;
            AppTheme.SystemAccent = () => wallpaper;
            Assert.That(AppTheme.Normalize(AppTheme.WallpaperAccent), Is.EqualTo(AppTheme.DefaultAccent), "no dynamic colour here");
            wallpaper = Avalonia.Media.Color.Parse("#7FA8E8");
            Vm.SetAccentCommand.Execute(AppTheme.WallpaperAccent);
            UiTestHost.Settle(3);
            Assert.That(Vm.Accent, Is.EqualTo(AppTheme.WallpaperAccent));
            Assert.That(AppTheme.Accent, Is.EqualTo(wallpaper));
            Assert.That(Vm.Preferences.Get(MainWindowViewModel.AccentKey, ""), Is.EqualTo(AppTheme.WallpaperAccent), "saved as following the wallpaper");
            wallpaper = Avalonia.Media.Color.Parse("#E8A87F");
            Vm.RefreshWallpaperAccent();
            Assert.That(AppTheme.Accent, Is.EqualTo(wallpaper), "a new wallpaper's colour");
            Assert.That(window.TryFindResource("Brush.Gold", window.ActualThemeVariant, out var follows) && follows is ISolidColorBrush { Color.R: > 180 }, Is.True);
        }
        finally
        {
            AppTheme.SystemAccent = null;
            Vm.SetAccentCommand.Execute(AppTheme.DefaultAccent);
            Vm.IsDarkTheme = true;
            UiTestHost.Settle(3);
        }
        Assert.That(window.TryFindResource("Brush.GoldLight", window.ActualThemeVariant, out var light) && light is ISolidColorBrush { Color: var c } && c == Avalonia.Media.Color.Parse("#F0E6D2"),
            Is.True, "the default dark gold is exactly the original palette");
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(c => c.Name == name && c.IsEffectivelyVisible);

    private static (ChampionDetailViewModel Page, AbilityCalculatorViewModel Calc) OpenCalculator()
    {
        Vm.OpenChampion("Ahri", ChampionTab.Abilities);
        UiTestHost.Settle(5);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var calc = page.Abilities.Calculator!;
        UiTestHost.WaitUntil(() => page.Abilities.RuneNumbers is not null && page.Abilities.Abilities.Any(a => a.HasValues), 17);
        calc.SelectedChoice = calc.BuildChoices.First(c => c.Name == "Standard");
        calc.Level = 11;
        // Earlier tests may have ticked other items: count just the core block.
        string[] core = ["Luden", "Sorcerer's Shoes", "Shadowflame", "Rabadon's Deathcap", "Zhonya's Hourglass"];
        calc.NoItemsCommand.Execute(null);
        foreach (var item in calc.Items.Where(i => core.Any(c => i.Name.StartsWith(c, StringComparison.Ordinal)))) item.IsOn = true;
        UiTestHost.Settle(3);
        return (page, calc);
    }

    [AvaloniaTest, Order(41)]
    public void Calculator_ranks_the_next_item_and_previews_a_swap()
    {
        var window = Window(1600, 1000);
        var (_, calc) = OpenCalculator();
        Assert.That(calc.Metrics.Any(m => m.Group == CalcMetric.AbilitiesGroup), Is.True, "ability numbers can be ranked by");
        Assert.That(calc.Metrics.Any(m => m.Group == CalcMetric.RunesGroup && m.Label.StartsWith("Electrocute")), Is.True, "and the keystone's");
        Assert.That(calc.FocusMetric!.Group, Is.EqualTo(CalcMetric.AbilitiesGroup), "an ability's damage by default");

        calc.FocusMetric = calc.Metrics.First(m => m.Key == "stat:ap");
        UiTestHost.Settle(2);
        Assert.That(calc.IsSwapping, Is.False);
        Assert.That(calc.ChoicesTitle, Is.EqualTo("BEST NEXT ITEM"));
        Assert.That(calc.Choices, Is.Not.Empty);
        Assert.That(calc.Choices.All(c => c.IsBetter), Is.True, "only items that add AP");
        Assert.That(calc.Choices.Select(c => c.Name), Has.None.EqualTo("Rabadon's Deathcap"), "items already counted aren't offered");
        Assert.That(Vm.Preferences.Get(AbilityCalculatorPrefsKey, new AbilityCalculatorViewModel.CalculatorPrefs()).Focus, Is.EqualTo("stat:ap"), "the choice is remembered");

        calc.PreviewItemCommand.Execute(calc.Choices[0]);
        UiTestHost.Settle(2);
        Assert.That(calc.HasPreview, Is.True);
        Assert.That(calc.PreviewTitle, Does.StartWith("Adding "));
        Assert.That(calc.PreviewRows.Select(r => r.Label), Has.Some.EqualTo("Ability power"));
        Assert.That(calc.PreviewRows.Select(r => r.Label), Has.Some.StartsWith("Q · "), "and what it does to Q");

        // Swap Luden's for something else: only legendary items, ranked; the preview names both.
        var ludens = calc.Items.First(i => i.Name.StartsWith("Luden", StringComparison.Ordinal));
        calc.SwapCommand.Execute(ludens);
        UiTestHost.Settle(2);
        Assert.That(calc.IsSwapping, Is.True);
        Assert.That(ludens.IsSwapSource, Is.True);
        Assert.That(calc.ChoicesTitle, Is.EqualTo("INSTEAD OF " + ludens.Name.ToUpperInvariant()));
        Assert.That(calc.Choices.All(c => c.Item.Tier == ItemTier.Legendary), Is.True);
        Assert.That(calc.Choices.Select(c => c.Name), Has.None.EqualTo(ludens.Name));
        calc.PreviewItemCommand.Execute(calc.Choices[0]);
        UiTestHost.Settle(2);
        Assert.That(calc.PreviewTitle, Does.StartWith(ludens.Name + " → "));
        Named<Control>(window, "CalculatorChoices").BringIntoView();
        UiTestHost.Settle(5);
        Capture("41-item-choices");
        calc.EndSwapCommand.Execute(null);
        Assert.That(ludens.IsSwapSource, Is.False);
    }

    [AvaloniaTest, Order(42)]
    public void Power_curve_follows_the_item_timeline()
    {
        var window = Window(1600, 1000);
        var (_, calc) = OpenCalculator();
        calc.CurveMetric = calc.Metrics.First(m => m.Key == "stat:ap");
        UiTestHost.Settle(2);
        Assert.That(calc.CurveSeries.Single().Values, Has.Count.EqualTo(18));
        Assert.That(calc.Timeline.Select(t => t.Level), Is.EqualTo(new[] { 6, 9, 11, 13, 15 }), "the five core items spread from level 6");
        var values = calc.CurveSeries[0].Values;
        Assert.That(values[5], Is.GreaterThan(values[4]), "Luden's counts from level 6");

        // Finish Luden's later: the curve moves and the timeline is saved for this build.
        var ludens = calc.Timeline[0];
        ludens.LaterCommand.Execute(null);
        ludens.LaterCommand.Execute(null);
        UiTestHost.Settle(2);
        Assert.That(ludens.Level, Is.EqualTo(8));
        Assert.That(calc.CurveSeries[0].Values[5], Is.LessThan(values[5]));
        Assert.That(calc.TimelineIsCustom, Is.True);
        var buildId = calc.SelectedChoice!.BuildId!.Value;
        Assert.That(Vm.Preferences.Get(AbilityCalculatorPrefsKey, new AbilityCalculatorViewModel.CalculatorPrefs()).Timeline[buildId][ludens.ItemId], Is.EqualTo(8));
        Assert.That(calc.CurveMarkers.Select(m => m.Level), Does.Contain(8));

        calc.CurveMetric = calc.Metrics.First(m => m.Group == CalcMetric.AbilitiesGroup && m.Label.StartsWith("Q · "));
        UiTestHost.Settle(2);
        Named<Control>(window, "CalculatorCurve").BringIntoView();
        UiTestHost.Settle(5);
        Assert.That(Named<LevelChart>(window, "CurveChart").Series, Is.SameAs(calc.CurveSeries));
        Capture("42-power-curve");

        calc.ResetTimelineCommand.Execute(null);
        UiTestHost.Settle(2);
        Assert.That(calc.Timeline[0].Level, Is.EqualTo(6));
        Assert.That(calc.TimelineIsCustom, Is.False);
    }

    [AvaloniaTest, Order(42)]
    public void Tear_items_become_their_upgrade_in_the_calculator_and_tooltip()
    {
        var window = Window(1600, 1000);
        var (_, calc) = OpenCalculator();
        var build = calc.SelectedChoice!.Build!.Model;
        var buildId = build.Id;
        var block = build.Items.Blocks.Last();
        block.Items.Add("3003"); // Archangel's Staff, only for this test
        try
        {
            calc.RefreshBuilds();
            UiTestHost.Settle(3);
            var archangels = calc.Items.Single(i => i.ItemId == "3003");
            archangels.IsOn = true;
            calc.CurveMetric = calc.Metrics.First(m => m.Key == "stat:mana");
            UiTestHost.Settle(3);

            // Finished at 9: the Tear at the first back (5) stacks for 6 levels, so it becomes Seraph's Embrace at 11.
            var row = calc.Timeline.Single(t => t.ItemId == "3003");
            row.Level = 9;
            UiTestHost.Settle(3);
            row = calc.Timeline.Single(t => t.ItemId == "3003");
            Assert.That(calc.HasUpgrades, Is.True);
            Assert.That((row.HasUpgrade, row.UpgradeName, row.UpgradeLevel), Is.EqualTo((true, "Seraph's Embrace", 11)));
            Assert.That(calc.Timeline.Where(t => t.ItemId != "3003").All(t => !t.HasUpgrade), Is.True, "other items don't transform");

            calc.Level = 10;
            UiTestHost.Settle(3);
            Assert.That(archangels.IsUpgraded, Is.False);
            Assert.That(archangels.ShownIconUrl, Is.EqualTo(archangels.IconUrl));
            Assert.That(archangels.UpgradeNote, Does.StartWith("300 of 360 mana stacked at level 10"));
            Assert.That(calc.Footnote, Does.Contain("Archangel's Staff has 300 of 360 mana stacked (becomes Seraph's Embrace at level 11)."));

            calc.Level = 11;
            UiTestHost.Settle(3);
            Assert.That(archangels.IsUpgraded, Is.True);
            Assert.That(archangels.ShownIconUrl, Does.Contain("3040"), "the tile shows Seraph's Embrace");
            Assert.That(calc.Footnote, Does.Contain("Archangel's Staff counts as Seraph's Embrace from level 11."));
            var values = calc.CurveSeries[0].Values;
            Assert.That(values[10] - values[9], Is.GreaterThan(90), "the mana jumps to Seraph's 1,000");
            Assert.That(calc.CurveMarkers.Any(m => m.Level == 11 && m.Label.StartsWith("Seraph's Embrace")), Is.True);

            // A later transform, saved for this build; it can't go before the item is finished.
            row.UpgradeLaterCommand.Execute(null);
            UiTestHost.Settle(3);
            Assert.That(Vm.Preferences.Get(AbilityCalculatorPrefsKey, new AbilityCalculatorViewModel.CalculatorPrefs()).Upgrades[buildId]["3003"], Is.EqualTo(12));
            Assert.That(archangels.IsUpgraded, Is.False, "not yet at 11");
            Assert.That(calc.TimelineIsCustom, Is.True);
            row = calc.Timeline.Single(t => t.ItemId == "3003");
            for (var i = 0; i < 6; i++) row.UpgradeEarlierCommand.Execute(null);
            UiTestHost.Settle(3);
            Assert.That(calc.Timeline.Single(t => t.ItemId == "3003").UpgradeLevel, Is.EqualTo(9), "no earlier than finished");
            calc.Timeline.Single(t => t.ItemId == "3003").UpgradeLevel = 11;
            UiTestHost.Settle(3);

            Named<Control>(window, "CalculatorCurve").BringIntoView();
            UiTestHost.Settle(8);
            Assert.That(Named<Control>(window, "TimelineUpgrade").IsEffectivelyVisible, Is.True);
            Capture("42-tear-upgrade");

            // The tooltip shows both: Archangel's Staff, then what it becomes.
            var details = new ItemDetailsViewModel(Game, Game.Item("3003")!);
            Assert.That((details.HasUpgrade, details.UpgradeName), Is.EqualTo((true, "Seraph's Embrace")));
            Assert.That(details.UpgradeDescription, Does.Contain("Lifeline"));
            Assert.That(new ItemDetailsViewModel(Game, Game.Item("3040")!).UpgradedFromText, Does.Contain("Archangel's Staff"));
            Assert.That(new ItemDetailsViewModel(Game, Game.Item("3089")!).HasUpgrade, Is.False);
            UiTestHost.Run(() => Vm.OpenItemAsync("3003"));
            UiTestHost.Settle(10);
            Assert.That(Named<Control>(window, "ItemUpgrade").IsEffectivelyVisible, Is.True);
            Capture("42-archangels-item");
        }
        finally
        {
            block.Items.Remove("3003");
            calc.ResetTimelineCommand.Execute(null);
            calc.RefreshBuilds();
        }
    }

    [AvaloniaTest, Order(43)]
    public void Compare_draws_both_builds_power_curves()
    {
        var window = Window(1600, 1000);
        Vm.OpenCompare("Ahri", "Veigar");
        UiTestHost.Settle(40);
        var page = (CompareViewModel)Vm.CurrentPage!;
        UiTestHost.WaitUntil(() => page.HasCurve, 6);
        Assert.That(page.HasCurve, Is.True);
        Assert.That(page.CurveSeries, Has.Count.EqualTo(2));
        Assert.That(page.CurveMetrics.All(m => m.IsStat), Is.True, "two champions compare stats");
        Assert.That(page.LeftCurveName, Does.StartWith("Ahri"));
        page.CurveMetric = page.CurveMetrics.First(m => m.Key == "stat:ap");
        UiTestHost.Settle(3);
        Assert.That(page.CurveSeries[0].Values[^1], Is.GreaterThan(page.CurveSeries[0].Values[0]), "Ahri's build adds AP as items are finished");
        Named<Control>(window, "CompareCurve").BringIntoView();
        UiTestHost.Settle(5);
        Capture("43-compare-curve");

        // Two builds of one champion: ability numbers too.
        Vm.OpenCompare("Ahri", "Ahri");
        UiTestHost.Settle(40);
        var same = (CompareViewModel)Vm.CurrentPage!;
        UiTestHost.WaitUntil(() => same.CurveMetrics.Any(m => !m.IsStat), 11);
        Assert.That(same.CurveMetrics.Any(m => m.Group == CalcMetric.AbilitiesGroup), Is.True);
    }

    /// <summary>
    /// A build's Stats tab adds up the checked blocks at every level (with or without the champion's base stats), lists
    /// the stats passives can add and the items' passives and actives; the Compare page shows two builds' differences.
    /// </summary>
    [AvaloniaTest, Order(44)]
    public void Item_set_stats_by_level_and_compared()
    {
        var window = Window(1600, 1000);
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var build = page.SelectedBuild!;
        var previousTab = build.EditorTab;
        var includeBase = build.Stats.IncludeBase;
        try
        {
            build.EditorTab = 4;
            build.Stats.IncludeBase = true;
            UiTestHost.Settle(5);
            var stats = build.Stats;
            Assert.That(stats.HasItems, Is.True);
            Assert.That(stats.LeftBlocks.Where(b => b.IsChecked).Select(b => b.Name), Is.EqualTo(new[] { "Core Build" }), "the core block counts to start");
            Assert.That(stats.Columns, Has.Count.EqualTo(18));
            Assert.That(stats.Rows.Select(r => r.Name), Does.Contain("Health").And.Contain("Attack Speed"));
            Assert.That(stats.Rows.Select(r => r.Name), Does.Not.Contain("Ability Power"), "only base stats by level");
            Assert.That(stats.Benefits.Select(b => b.Name), Does.Contain("Ability Power").And.Contain("Ability Haste"), "the rest is a list of benefits");
            Assert.That(stats.Benefits.First(b => b.Name == "Ability Power").ItemsText, Does.Contain("Rabadon's Deathcap"));
            Assert.That(stats.Benefits.Any(b => b.ValueText.StartsWith("up to")), Is.True, "what passives can grant, at most");
            var health = stats.Rows.First(r => r.Name == "Health");
            Assert.That(health.Cells, Has.Count.EqualTo(18));
            Assert.That(double.Parse(health.Cells[17].Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture),
                Is.GreaterThan(double.Parse(health.Cells[0].Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture)), "grows with level");
            Assert.That(stats.Abilities, Is.Not.Empty);
            Assert.That(stats.Abilities.All(a => a.Mark == "•"), Is.True, "bullets for one build");
            Assert.That(Named<Control>(window, "StatsTable").IsEffectivelyVisible, Is.True);
            Capture("88-build-stats");

            stats.IncludeBase = false;
            UiTestHost.Settle(3);
            Assert.That(stats.Columns, Has.Count.EqualTo(1), "the items alone are the same at every level");
            Assert.That(stats.Rows.Select(r => r.Name), Does.Not.Contain("Attack Damage"), "no base AD without the champion");
            var starting = stats.LeftBlocks.First(b => !b.IsChecked && b.Block.Items.Count > 0);
            var gold = stats.GoldText;
            starting.IsChecked = true;
            UiTestHost.Settle(2);
            Assert.That(stats.GoldText, Is.Not.EqualTo(gold), "another block adds its items");
            starting.IsChecked = false;
            stats.IncludeBase = true;

            // Two builds of Ahri on the Compare page.
            Vm.OpenCompare("Ahri", "Ahri");
            UiTestHost.Settle(40);
            var compare = (CompareViewModel)Vm.CurrentPage!;
            var other = compare.Right.Builds.First(b => b.Id != compare.Left.SelectedBuild!.Id);
            compare.Right.SelectedBuild = other;
            UiTestHost.Settle(5);
            Assert.That(compare.HasItemStats, Is.True);
            var diff = compare.ItemStats;
            Assert.That(diff.IsCompare, Is.True);
            Assert.That(diff.HasItems, Is.True);
            Assert.That(diff.RightName, Does.StartWith("Ahri · "));
            Assert.That(diff.Rows.SelectMany(r => r.Cells).All(c => c.Tip.Contains('→')), Is.True, "each difference shows both values");
            Assert.That(diff.Rows.First(r => r.Name == "Attack Damage").Cells.All(c => c.IsSame), Is.True, "same champion, no AD items: no difference");
            Assert.That(diff.Rows.Any(r => r.Cells.Any(c => c.IsMore || c.IsLess)), Is.True, "different items differ somewhere");
            Assert.That(diff.Benefits.All(b => b.IsChange && b.Change!.Tip.Contains('→')), Is.True, "each benefit's difference with both values");
            Assert.That(diff.Abilities.Select(a => a.Mark), Is.All.AnyOf("+", "−", " "));
            Named<Control>(window, "CompareItemStats").BringIntoView();
            UiTestHost.Settle(5);
            Capture("89-compare-item-stats");
        }
        finally
        {
            build.EditorTab = previousTab;
            build.Stats.IncludeBase = includeBase;
        }

        // Phones: one level at a time with a slider.
        var phone = Window(402, 874);
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(30);
        var phoneBuild = ((ChampionDetailViewModel)Vm.CurrentPage!).SelectedBuild!;
        try
        {
            phoneBuild.EditorTab = 4;
            UiTestHost.Settle(10);
            if (phone.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "StatsPhone" && c.IsEffectivelyVisible) is { } list)
            {
                phoneBuild.Stats.Level = 11;
                UiTestHost.Settle(3);
                Assert.That(phoneBuild.Stats.Rows.First(r => r.Name == "Health").Current, Is.SameAs(phoneBuild.Stats.Rows.First(r => r.Name == "Health").Cells[10]));
                list.BringIntoView();
                UiTestHost.Settle(5);
                Capture("90-build-stats-phone");
            }
            else Assert.Fail("the phone layout shows the Stats tab one level at a time");
        }
        finally
        {
            phoneBuild.EditorTab = previousTab;
            phoneBuild.Stats.Level = ChampionMath.MaxLevel;
        }
    }

    [AvaloniaTest, Order(44)]
    public void Build_warnings_show_on_the_build_and_can_be_ignored()
    {
        var window = Window();
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(10);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        page.SelectedBuild = page.Builds.First(b => b.Name == "Standard");
        UiTestHost.Settle(3);
        var build = page.SelectedBuild!;
        Assert.That(build.HasWarnings, Is.False, string.Join("; ", build.Warnings.Select(w => w.Text)));

        try
        {
            build.SelectedRole = build.RoleChoices.First(r => r.Role == Position.Jungle);
            UiTestHost.Settle(3);
            Assert.That(build.Warnings.Select(w => w.Code), Does.Contain("jungle-no-smite").And.Contain("jungle-no-pet"));
            Assert.That(Named<Control>(window, "BuildWarnings").IsVisible, Is.True);
            Capture("44-build-warnings");

            var pet = build.Warnings.First(w => w.Code == "jungle-no-pet");
            build.IgnoreWarningCommand.Execute(pet);
            UiTestHost.Settle(2);
            Assert.That(build.Warnings.Select(w => w.Code), Does.Not.Contain("jungle-no-pet"));
            Assert.That(build.IgnoredWarnings.Select(w => w.Code), Is.EqualTo(new[] { "jungle-no-pet" }));
            Assert.That(build.IgnoredText, Is.EqualTo("1 ignored warning · show"));
            var saved = Vm.Preferences.Get(BuildViewModel.IgnoredWarningsKey, new Dictionary<int, List<string>>());
            Assert.That(saved[build.Model.Id], Is.EqualTo(new[] { "jungle-no-pet" }), "ignored per build, remembered");

            build.ToggleIgnoredCommand.Execute(null);
            Assert.That(build.ShowIgnored, Is.True);
            build.RestoreWarningCommand.Execute(build.IgnoredWarnings[0]);
            UiTestHost.Settle(2);
            Assert.That(build.Warnings.Select(w => w.Code), Does.Contain("jungle-no-pet"));
            Assert.That(build.HasIgnored, Is.False);
        }
        finally
        {
            build.SelectedRole = build.RoleChoices.First(r => r.Role == Position.Middle);
            UiTestHost.Settle(3);
        }
        Assert.That(build.HasWarnings, Is.False);
    }

    [AvaloniaTest, Order(45)]
    public void Runes_page_shows_formulas_and_the_builds_using_a_rune()
    {
        var window = Window();
        Vm.Palette.Open();
        Vm.Palette.Query = "electro";
        UiTestHost.Settle(3);
        var result = Vm.Palette.Results.First(r => r.Subtitle.StartsWith("Rune"));
        Assert.That(result.Title, Is.EqualTo("Electrocute"));
        Vm.Palette.ExecuteCommand.Execute(result);
        UiTestHost.Settle(10);
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Runes));
        var runes = Vm.Runes!;
        UiTestHost.WaitUntil(() => runes.HasFormulas, 17);
        Assert.That(runes.Selected!.Name, Is.EqualTo("Electrocute"));
        Assert.That(runes.Formulas, Is.Not.Empty, "formulas from the game files, as text");
        Assert.That(runes.UsageRows.Select(u => u.Text), Has.Some.EqualTo("Ahri · Standard"));
        Assert.That(runes.UsageRows.First().Where, Is.EqualTo("Primary"));
        Assert.That(runes.Sections.Select(s => s.Name), Does.Contain("Domination").And.Contain(RunesViewModel.StatShards));
        Capture("45-runes");

        runes.SelectedPath = "Precision";
        runes.SelectedSlot = RunesViewModel.Keystones;
        Assert.That(runes.Sections.Single().Name, Is.EqualTo("Precision"));
        Assert.That(runes.Sections.Single().Rows.Single().Tiles.All(t => t.IsKeystone), Is.True);
        runes.ClearFiltersCommand.Execute(null);
        runes.OnlyInBuilds = true;
        Assert.That(runes.Sections.SelectMany(s => s.Rows).SelectMany(r => r.Tiles).All(t => t.BuildCount > 0), Is.True);
        runes.OnlyInBuilds = false;

        window.KeyPressQwerty(PhysicalKey.Digit7, RawInputModifiers.Control);
        UiTestHost.Settle(5);
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Stats), "Ctrl+7 opens champion stats");
        window.KeyPressQwerty(PhysicalKey.Digit6, RawInputModifiers.Control);
        UiTestHost.Settle(5);
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Runes), "Ctrl+6 opens runes");
    }

    [AvaloniaTest, Order(46)]
    public void Champion_stats_sort_by_any_column_at_a_level()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Stats));
        UiTestHost.Settle(10);
        var stats = Vm.Stats!;
        stats.ClearFiltersCommand.Execute(null);
        stats.Level = 1;
        Assert.That(stats.Rows.Count, Is.GreaterThan(150));
        var range = stats.Columns.First(c => c.Column.Key == "range");
        range.SortCommand.Execute(null);
        Assert.That(range.IsSorted, Is.True);
        Assert.That(range.Text, Does.EndWith("▼"), "largest first");
        var index = StatColumn.All.ToList().FindIndex(c => c.Key == "range");
        var values = stats.Rows.Select(r => r.Cells[index].Value!.Value).ToList();
        Assert.That(values, Is.Ordered.Descending);
        Assert.That(stats.Rows[0].Cells[index].IsHigh, Is.True, "the top tenth is highlighted");

        var health = StatColumn.All.ToList().FindIndex(c => c.Key == "health");
        var at1 = stats.Rows.First(r => r.Champion.Id == "Ahri").Cells[health].Value!.Value;
        stats.Level = 18;
        Assert.That(stats.Rows.First(r => r.Champion.Id == "Ahri").Cells[health].Value, Is.GreaterThan(at1));
        Assert.That(stats.Rows.First(r => r.Champion.Id == "Ahri").IsInRoster, Is.True);

        var mana = StatColumn.All.ToList().FindIndex(c => c.Key == "mana");
        Assert.That(stats.Rows.First(r => r.Champion.Id == "Garen").Cells[mana].Value, Is.Null, "Garen has no mana");
        stats.SelectedRange = ChampionStatsViewModel.Melee;
        Assert.That(stats.Rows.All(r => !r.Champion.Stats!.IsRanged), Is.True);
        stats.SelectedRange = ChampionStatsViewModel.AnyRange;
        stats.OnlyRoster = true;
        Assert.That(stats.Rows.All(r => r.IsInRoster), Is.True);
        stats.OnlyRoster = false;
        stats.Level = 11;
        Capture("46-champion-stats");
        Assert.That(Vm.Preferences.Get("stats.table", new ChampionStatsViewModel.StatsPrefs()).Sort, Is.EqualTo("range"));
    }

    [AvaloniaTest, Order(46)]
    public void Champion_stats_movers_show_who_rose_and_fell_this_patch()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Stats));
        var stats = Vm.Stats!;
        stats.ClearFiltersCommand.Execute(null);
        stats.SelectedRole = Position.Middle.DisplayName();
        WaitFor(() => stats.HasRisers);
        Assert.That(stats.ShowMovers, Is.True, "open at first");
        Assert.That(stats.MoversTitle, Is.EqualTo("MOVERS IN PATCH 16.23"));
        Assert.That(stats.Risers.Select(r => r.Name), Is.EqualTo(new[] { "Sylas", "Syndra", "Zed", "Viktor", "Ahri" }), "biggest rise first");
        Assert.That(stats.Fallers.Select(r => r.Name), Is.EqualTo(new[] { "Kassadin", "Orianna", "Galio", "Fizz", "Ekko" }));
        Assert.That(stats.Fallers.Any(r => r.Name == "Katarina"), Is.False, "Katarina didn't move");
        Assert.That((stats.Risers[0].ChangeText, stats.Risers[0].FromToText), Is.EqualTo(("+2.9 pts", "46.8% → 49.7%")));
        Assert.That(stats.Fallers[0].ChangeText, Is.EqualTo("−2.9 pts"));
        Assert.That(stats.Risers[0].Values, Has.Count.EqualTo(30));
        Assert.That(stats.MoversCaption, Does.StartWith("Since " + FakeMetaStats.Newest.AddDays(-29).ToString("MMM d") + ", in Middle"));
        UiTestHost.Settle(5);
        Assert.That(window.GetVisualDescendants().OfType<Sparkline>().Count(s => s.IsEffectivelyVisible), Is.EqualTo(10));
        Capture("46b-champion-stats-movers");

        // Pick rate: every third champion's rose, every third fell (Ahri's most).
        stats.SetMoversMetricCommand.Execute("pick");
        Assert.That(stats.MoversByPickRate, Is.True);
        Assert.That(stats.Risers.Select(r => r.Name), Is.EquivalentTo(new[] { "Zed", "Katarina", "Galio" }));
        Assert.That(stats.Fallers[0].Name, Is.EqualTo("Ahri"));

        // A mover opens its Meta tab on the same role and rate.
        stats.OpenMoverCommand.Execute(stats.Fallers[0]);
        UiTestHost.Settle(5);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(page.IsMetaTab, Is.True);
        WaitFor(() => page.Meta.ShowContent);
        Assert.That((page.Meta.Metric, page.Meta.SelectedRole!.Position), Is.EqualTo((MetaMetric.PickRate, Position.Middle)));

        // Folds to its title, remembered.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Stats));
        stats.ToggleMoversCommand.Execute(null);
        Assert.That(stats.ShowMovers, Is.False);
        Assert.That(Vm.Preferences.Get("stats.movers.open", true), Is.False);
        UiTestHost.Settle(3);
        Assert.That(window.GetVisualDescendants().OfType<Sparkline>().Any(s => s.IsEffectivelyVisible), Is.False);
        stats.ToggleMoversCommand.Execute(null);

        // As the other tests expect: win rates, any role.
        stats.SetMoversMetricCommand.Execute("win");
        Vm.Preferences.Set("meta.metric", MetaMetric.WinRate);
        stats.ClearFiltersCommand.Execute(null);
    }

    [AvaloniaTest, Order(47)]
    public void Tier_lists_rank_champions_in_tiers_and_share_an_image()
    {
        var window = Window();
        // Start with none (another test in this process may have made some).
        foreach (var old in UiTestHost.Run(() => Vm.Repository.GetTierListsAsync())) UiTestHost.Run(() => Vm.Repository.DeleteTierListAsync(old.Id));
        UiTestHost.Run(() => Vm.NavigateAsync(Section.TierLists));
        var page = Vm.TierLists!;
        UiTestHost.Run(async () => { await page.ReloadAsync(); return true; });
        UiTestHost.Settle(4);
        Assert.That((page.HasList, page.ShowEmpty), Is.EqualTo((false, true)), "a first-run card until there's a list");
        Assert.That(window.GetVisualDescendants().OfType<RadioButton>().Single(b => b.IsChecked == true && b.Classes.Contains("nav")).CommandParameter, Is.EqualTo(Section.TierLists));

        UiTestHost.Run(() => page.NewListCommand.ExecuteAsync(null));
        Assert.That(page.ListName, Is.EqualTo("Tier list"));
        Assert.That(page.Tiers.Select(t => t.Name), Is.EqualTo(new[] { "S", "A", "B", "C", "D" }));
        var (s, a, b) = (page.Tiers[0], page.Tiers[1], page.Tiers[2]);

        // Dropping from the pool ranks a champion; dropping on another tier moves it (never in two tiers).
        ChampionDragData Tile(string id) => page.Pool.Find(id)!.DragData;
        s.Drop(Tile("Ahri"), null, false, copy: false);
        s.Drop(Tile("Syndra"), s.Find("Ahri"), after: false, copy: false);
        a.Drop(Tile("Orianna"), null, false, copy: false);
        b.Drop(Tile("Lux"), null, false, copy: false);
        Assert.That(s.Champions.Select(c => c.Id), Is.EqualTo(new[] { "Syndra", "Ahri" }), "inserted before Ahri");
        Assert.That(s.Describe(Tile("Orianna"), false), Is.EqualTo("Move to S"));
        Assert.That(s.Describe(Tile("Zed"), false), Is.EqualTo("Add to S"));
        a.Drop(s.Find("Ahri")!.DragData, a.Find("Orianna"), after: false, copy: false);
        Assert.That((s.Champions.Select(c => c.Id), a.Champions.Select(c => c.Id)), Is.EqualTo((new[] { "Syndra" }, new[] { "Ahri", "Orianna" })));
        s.Drop(Tile("Orianna"), null, false, copy: false);
        Assert.That(a.Champions.Select(c => c.Id), Is.EqualTo(new[] { "Ahri" }), "a pool drop moves a ranked champion");
        Assert.That(page.Summary, Is.EqualTo("4 champions in 5 tiers"));
        Assert.That(page.HidePlaced, Is.True, "ranked champions leave the pool by default");
        Assert.That(page.Pool.Tiles.Any(t => t.Id == "Ahri"), Is.False);
        page.HidePlaced = false;
        Assert.That(page.Pool.Find("Ahri")!.IsInRoster, Is.True, "ticked in the pool");
        // Reordering inside a tier, and dropping back on the pool to unrank.
        s.Drop(s.Find("Orianna")!.DragData, s.Find("Syndra"), after: false, copy: false);
        Assert.That(s.Champions.Select(c => c.Id), Is.EqualTo(new[] { "Orianna", "Syndra" }));
        Assert.That(page.Describe(b.Find("Lux")!.DragData, false), Is.EqualTo("Remove from B"));
        page.Drop(b.Find("Lux")!.DragData, null, false, false);
        Assert.That(b.IsEmpty, Is.True);

        // Tiers: rename, recolour, add, move and delete (with Undo).
        s.BeginRenameCommand.Execute(null);
        s.EditName = "God";
        s.CommitRenameCommand.Execute(null);
        s.SetColorCommand.Execute("#B98CFF");
        page.AddTierCommand.Execute(null);
        var e = page.Tiers[^1];
        Assert.That((e.Name, e.IsEditing), Is.EqualTo(("E", true)), "the next letter, ready to rename");
        e.CancelRenameCommand.Execute(null);
        e.MoveUpCommand.Execute(null);
        Assert.That(page.Tiers.Select(t => t.Name), Is.EqualTo(new[] { "God", "A", "B", "C", "E", "D" }));
        Assert.That((page.Tiers[0].IsFirst, page.Tiers[^1].IsLast), Is.EqualTo((true, true)));
        e.Drop(Tile("Teemo"), null, false, false);
        var deleting = e.DeleteCommand.ExecuteAsync(null);
        WaitFor(() => Vm.Dialog is not null);
        Assert.That(Vm.Dialog!.Title, Is.EqualTo("Delete tier \"E\"?"));
        Vm.Dialog.ConfirmCommand.Execute(null);
        WaitFor(() => deleting.IsCompleted && page.Tiers.Count == 5);
        Assert.That(page.Tiers.Count, Is.EqualTo(5), "deleted");
        UiTestHost.Settle(2); // toasts are posted
        Assert.That(Vm.Toasts.Select(t => t.Message + "|" + t.ActionText), Has.Some.EqualTo("Deleted tier \"E\"|Undo"));
        UiTestHost.Run(async () => { await Vm.Toasts.Last(t => t.ActionText == "Undo").Action!(); return true; });
        Assert.That(page.Tiers.Select(t => t.Name), Is.EqualTo(new[] { "God", "A", "B", "C", "E", "D" }), "Undo puts it back in its place");
        Assert.That(page.Tiers[4].Champions.Select(c => c.Id), Is.EqualTo(new[] { "Teemo" }));

        // A role: the pool shows that role; a second list for Top; switching between them.
        page.SetRoleCommand.Execute(page.RoleChoices.Single(o => Equals(o.Value, Position.Middle)));
        Assert.That((page.ListRole, page.Pool.Role, page.RoleLabel), Is.EqualTo(((Position?)Position.Middle, (Position?)Position.Middle, "Middle")));
        page.RenameText = "Mid tiers";
        page.RenameListCommand.Execute(null);
        UiTestHost.Settle(4);
        var view = window.GetVisualDescendants().OfType<TierListsView>().Single();
        WaitForImages();
        Capture("66-tier-lists");
        using (var image = UiTestHost.Run(() => view.RenderImageAsync()))
        {
            Assert.That(image.PixelSize.Width, Is.GreaterThan(1000));
            image.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "66b-tier-list-image.png"));
        }

        UiTestHost.Run(() => page.NewListCommand.ExecuteAsync("Top"));
        Assert.That((page.ListName, page.ListRole, page.Pool.Role), Is.EqualTo(("Top tier list", (Position?)Position.Top, (Position?)Position.Top)));
        Assert.That(page.Lists.Select(l => (l.Name, l.Detail, l.IsActive)), Is.EqualTo(new[] { ("Mid tiers", "Middle · 4", false), ("Top tier list", "Top · 0", true) }));
        UiTestHost.Run(() => page.SwitchListCommand.ExecuteAsync(page.Lists[0]));
        Assert.That(page.Tiers[0].Champions.Select(c => c.Id), Is.EqualTo(new[] { "Orianna", "Syndra" }));

        // Saved: a fresh page (as after a restart) shows the same.
        UiTestHost.Run(async () => { await Vm.Saves.FlushAsync(); return true; });
        var stored = UiTestHost.Run(() => Vm.Repository.GetTierListsAsync());
        Assert.That(stored.Select(l => l.Name), Is.EqualTo(new[] { "Mid tiers", "Top tier list" }));
        Assert.That(stored[0].Tiers.Select(t => (t.Name, t.Color, t.Champions.Count)), Is.EqualTo(new[]
        {
            ("God", "#B98CFF", 2), ("A", "#E0815A", 1), ("B", "#E5C35C", 0), ("C", "#6FCB74", 0), ("E", "#EE5A6F", 1), ("D", "#6FA8F5", 0),
        }));

        // The champion page shows a pill with the champion's tier in each list that ranks it; a click opens that list.
        Vm.OpenChampion("Orianna", ChampionTab.Builds);
        WaitFor(() => Vm.CurrentPage is ChampionDetailViewModel { HasTierBadges: true });
        var champion = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(champion.TierBadges.Select(t => (t.TierName, t.ListName, t.ColorHex)), Is.EqualTo(new[] { ("God", "Mid tiers", "#B98CFF") }));
        UiTestHost.Settle(4);
        Assert.That(window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "HeroTierBadges").IsEffectivelyVisible, Is.True);
        Capture("66c-champion-tier-pill");
        page.Place(Vm.Game.Champion("Orianna")!, page.Tiers[1]); // the list shown is still "Mid tiers"
        UiTestHost.Run(() => champion.OpenTierListCommand.ExecuteAsync(champion.TierBadges[0]));
        Assert.That((Vm.CurrentSection, page.ListName, Vm.CanGoBack), Is.EqualTo((Section.TierLists, "Mid tiers", true)), "Back returns to the champion");
        UiTestHost.Run(() => Vm.GoBackCommand.ExecuteAsync(null));
        WaitFor(() => Vm.CurrentPage is ChampionDetailViewModel { TierBadges.Count: 1 } c && c.TierBadges[0].TierName == "A");
        Assert.That(((ChampionDetailViewModel)Vm.CurrentPage!).TierBadges.Single().TierName, Is.EqualTo("A"), "updated after moving it");
        UiTestHost.Run(() => Vm.NavigateAsync(Section.TierLists));

        // Deleting a list asks first and can be undone.
        var deletingList = page.DeleteListCommand.ExecuteAsync(null);
        WaitFor(() => Vm.Dialog is not null);
        Vm.Dialog!.ConfirmCommand.Execute(null);
        WaitFor(() => deletingList.IsCompleted && page.Lists.Count == 1);
        UiTestHost.Settle(2);
        Assert.That(page.ListName, Is.EqualTo("Top tier list"));
        UiTestHost.Run(async () => { await Vm.Toasts.Last(t => t.ActionText == "Undo").Action!(); return true; });
        Assert.That(page.Lists.Select(l => l.Name), Is.EqualTo(new[] { "Mid tiers", "Top tier list" }));
        Assert.That(page.ListName, Is.EqualTo("Mid tiers"));
        Vm.Toasts.Clear();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
    }

    [AvaloniaTest, Order(47)]
    public void Random_pick_rolls_from_ticked_groups_or_every_champion()
    {
        var window = Window();
        window.KeyPressQwerty(PhysicalKey.Digit8, RawInputModifiers.Control);
        UiTestHost.Settle(10);
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Random), "Ctrl+8 opens random pick");
        var pick = Vm.RandomPick!;
        pick.Random = new Random(7);
        pick.SpeedScale = 0.05;
        pick.UseGroupsCommand.Execute(null);
        pick.Weighted = false;
        Assert.That(pick.Rosters, Is.Not.Empty);
        var active = pick.Rosters[0];
        active.SelectAllCommand.Execute(null);
        Assert.That(pick.CandidateCount, Is.GreaterThan(0));
        Assert.That(pick.CanRoll, Is.True);
        Assert.That(pick.ShowPlaceholder, Is.True);

        UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        Assert.That(pick.IsRolling, Is.False);
        Assert.That(pick.HasResult, Is.True);
        var result = pick.Result!;
        Assert.That(pick.Reel[RandomPickViewModel.ReelCenter].Name, Is.EqualTo(result.Name), "the reel stops on the pick");
        Assert.That(pick.Reel.Zip(pick.Reel.Skip(1)).Count(p => p.First.Name == p.Second.Name), Is.Zero, "neighbouring portraits differ");
        Assert.That(result.Placements, Is.Not.Empty, "shows the groups it's in");
        Assert.That(result.ChanceText, Does.Contain("chance"));
        Assert.That(pick.History.Select(h => h.Name), Is.EqualTo(new[] { result.Name }));
        Assert.That(pick.RollText, Is.EqualTo("Roll again"));

        // Only one group ticked: every pick comes from it.
        active.SelectNoneCommand.Execute(null);
        Assert.That(pick.CanRoll, Is.False);
        Assert.That(pick.EmptyText, Does.StartWith("Tick"));
        var group = active.Groups.First(g => g.Group.Entries.Count > 1);
        group.IsChecked = true;
        Assert.That(pick.CandidateCount, Is.EqualTo(group.Group.Entries.Select(e => e.ChampionId).Distinct().Count()));
        pick.SpeedScale = 0;
        for (var i = 0; i < 10; i++)
        {
            UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
            Assert.That(group.Group.Entries.Select(e => e.ChampionId), Does.Contain(pick.Result!.Champion.Id));
        }
        pick.Weighted = true;
        UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
        Assert.That(pick.Result!.ChanceText, Does.Contain("weighted"));
        pick.Weighted = false;

        pick.UseAllChampionsCommand.Execute(null);
        Assert.That(pick.CandidateCount, Is.EqualTo(Vm.Game.Champions.Count));
        UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
        Assert.That(pick.Result, Is.Not.Null);
        var saved = Vm.Preferences.Get(RandomPickViewModel.PrefsKey, new RandomPickViewModel.RandomPickPrefs());
        Assert.That(saved.AllChampions, Is.True);
        Assert.That(saved.GroupIds, Is.EqualTo(new[] { group.Group.Id }), "the ticked groups are remembered");

        // R rolls again.
        Assert.That(pick.History, Has.Count.EqualTo(12), "earlier picks keep the last 12");
        var before = pick.Result;
        window.KeyPressQwerty(PhysicalKey.R, RawInputModifiers.None);
        UiTestHost.Settle(5);
        Assert.That(pick.Result, Is.Not.SameAs(before));

        // Screenshot: the active roster's groups, landed on a pick, with the animation.
        pick.UseGroupsCommand.Execute(null);
        active.SelectAllCommand.Execute(null);
        pick.ClearHistoryCommand.Execute(null);
        pick.Random = new Random(3);
        for (var i = 0; i < 4; i++) UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
        pick.SpeedScale = 0.05;
        UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
        UiTestHost.Settle(40);
        Capture("47-random-pick");
    }

    private static RandomPickView RandomPickView(Window window) => window.GetVisualDescendants().OfType<RandomPickView>().First(v => v.IsEffectivelyVisible);

    private static void WaitFor(Func<bool> condition, int rounds = 300)
    {
        for (var i = 0; i < rounds && !condition(); i++)
        {
            Thread.Sleep(20);
            UiTestHost.Settle(1);
        }
    }

    [AvaloniaTest, Order(48)]
    public void Random_pick_rolls_a_team_by_role_or_with_friends_and_shares_images()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Random));
        UiTestHost.Settle(5);
        var pick = Vm.RandomPick!;
        pick.Random = new Random(11);
        pick.SpeedScale = 0.05;

        // Choices saved by 1.7 still load: a single pick, no friends.
        var old = System.Text.Json.JsonSerializer.Deserialize<RandomPickViewModel.RandomPickPrefs>("{\"AllChampions\":true,\"Weighted\":true,\"GroupIds\":[3]}")!;
        Assert.That(old.AllChampions && old.Weighted && !old.TeamMode && !old.TeamFromFriends && old.Friends is null, Is.True);
        Assert.That(old.GroupIds, Is.EqualTo(new[] { 3 }));

        // Single pick shares as an image.
        pick.UseSingleCommand.Execute(null);
        pick.UseAllChampionsCommand.Execute(null);
        UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        using (var single = UiTestHost.Run(() => RandomPickView(window).RenderShareImageAsync(TimeSpan.FromSeconds(20)), 40))
        {
            Assert.That(single, Is.Not.Null);
            Assert.That(single!.PixelSize.Width, Is.GreaterThanOrEqualTo(1900), "960 wide at 2×");
            single.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "48-pick-image.png"));
        }

        // Team: every champion by role.
        pick.UseTeamCommand.Execute(null);
        pick.UseRolesCommand.Execute(null);
        Assert.That(pick.CandidateText, Is.EqualTo("Team of 5: one per role"));
        Assert.That(pick.ShowHistory, Is.False, "earlier picks are for single picks");
        UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        Assert.That(pick.IsRolling, Is.False);
        Assert.That(pick.ShowTeam, Is.True);
        Assert.That(pick.Seats.Select(s => s.Seat.Role), Is.EqualTo(PositionInfo.All));
        Assert.That(pick.Seats.All(s => s.IsLanded && s.HasChampion), Is.True);
        Assert.That(pick.Seats.Select(s => s.Champion!.Id).Distinct().Count(), Is.EqualTo(5), "never the same champion twice");
        if (Game.PositionsAvailable)
            Assert.That(pick.Seats.All(s => s.Champion!.Positions.Contains(s.Seat.Role)), Is.True, "each from champions who play the role");
        Assert.That(pick.Seats.Select(s => s.SpinName), Is.EqualTo(pick.Seats.Select(s => s.ChampionName)), "the portraits settle on the picks");
        Assert.That(pick.RollText, Is.EqualTo("Roll a new team"));

        // Re-roll one seat: the rest stays.
        var others = pick.Seats.Where((_, i) => i != 2).Select(s => s.Champion!.Id).ToList();
        UiTestHost.Run(() => pick.Seats[2].RerollCommand.ExecuteAsync(null));
        UiTestHost.Settle(3);
        Assert.That(pick.Seats.Where((_, i) => i != 2).Select(s => s.Champion!.Id), Is.EqualTo(others));
        Assert.That(others, Does.Not.Contain(pick.Seats[2].Champion!.Id));

        using (var team = UiTestHost.Run(() => RandomPickView(window).RenderShareImageAsync(TimeSpan.FromSeconds(30)), 60))
        {
            Assert.That(team, Is.Not.Null);
            Assert.That(team!.PixelSize.Width, Is.GreaterThan(2000), "five columns at 2×");
            team.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "48-team-image.png"));
        }

        // You and a friend: a role each, from their own group for it (or any champion for that role).
        var path = Path.Combine(UiTestHost.Root, "Alex.rcroster");
        var friendGroups = new List<RosterGroup>
        {
            new() { Name = "Top", Role = Position.Top, Entries = [new RosterEntry { ChampionId = "Garen", Priority = ChampionPriority.Main }] },
            new() { Name = "Jungle", Role = Position.Jungle, Entries = [new RosterEntry { ChampionId = "LeeSin" }] },
        };
        File.WriteAllText(path, SharedRosterFile.Create("Duo", friendGroups, includeRatings: true, null, "1.8.0", Game.Version).Serialize());
        pick.UseFriendsCommand.Execute(null);
        foreach (var f in pick.Players.Where(p => p.IsFriend).ToList()) f.RemoveCommand.Execute(null);
        UiTestHost.Run(() => pick.AddFriendFromFileAsync(path));
        Assert.That(pick.Players.Select(p => p.Name), Is.EqualTo(new[] { "You", "Alex" }));
        Assert.That(pick.CandidateText, Is.EqualTo("Team of 2: you and 1 friend"));
        var yourGroups = pick.Players[0].Groups;
        pick.SpeedScale = 0;
        for (var i = 0; i < 25; i++)
        {
            UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
            Assert.That(pick.Seats, Has.Count.EqualTo(2));
            Assert.That(pick.Seats.Select(s => s.Seat.Role).Distinct().Count(), Is.EqualTo(2), "a different role each");
            var alex = pick.Seats.Single(s => s.PlayerName == "Alex");
            if (alex.Seat.Role == Position.Top) Assert.That(alex.Champion!.Id, Is.EqualTo("Garen"));
            else if (alex.Seat.Role == Position.Jungle) Assert.That(alex.Champion!.Id, Is.EqualTo("LeeSin"));
            else Assert.That(alex.SourceText, Does.StartWith("No "), "no group for that role: any champion for it");
            var you = pick.Seats.Single(s => s.PlayerName == "You");
            var own = yourGroups.Where(g => g.Role == you.Seat.Role).SelectMany(g => g.Entries).Select(e => e.ChampionId).ToList();
            if (own.Count > 0 && you.Seat.Source == SeatSource.Groups) Assert.That(own, Does.Contain(you.Champion!.Id));
        }
        var saved = Vm.Preferences.Get(RandomPickViewModel.PrefsKey, new RandomPickViewModel.RandomPickPrefs());
        Assert.That(saved.TeamMode && saved.TeamFromFriends, Is.True);
        Assert.That(saved.Friends!.Select(f => f.Name), Is.EqualTo(new[] { "Alex" }), "friends are remembered");
        Assert.That(saved.Friends![0].Groups!.SelectMany(g => g.Entries).Select(e => e.ChampionId), Is.EquivalentTo(new[] { "Garen", "LeeSin" }));

        // Not a roster file.
        File.WriteAllText(path, "{\"hello\": 1}");
        UiTestHost.Run(() => pick.AddFriendFromFileAsync(path));
        Assert.That(pick.Players, Has.Count.EqualTo(2));

        // Screenshot: a full team by role.
        pick.UseRolesCommand.Execute(null);
        pick.Random = new Random(5);
        pick.SpeedScale = 0;
        UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
        UiTestHost.Run(() => images().WarmAsync(pick.Seats.Select(s => s.CenteredUrl), 900, TimeSpan.FromSeconds(60)), 90);
        Vm.Toasts.Clear();
        UiTestHost.Settle(20);
        Capture("48-team-roll");

        // Back to a single pick for the next run.
        pick.UseSingleCommand.Execute(null);
        static AssetImageService images() => UiTestHost.Services.GetRequiredService<AssetImageService>();
    }

    [AvaloniaTest, Order(49)]
    public void Quick_look_enemy_tab_shows_the_matchup_overview()
    {
        var window = Window();
        Vm.OpenQuickLook("Ahri", Position.Middle);
        UiTestHost.Settle(10);
        var quick = Vm.QuickLook;
        WaitFor(() => quick.ChampionName == "Ahri");
        quick.ShowEnemyCommand.Execute(null);
        Assert.That(quick.ShowEnemyPicker, Is.True);
        quick.EnemySearch = "fiz";
        Assert.That(quick.EnemyResults.First().Name, Is.EqualTo("Fizz"));
        Assert.That(quick.EnemyResults.Select(r => r.Id), Does.Not.Contain("Ahri"), "not yourself");
        UiTestHost.Run(() => quick.PickFirstEnemyCommand.ExecuteAsync(null));
        var overview = quick.Matchup;
        WaitFor(() => overview.AbilityPairs.Count == 5 && overview.AbilityPairs.All(p => p.Mine is not null && p.Theirs is not null));
        Assert.That(quick.EnemyName, Is.EqualTo("Fizz"));
        Assert.That(quick.ShowEnemyContent, Is.True);
        Assert.That(overview.IsComparing, Is.True);
        Assert.That(overview.VersusText, Is.EqualTo("Ahri vs Fizz"));

        // Abilities side by side: cooldowns at every rank.
        var q = overview.AbilityPairs.Single(p => p.Mine!.Slot == 'Q');
        Assert.That(q.Theirs!.CooldownText, Does.StartWith("Cooldown ").And.EndWith("s"));
        Assert.That(q.Theirs.CooldownText, Does.Contain("/"), "a cooldown per rank");

        // Stats at a level: Ahri outranges Fizz.
        overview.Level = 1;
        var range = overview.Stats.Single(s => s.Label == "Attack range");
        Assert.That(range.MineText, Is.EqualTo("550"));
        Assert.That(range.TheirsText, Is.EqualTo(ChampionMath.Number(Game.Champion("Fizz")!.Stats!.AttackRange, 0)));
        Assert.That(range.MineAhead, Is.True);
        Assert.That(range.TheirsAhead, Is.False);
        var health1 = overview.Stats.Single(s => s.Label == "Health").MineText;
        overview.Level = 9;
        Assert.That(overview.Stats.Single(s => s.Label == "Health").MineText, Is.Not.EqualTo(health1), "stats follow the level");

        // Your notes, and the ultimates.
        WaitFor(() => overview.HasNotes);
        Assert.That(overview.Notes.Single().NoteText, Does.Contain("Zhonya"));
        Assert.That(overview.Notes.Single().KindText, Is.EqualTo("WEAK AGAINST"));
        WaitFor(() => overview.Spikes.Count == 2);
        Assert.That(overview.Spikes[0].RanksText, Is.EqualTo("Ranks at levels 6, 11 and 16"));
        UiTestHost.Settle(5);
        WaitForImages(12);
        CaptureWindow(window.QuickLookWindow!, "49-quick-look-enemy");

        // The opponent is remembered per champion.
        Vm.OpenQuickLook("Lux");
        WaitFor(() => quick.ChampionName == "Lux");
        Assert.That(quick.HasEnemy, Is.False);
        Vm.OpenQuickLook("Ahri", Position.Middle);
        WaitFor(() => quick.ChampionName == "Ahri" && quick.HasEnemy);
        Assert.That(quick.EnemyName, Is.EqualTo("Fizz"));
        quick.ClearEnemyCommand.Execute(null);
        Assert.That(quick.HasEnemy, Is.False);
        quick.ShowBuildCommand.Execute(null);
        window.QuickLookWindow!.Hide();
    }

    [AvaloniaTest, Order(49)]
    public void Matchup_page_shows_one_champion_or_two_side_by_side()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Matchup));
        var page = Vm.Matchup!;
        Assert.That(Vm.CurrentPage, Is.SameAs(page));
        UiTestHost.Run(() => page.ShowAsync(null, null));
        Assert.That(page.Overview.HasAny, Is.False);

        // Their champion alone: abilities, stats with growth, and your notes against them from any champion.
        page.TheirsPicker.Query = "fiz";
        Assert.That(page.TheirsPicker.Results.First().Name, Is.EqualTo("Fizz"));
        UiTestHost.Run(() => page.TheirsPicker.PickFirstCommand.ExecuteAsync(null));
        var overview = page.Overview;
        WaitFor(() => overview.SingleAbilities.Count == 5);
        Assert.That(overview.IsSingle, Is.True);
        Assert.That(overview.SingleAbilities[0].IsPassive, Is.True);
        var health = overview.Stats.Single(s => s.Label == "Health");
        Assert.That(health.HasGrowth, Is.True);
        Assert.That(health.GrowthText, Does.StartWith("+").And.EndWith("per level"));
        WaitFor(() => overview.HasNotes);
        Assert.That(overview.Notes.Single().RoleText, Does.StartWith("Ahri · "), "names your champion");
        overview.SingleAbilities[1].ToggleCommand.Execute(null);
        Assert.That(overview.SingleAbilities[1].IsExpanded, Is.True);
        overview.Level = 6;
        UiTestHost.Settle(5);
        WaitForImages(12);
        Capture("71-matchup-single");

        // Add your champion: side by side; swap; clear; and the pair is remembered.
        page.MinePicker.Query = "ahri";
        UiTestHost.Run(() => page.MinePicker.PickFirstCommand.ExecuteAsync(null));
        WaitFor(() => overview.AbilityPairs.Count == 5 && overview.AbilityPairs.All(p => p.Mine is not null && p.Theirs is not null));
        Assert.That(overview.IsComparing, Is.True);
        Assert.That(overview.CanEditNotes, Is.True);
        Assert.That(overview.Notes.Single().RoleText, Does.Not.Contain("Ahri"), "your champion is implied");
        var range = overview.Stats.Single(s => s.Label == "Attack range");
        Assert.That(range.MineAhead, Is.True);
        // Each number as a lead bar towards whoever is ahead; text rows (different resources) have none.
        Assert.That(range.HasBar, Is.True);
        Assert.That(LeadBar.Lead(range.MineValue, range.TheirsValue), Is.EqualTo(1), "a big lead fills your half");
        Assert.That(LeadBar.Lead(90, 100), Is.EqualTo(-0.4).Within(1e-9), "10% behind, of 25%");
        Assert.That(LeadBar.Lead(3, 5, lowerIsBetter: true), Is.GreaterThan(0), "fewer deaths is ahead");
        Assert.That(LeadBar.Lead(5, 5), Is.EqualTo(0));
        Assert.That(SegmentedBar.Shares([new BarSegment("a", 3, 0), new BarSegment("b", 1, 1)]), Is.EqualTo(new[] { 0.75, 0.25 }));
        Assert.That(new WinRateBar { Games = 4 }.IsFaded, Is.True);
        Assert.That(new WinRateBar { Games = 5 }.IsFaded, Is.False);
        Assert.That(DeltaBar.RangeOf([120, -480, double.NaN], 500), Is.EqualTo(500), "at least the floor");
        Assert.That(DeltaBar.RangeOf([120, -880], 500), Is.EqualTo(880));
        UiTestHost.Settle(5);
        Assert.That(window.GetVisualDescendants().OfType<LeadBar>().Count(b => b.IsEffectivelyVisible), Is.EqualTo(overview.Stats.Count(s => s.HasBar)));
        WaitForImages(12);
        Capture("71b-matchup-compare");

        UiTestHost.Run(() => page.SwapCommand.ExecuteAsync(null));
        Assert.That(overview.Mine?.Id, Is.EqualTo("Fizz"));
        Assert.That(overview.Theirs?.Id, Is.EqualTo("Ahri"));
        Assert.That(Vm.Preferences.Get("matchup.mine", ""), Is.EqualTo("Fizz"));
        UiTestHost.Run(() => page.SwapCommand.ExecuteAsync(null));
        UiTestHost.Run(() => page.MinePicker.ClearCommand.ExecuteAsync(null));
        Assert.That(overview.IsSingle, Is.True);
        Assert.That(overview.Theirs?.Id, Is.EqualTo("Fizz"));

        // From a champion's matchup: Ahri against Fizz.
        Vm.OpenChampion("Ahri", ChampionTab.Matchups);
        var champion = (ChampionDetailViewModel)Vm.CurrentPage!;
        WaitFor(() => champion.Matchups.Weak.Items.Any(m => m.OpponentId == "Fizz"));
        champion.Matchups.Weak.Items.First(m => m.OpponentId == "Fizz").OverviewCommand.Execute(null);
        WaitFor(() => Vm.CurrentSection == Section.Matchup && page.Overview.IsComparing);
        Assert.That(page.MinePicker.Champion?.Id, Is.EqualTo("Ahri"));
        Assert.That(Vm.CanGoBack, Is.True);
    }

    [AvaloniaTest, Order(65)]
    public void Counter_plan_lists_your_answers_per_role_and_draft_shows_them()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.CounterPlan));
        var page = Vm.CounterPlan!;
        Assert.That(Vm.CurrentPage, Is.SameAs(page));
        WaitFor(() => page.SourceText.StartsWith("Win rates"));
        page.Roles.Single(r => r.Role == Position.Middle).IsSelected = true;
        Assert.That(page.Role, Is.EqualTo(Position.Middle));
        Assert.That(page.Rows.Count, Is.EqualTo(Vm.Game.Champions.Count), "every champion");
        Assert.That(page.Summary, Does.StartWith("0 of "));

        // Katarina: OP.GG suggests Galio (56%); Orianna loses to her, so she isn't suggested.
        page.Search = "kat";
        var kat = page.Rows.Single(r => r.Enemy.Id == "Katarina");
        kat.ToggleCommand.Execute(null);
        Assert.That(kat.IsExpanded, Is.True);
        var galio = kat.Suggestions.First(s => s.Name == "Galio");
        Assert.That(galio.WinRateText, Is.EqualTo(MetaFormat.Percent(0.56)));
        Assert.That(kat.Suggestions.Any(s => s.Name == "Orianna"), Is.False);
        UiTestHost.Run(async () => { await galio.AddCommand.ExecuteAsync(null); return true; });
        kat.Query = "anni";
        UiTestHost.Run(async () => { await kat.PickFirstCommand.ExecuteAsync(null); return true; });
        Assert.That(kat.Answers.Select(a => a.Name), Is.EqualTo(new[] { "Galio", "Annie" }), "added last");
        Assert.That(kat.Suggestions.Any(s => s.Name == "Galio"), Is.False, "an answer isn't suggested again");
        Assert.That(kat.Answers[0].WinRateText, Is.EqualTo(MetaFormat.Percent(0.56)));
        kat.Answers[0].Note = "Taunt her ult";

        // Reorder, remove and undo.
        UiTestHost.Run(async () => { await kat.Answers[1].MoveUpCommand.ExecuteAsync(null); return true; });
        Assert.That(kat.Answers.Select(a => a.Name), Is.EqualTo(new[] { "Annie", "Galio" }));
        UiTestHost.Run(async () => { await kat.Answers[0].RemoveCommand.ExecuteAsync(null); return true; });
        Assert.That(kat.Answers.Select(a => a.Name), Is.EqualTo(new[] { "Galio" }));
        WaitFor(() => Vm.Toasts.Any(t => t.ActionText == "Undo"));
        Assert.That(Vm.Toasts.Last().Message, Is.EqualTo("Removed Annie from your answers to Katarina."));
        UiTestHost.Run(async () => { await Vm.Toasts.Last(t => t.ActionText == "Undo").Action!(); return true; });
        Assert.That(kat.Answers.Select(a => a.Name), Is.EqualTo(new[] { "Annie", "Galio" }), "back in first place");
        UiTestHost.Run(async () => { await kat.Answers[0].MoveDownCommand.ExecuteAsync(null); return true; });
        UiTestHost.Run(async () => { await Vm.Saves.FlushAsync(); return true; });
        var stored = UiTestHost.Run(() => Vm.Repository.GetCounterAnswersAsync(Position.Middle));
        Assert.That(stored.Select(a => (a.ChampionId, a.Note)), Is.EqualTo(new[] { ("Galio", "Taunt her ult"), ("Annie", "") }));

        // Ahri too, then only the planned ones.
        page.Search = "";
        var ahri = page.Rows.Single(r => r.Enemy.Id == "Ahri");
        ahri.ToggleCommand.Execute(null);
        Assert.That(ahri.Suggestions.Select(s => s.Name), Does.Contain("Annie"), "51.8% against her");
        UiTestHost.Run(async () => { await ahri.Suggestions.First(s => s.Name == "Annie").AddCommand.ExecuteAsync(null); return true; });
        ahri.ToggleCommand.Execute(null);
        page.PlannedOnly = true;
        Assert.That(page.Rows.Select(r => r.Enemy.Id), Is.EqualTo(new[] { "Ahri", "Katarina" }), "only the planned ones");
        Assert.That(page.Summary, Does.StartWith("2 of "));
        UiTestHost.Settle(5);
        WaitForImages(12);
        Capture("72-counter-plan");

        // Another role has its own plan.
        page.Roles.Single(r => r.Role == Position.Top).IsSelected = true;
        Assert.That(page.HasRows, Is.False);
        Assert.That(page.EmptyText, Does.StartWith("No answers for Top yet"));
        page.PlannedOnly = false;
        page.Roles.Single(r => r.Role == Position.Middle).IsSelected = true;

        // Draft: Katarina locks in for Middle; your plan shows first, and its picks are marked.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Draft));
        var draft = Vm.Draft!;
        WaitFor(() => draft.HasMeta);
        draft.NewDraftCommand.Execute(null);
        draft.IsBlue = true;
        draft.SeatNumber = 4;
        draft.SelectedGroup = draft.Groups.Single(g => g.Label == "Middle");
        draft.SkipBansCommand.Execute(null);
        draft.AddChampionCommand.Execute(draft.Picker.Find("Jinx")!);
        draft.AddChampionCommand.Execute(draft.Picker.Find("Katarina")!);
        draft.RedPicks[0].SetRoleCommand.Execute(Position.Middle);
        draft.AddChampionCommand.Execute(draft.Picker.Find("Annie")!);
        Assert.That(draft.LaneText, Does.StartWith("Lane opponent: Katarina"));
        Assert.That(draft.PlanHeader, Is.EqualTo("YOUR PLAN INTO KATARINA"));
        Assert.That(draft.Plan.Select(p => (p.Name, p.Note, p.Unavailable)), Is.EqualTo(new[] { ("Galio", "Taunt her ult", ""), ("Annie", "", "Taken") }));
        Assert.That(draft.Options.Concat(draft.Outside).Where(o => o.Name == "Galio").Select(o => o.PlanText), Is.All.EqualTo("Plan #1"));
        UiTestHost.Settle(5);
        WaitForImages(12);
        Capture("72b-draft-plan");

        // Edit plan: the Counter plan opens on Katarina in Middle; Back returns to the draft.
        draft.OpenPlanCommand.Execute(null);
        WaitFor(() => Vm.CurrentSection == Section.CounterPlan);
        Assert.That(page.Rows.Single().Enemy.Id, Is.EqualTo("Katarina"), "found by name");
        Assert.That(page.Rows.Single().IsExpanded, Is.True);
        Assert.That(page.Role, Is.EqualTo(Position.Middle));
        Assert.That(Vm.CanGoBack, Is.True);
        draft.NewDraftCommand.Execute(null);

        // Leave nothing behind for later tests.
        foreach (var a in UiTestHost.Run(() => Vm.Repository.GetCounterAnswersAsync()))
            UiTestHost.Run(() => Vm.Repository.DeleteCounterAnswerAsync(a.Id));
    }

    /// <summary>
    /// The Counter plan with a Riot account: the champions you've beaten the enemy with in lane in that role are
    /// suggested (won at least as many as lost), and each answer shows your record with it against them.
    /// </summary>
    [AvaloniaTest]
    public void Counter_plan_shows_your_lane_record_and_suggests_from_your_games()
    {
        try
        {
            var window = Window();
            UiTestHost.Run(() => Vm.NavigateAsync(Section.CounterPlan));
            var page = Vm.CounterPlan!;
            page.PlannedOnly = false;
            page.Search = "";
            var zed0 = page.Rows.First(r => r.Enemy.Id == "Zed");
            Assert.That(zed0.ShowGameSuggestions, Is.False, "no Riot account yet");

            ConnectTestAccount();
            UiTestHost.Run(async () => { await Vm.OpenCounterPlanAsync(Position.Middle, "Zed"); return true; });
            WaitFor(() => Vm.CurrentSection == Section.CounterPlan && page.SourceText.StartsWith("Win rates"));
            WaitFor(() => page.HasHistory);
            var zed = page.Rows.Single(r => r.Enemy.Id == "Zed");
            Assert.That(zed.IsExpanded && zed.ShowGameSuggestions, Is.True);
            // Against Zed in Middle: Viktor 1W 0L, Ahri 4W 1L; Orianna and Syndra lost theirs.
            Assert.That(zed.GameSuggestions.Select(s => (s.Name, s.RecordText)), Is.EqualTo(new[] { ("Viktor", "1W 0L"), ("Ahri", "4W 1L") }));
            Assert.That(zed.GameSuggestions[1].Tip, Is.EqualTo("Add Ahri: your record in lane against Zed with it is 4W 1L."));

            UiTestHost.Run(async () => { await zed.GameSuggestions[1].AddCommand.ExecuteAsync(null); return true; });
            var ahri = zed.Answers.Single();
            Assert.That((ahri.Name, ahri.HasRecord, ahri.RecordText), Is.EqualTo(("Ahri", true, "4W 1L")));
            Assert.That(ahri.RecordTip, Is.EqualTo("Your games as Ahri against Zed in lane (Middle): 4W 1L."));
            Assert.That(zed.GameSuggestions.Select(s => s.Name), Is.EqualTo(new[] { "Viktor" }), "an answer isn't suggested again");
            UiTestHost.Settle(5);
            Vm.Toasts.Clear();
            WaitForImages(8);
            Capture("72c-counter-plan-your-games");

            // No games against them: the section says so; another role has none of these games.
            UiTestHost.Run(() => page.ShowAsync(Position.Top, "Zed"));
            var topZed = page.Rows.Single(r => r.Enemy.Id == "Zed");
            Assert.That(topZed.HasGameSuggestions, Is.False);
            Assert.That(topZed.GameSuggestionsEmptyText, Is.EqualTo("No lane games against Zed in Top that you won more than you lost."));
        }
        finally
        {
            foreach (var a in UiTestHost.Run(() => Vm.Repository.GetCounterAnswersAsync()))
                UiTestHost.Run(() => Vm.Repository.DeleteCounterAnswerAsync(a.Id));
            RemoveTestAccount();
        }
    }

    [AvaloniaTest, Order(50)]
    public void Stats_items_rosters_and_matchups_export_as_csv()
    {
        Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Stats));
        var stats = (ChampionStatsViewModel)Vm.CurrentPage!;
        var csv = stats.ToCsv();
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.That(lines[0], Does.StartWith("Champion,Class,Roles,Melee or ranged,In my roster,Level,Health,Mana,Attack damage"));
        Assert.That(lines, Has.Length.EqualTo(stats.Rows.Count + 1));
        Assert.That(lines.Single(l => l.StartsWith("Ahri,")), Does.Contain(",Ranged,Yes,"));

        UiTestHost.Run(() => Vm.NavigateAsync(Section.Items));
        var items = (ItemsViewModel)Vm.CurrentPage!;
        csv = items.ToCsv();
        lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.That(lines[0], Does.StartWith("Item,Item id,Tier,Cost,Gold value,Gold efficiency %"));
        Assert.That(lines.Length, Is.GreaterThanOrEqualTo(items.Tiles.Count + 1), "notes with line breaks are quoted, so lines ≥ rows");
        Assert.That(lines.Any(l => l.Contains("Ability Power")), Is.True);

        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var rosters = UiTestHost.Run(() => Vm.Rosters!.RostersCsvAsync());
        Assert.That(rosters, Does.StartWith("Roster,Group,Role,Champion,Priority,Stars,Added\r\n"));
        Assert.That(rosters, Does.Contain(",Ahri,"));
        var matchups = UiTestHost.Run(() => Vm.Rosters!.MatchupsCsvAsync());
        Assert.That(matchups, Does.StartWith("Champion,Opponent,Role,Matchup,Note\r\n"));
        Assert.That(matchups, Does.Contain("Ahri,Fizz,All roles,Weak against,Hold R for his E. Rush Zhonya's."));

        var path = Path.Combine(UiTestHost.Root, "matchups.csv");
        UiTestHost.Run(() => Csv.SaveAsync(path, matchups));
        var bytes = File.ReadAllBytes(path);
        Assert.That(bytes.Take(3), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }), "UTF-8 with a byte order mark, for Excel");
    }

    [AvaloniaTest, Order(51)]
    public void Champion_meta_tab_shows_win_rate_over_days_and_lane_matchups()
    {
        var window = Window();
        Vm.OpenChampion("Ahri", ChampionTab.Meta);
        UiTestHost.Settle(10);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var meta = page.Meta;
        WaitFor(() => !meta.IsLoading && meta.ShowContent);

        Assert.That(page.IsMetaTab, Is.True);
        Assert.That(meta.Roles.Select(r => r.Position), Is.EqualTo(new[] { Position.Middle, Position.Top, Position.Jungle }), "most played first, estimates last");
        Assert.That(meta.Roles.Select(r => r.IsEstimated), Is.EqualTo(new[] { false, false, true }));
        Assert.That(meta.Roles[2].Label, Is.EqualTo("Jungle · estimate"));
        Assert.That(meta.Roles[0].Tip, Is.EqualTo("96% of Ahri's ranked games are played in Middle"));
        Assert.That(meta.HasCoverageText, Is.False, "Ahri's published roles cover 99% of her games");
        Assert.That(meta.IsEstimatedRole, Is.False);
        Assert.That(meta.SelectedRole!.Position, Is.EqualTo(Position.Middle));
        Assert.That(meta.SelectedRole.Label, Is.EqualTo("Middle · 96%"));
        Assert.That(meta.WinRatePoints, Has.Count.EqualTo(30));
        Assert.That(meta.WinRatePoints[^1].Day, Is.EqualTo(FakeMetaStats.Newest));
        Assert.That(meta.WinRateText, Is.EqualTo("51.4%"));
        Assert.That(meta.HasChange, Is.True);
        // Since the earliest day (30 days here), rounded before it's shown: never "−0.0" or "+0.0", and the colour
        // follows the sign shown.
        var shownDelta = Math.Round((meta.WinRatePoints[^1].Value - meta.WinRatePoints[0].Value) * 100, 2);
        Assert.That(meta.ChangeText, Does.Not.Match(@"^[+−]0\.0 pts"));
        Assert.That(meta.ChangeText, Does.EndWith("since " + meta.WinRatePoints[0].Day.ToString("MMM d")));
        Assert.That((meta.ChangeIsUp, meta.ChangeIsDown), Is.EqualTo((shownDelta > 0, shownDelta < 0)));
        if (shownDelta == 0) Assert.That(meta.ChangeText, Does.StartWith("No change"));
        // Hundredths show, like the chart (a +0.03 rise isn't "no change"); smaller than that is.
        Assert.That(MetaViewModel.DescribeChange(0.5100, 0.5103, "Nov 30"), Is.EqualTo(("+0.03 pts since Nov 30", 1)));
        Assert.That(MetaViewModel.DescribeChange(0.5100, 0.5000, "Nov 30"), Is.EqualTo(("−1.0 pts since Nov 30", -1)));
        Assert.That(MetaViewModel.DescribeChange(0.5100, 0.5113, "Nov 30"), Is.EqualTo(("+0.13 pts since Nov 30", 1)));
        Assert.That(MetaViewModel.DescribeChange(0.5100, 0.510004, "Nov 30"), Is.EqualTo(("No change since Nov 30", 0)));
        // Every opponent OP.GG has data for, not just its top 3 each way.
        var favourable = FakeMetaStats.AhriMid.Count(m => (double)m.Wins / m.Games >= 0.5);
        Assert.That(meta.StrongAgainst.Count + meta.WeakAgainst.Count, Is.EqualTo(52));
        Assert.That(meta.StrongAgainst, Has.Count.EqualTo(favourable));
        Assert.That(meta.StrongTitle, Is.EqualTo($"STRONG AGAINST  {favourable}"));
        Assert.That(meta.MatchupSummary, Does.Match($"^52 opponents · {favourable} favou?rable"), "US English spells it favorable");
        Assert.That(meta.StrongAgainst.Take(2).Select(r => r.Name), Is.EqualTo(new[] { "Smolder", "Malphite" }), "best matchup first");
        Assert.That(meta.WeakAgainst[0].Name, Is.EqualTo("Annie"), "worst matchup first");
        Assert.That(meta.WeakAgainst[0].WinRateText, Is.EqualTo((2458.0 / 5096 * 100).ToString("0.0") + "%"));
        Assert.That(meta.StrongAgainst.Select(r => r.WinRate), Is.Ordered.Descending);
        Assert.That(meta.WeakAgainst.Select(r => r.WinRate), Is.Ordered.Ascending);
        Assert.That(meta.SourceText, Does.Contain("Emerald+ ranked").And.Contain("patch 16.23"));
        Assert.That(meta.OpggUrl, Is.EqualTo("https://op.gg/lol/champions/ahri/build/mid"));

        // Sort by games: the opponents met most often first, on both sides.
        meta.SortMatchupsCommand.Execute("games");
        Assert.That(meta.StrongAgainst[0].Name, Is.EqualTo("Sylas"));
        Assert.That(meta.StrongAgainst.Select(r => r.Games), Is.Ordered.Descending);
        Assert.That(meta.WeakAgainst.Select(r => r.Games), Is.Ordered.Descending);
        Assert.That(Vm.Preferences.Get("meta.sortByGames", false), Is.True);
        meta.SortMatchupsCommand.Execute("winrate");
        Assert.That(meta.SortByWinRate, Is.True);

        // Find one opponent.
        meta.MatchupSearch = "twisted";
        Assert.That(meta.StrongAgainst.Concat(meta.WeakAgainst).Select(r => r.Name).Single(), Is.EqualTo("Twisted Fate"));
        meta.MatchupSearch = "";
        Assert.That(meta.StrongAgainst.Count + meta.WeakAgainst.Count, Is.EqualTo(52));

        // Chart one matchup over the days next to the overall win rate.
        var zed = meta.StrongAgainst.Single(r => r.Name == "Zed");
        meta.SelectOpponentCommand.Execute(zed);
        Assert.That(meta.HasOpponent, Is.True);
        Assert.That(zed.IsSelected, Is.True);
        Assert.That(meta.OpponentPoints, Has.Count.EqualTo(30));
        Assert.That(meta.OpponentPoints[^1].Value, Is.EqualTo(4142.0 / 8185).Within(1e-9));
        Assert.That(meta.OpponentLabel, Is.EqualTo("vs Zed"));
        Assert.That(meta.OpponentText, Does.StartWith("50.6% against Zed"));

        var view = window.GetVisualDescendants().OfType<MetaView>().Single(v => v.IsEffectivelyVisible);
        UiTestHost.Settle(5);
        var chart = view.GetVisualDescendants().OfType<DayChart>().Single();
        Assert.That(chart.Bounds.Width, Is.GreaterThan(300));
        Assert.That(chart.ComparePoints, Has.Count.EqualTo(30));
        // The value axis zooms in on win rates that move by tenths of a point; flat ones keep the wide scale with 50%.
        var (zMin, zMax, zStep) = DayChart.ValueRange(0.4931, 0.4952, 0.5, chart.MinSpan);
        Assert.That((zMin, zMax), Is.EqualTo((0.492, 0.4965)).Within(0.0011), "0.2 points of movement: about 0.4 points shown");
        Assert.That(zMax - zMin, Is.LessThan(0.006));
        Assert.That(zStep, Is.LessThanOrEqualTo(0.001), "gridlines every tenth of a point or finer");
        var (fMin, fMax, _) = DayChart.ValueRange(0.4940, 0.4942, 0.5, chart.MinSpan);
        Assert.That(fMax - fMin, Is.GreaterThanOrEqualTo(chart.MinSpan), "flat: the wide scale");
        Assert.That(fMax, Is.GreaterThanOrEqualTo(0.5), "flat: the 50% line in view");
        var (bMin, bMax, _) = DayChart.ValueRange(0.47, 0.53, 0.5, chart.MinSpan);
        Assert.That((bMin <= 0.47, bMax >= 0.53, bMax - bMin <= 0.1 + 1e-9), Is.EqualTo((true, true, true)), "big swings fit");
        Assert.That(view.GetVisualDescendants().OfType<WinRateBar>().Count(), Is.EqualTo(52));
        Capture("51-champion-meta");

        // Touch: a tap shows a day's values, dragging sideways moves along the days, lifting the finger hides them; a
        // finger that moves up or down first is scrolling the page, and the chart lets it go.
        var at = chart.TranslatePoint(new Point(chart.Bounds.Width * 0.3, chart.Bounds.Height / 2), window)!.Value;
        var finger = window.TouchBegin(at);
        UiTestHost.Settle(1);
        Assert.That(chart.HoverDay, Is.Not.Null, "a tap shows the day");
        var tapped = chart.HoverDay!.Value;
        window.TouchMove(finger, new Point(at.X + chart.Bounds.Width * 0.4, at.Y + 2));
        UiTestHost.Settle(1);
        Assert.That(chart.HoverDay!.Value, Is.GreaterThan(tapped), "dragging right moves to later days");
        window.TouchEnd(finger, new Point(at.X + chart.Bounds.Width * 0.4, at.Y + 2));
        UiTestHost.Settle(1);
        Assert.That(chart.HoverDay, Is.Null, "lifting the finger hides it");
        finger = window.TouchBegin(at);
        window.TouchMove(finger, new Point(at.X + 2, at.Y + 30));
        UiTestHost.Settle(1);
        Assert.That(chart.HoverDay, Is.Null, "up or down: the page scrolls instead");
        window.TouchEnd(finger, new Point(at.X + 2, at.Y + 30));
        UiTestHost.Settle(1);

        meta.SelectOpponentCommand.Execute(zed);
        Assert.That(meta.HasOpponent, Is.False, "clicking the charted opponent again stops charting it");
        Assert.That(meta.OpponentPoints, Is.Empty);
        meta.SelectOpponentCommand.Execute(zed);
        meta.ClearOpponentCommand.Execute(null);
        Assert.That(zed.IsSelected, Is.False);
        meta.SelectOpponentCommand.Execute(zed);

        // Another role: its own line and matchups, remembered for the champion.
        meta.SelectRoleCommand.Execute(meta.Roles[1]);
        Assert.That(meta.Roles[1].IsSelected, Is.True);
        Assert.That(meta.Roles[0].IsSelected, Is.False);
        Assert.That(meta.WinRateText, Is.EqualTo("47.0%"));
        Assert.That(meta.StrongAgainst, Is.Empty);
        Assert.That(meta.WeakAgainst.Single().Name, Is.EqualTo("Darius"));
        Assert.That(meta.HasOpponent, Is.False, "Zed has no Top matchup with Ahri, so the chart drops him");

        // A role OP.GG publishes no stats for: estimated from its matchups, and says so.
        meta.SelectRoleCommand.Execute(meta.Roles[2]);
        Assert.That(meta.IsEstimatedRole, Is.True);
        Assert.That(meta.WinRateText, Is.EqualTo("≈47.7%"));
        Assert.That(meta.GamesText, Is.EqualTo(2200.ToString("N0") + " games against listed opponents"));
        Assert.That(meta.EstimateNote, Does.StartWith("OP.GG publishes no stats for Ahri in Jungle"));
        Assert.That(meta.WeakAgainst.Select(r => r.Name), Is.EqualTo(new[] { "Graves", "Lee Sin" }).Or.EqualTo(new[] { "Lee Sin", "Graves" }));
        UiTestHost.Settle(3);
        Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "MetaEstimateNote").IsEffectivelyVisible, Is.True);
        meta.SelectRoleCommand.Execute(meta.Roles[1]);
        Assert.That(meta.OpggUrl, Does.EndWith("/build/top"));
        Assert.That(Vm.Preferences.Get<Position?>("meta.role.Ahri", null), Is.EqualTo(Position.Top));
        meta.SelectRoleCommand.Execute(meta.Roles[0]);

        // Pick and ban rates over the days too: no 50% line, and no opponent (a matchup has neither).
        meta.SelectOpponentCommand.Execute(zed);
        Assert.That(meta.Metric, Is.EqualTo(MetaMetric.WinRate));
        meta.SelectMetricCommand.Execute(meta.Metrics[1]);
        Assert.That(meta.Metric, Is.EqualTo(MetaMetric.PickRate));
        Assert.That(meta.Metrics.Single(m => m.IsSelected).Metric, Is.EqualTo(MetaMetric.PickRate));
        Assert.That(meta.MetricTitle, Is.EqualTo("PICK RATE"));
        Assert.That(meta.WinRatePoints, Has.Count.EqualTo(30));
        Assert.That(meta.WinRatePoints[0].Value, Is.EqualTo(0.11 + 29 * 0.0004).Within(1e-9));
        Assert.That(meta.WinRateText, Is.EqualTo("11.0%"));
        Assert.That(meta.ChangeText, Does.StartWith("−1.16 pts since"));
        Assert.That(meta.ChartComparePoints, Is.Empty, "a matchup has no pick rate");
        Assert.That((meta.SelectedOpponentId, meta.HasOpponent), Is.EqualTo(((string?)null, false)), "so the opponent goes");
        Assert.That(double.IsNaN(meta.ChartReference), Is.True, "no 50% line");
        UiTestHost.Settle(5);
        var rateChart = view.GetVisualDescendants().OfType<DayChart>().Single();
        Assert.That((rateChart.ComparePoints?.Count ?? 0, double.IsNaN(rateChart.Reference)), Is.EqualTo((0, true)));
        Capture("51b-champion-meta-pick-rate");
        meta.SelectMetricCommand.Execute(meta.Metrics[2]);
        Assert.That((meta.MetricTitle, meta.WinRateText), Is.EqualTo(("BAN RATE", "4.0%")));
        Assert.That(Vm.Preferences.Get("meta.metric", MetaMetric.WinRate), Is.EqualTo(MetaMetric.BanRate), "remembered");
        // An estimated role has only a win rate.
        meta.SelectRoleCommand.Execute(meta.Roles[2]);
        Assert.That(meta.HasMetricChoice, Is.False);
        Assert.That(meta.WinRateText, Is.EqualTo("≈47.7%"));
        meta.SelectRoleCommand.Execute(meta.Roles[0]);
        Assert.That(meta.WinRateText, Is.EqualTo("4.0%"), "back to the rate chosen");
        // Charting an opponent goes back to win rate.
        meta.SelectOpponentCommand.Execute(meta.StrongAgainst.Single(r => r.Name == "Zed"));
        Assert.That(meta.Metric, Is.EqualTo(MetaMetric.WinRate));
        Assert.That(meta.ChartComparePoints, Has.Count.EqualTo(30));
        meta.ClearOpponentCommand.Execute(null);

        // Ctrl+Tab reaches the Meta tab and wraps around.
        page.SelectedTab = (int)ChampionTab.Abilities;
        Assert.That(page.HandleKey(Key.Tab, KeyModifiers.Control, false), Is.True);
        Assert.That(page.IsMetaTab, Is.True);
        Assert.That(page.HandleKey(Key.Tab, KeyModifiers.Control, false), Is.True);
        Assert.That(page.IsBuildsTab, Is.True);

        // A matchup opens that champion's Meta tab.
        page.SelectedTab = (int)ChampionTab.Meta;
        meta.OpenCounterCommand.Execute(meta.WeakAgainst[0]);
        UiTestHost.Settle(10);
        var annie = (ChampionDetailViewModel)Vm.CurrentPage!;
        Assert.That(annie.Champion.Id, Is.EqualTo("Annie"));
        Assert.That(annie.IsMetaTab, Is.True);
        WaitFor(() => !annie.Meta.IsLoading && annie.Meta.ShowContent);
        Assert.That(annie.Meta.StrongAgainst.Single().Name, Is.EqualTo("Ahri"));
        Assert.That(annie.Meta.HasRoleChoice, Is.False, "one role: no role picker");
        Assert.That(annie.Meta.CoverageText, Is.EqualTo("17% of Annie's games are in roles OP.GG doesn't publish stats for (too few games)."));

        // Re-download wipes the saved stats and loads them again.
        var fake = (FakeMetaStats)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IMetaStatsService>();
        var clears = fake.Clears;
        var calls = fake.Calls;
        UiTestHost.Run(() => annie.Meta.RedownloadCommand.ExecuteAsync(null));
        Assert.That(fake.Clears, Is.EqualTo(clears + 1));
        Assert.That(fake.Calls, Is.EqualTo(calls + 1));
        Assert.That(annie.Meta.ShowContent, Is.True);
        Vm.Toasts.Clear();

        // Settings shows the saved stats' size next to the other caches.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        var settings = (SettingsViewModel)Vm.CurrentPage!;
        WaitFor(() => settings.CacheText.Contains("OP.GG stats"));
        Assert.That(settings.CacheText, Does.Contain("OP.GG stats"));
        Assert.That(settings.ClearMetaCacheCommand, Is.Not.Null);
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(5);
    }

    [AvaloniaTest, Order(52)]
    public void OPGG_numbers_fill_counter_picks_roster_cards_pool_check_and_sorting()
    {
        var window = Window();

        // Counter Picks: no note for Orianna vs Katarina, so OP.GG's 45% makes her risky; Ahri's 48.7% is even; Galio (56%)
        // is suggested from outside the roster.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Counters));
        var counters = Vm.Counters!;
        counters.ClearEnemiesCommand.Execute(null);
        counters.AddEnemyCommand.Execute(counters.Picker.Find("Katarina")!);
        UiTestHost.Settle(3);
        Assert.That(counters.HasMeta, Is.True);
        Assert.That(counters.MetaText, Does.Contain("52%").And.Contain("48%"));
        var orianna = counters.Risky.Single(r => r.Champion.Id == "Orianna");
        Assert.That(orianna.Reasons.Single().FromMeta, Is.True);
        Assert.That(orianna.Reasons.Single().Text, Is.EqualTo("Weak vs Katarina · " + MetaFormat.Percent(0.45)));
        var ahri = counters.Neutral.Single(r => r.Champion.Id == "Ahri");
        Assert.That(ahri.MetaText, Is.EqualTo(MetaFormat.Percent(3104 / 6375.0) + " avg vs these"));
        Assert.That(counters.ResultSummary, Does.EndWith("even or unknown"));
        var galio = counters.Strong.Single(r => r.Champion.Id == "Galio");
        Assert.That(galio.InRoster, Is.False);
        Assert.That(galio.PlacementText, Is.EqualTo("Not in your roster · OP.GG"));
        Assert.That(galio.Candidate.Role, Is.EqualTo(Position.Middle));
        // The options as bars, best first, each with its rate against every enemy (hover or tap a bar).
        Assert.That(counters.ChartBars.Select(b => b.Label), Is.EqualTo(new[] { "Galio", "Ahri", "Orianna" }));
        Assert.That(counters.ChartBars[0].Details, Is.EqualTo(new[] { "vs Katarina: 56.0% (4,000 games)", "Not in your roster" }));
        Assert.That(counters.ChartBars.Select(b => b.Muted), Is.EqualTo(new[] { true, false, false }));
        Assert.That(counters.ChartCaption, Does.StartWith("OP.GG Emerald+ win rate against these enemies"));
        UiTestHost.Settle(5);
        var bars = window.GetVisualDescendants().OfType<WinRateBarChart>().Single(c => c.IsEffectivelyVisible);
        Assert.That(bars.Bounds.Height, Is.GreaterThanOrEqualTo(20 + 3 * 26));
        Assert.That(WinRateBarChart.Spread([0.56, 0.487, 0.45]), Is.EqualTo(0.1).Within(1e-9), "bars reach ±10 points");
        window.MouseMove(bars.TranslatePoint(new Point(bars.Bounds.Width / 2, 20 + 26 + 13), window)!.Value);
        UiTestHost.Settle(2);
        Assert.That(bars.HoverIndex, Is.EqualTo(1), "Ahri's row");
        Capture("52b-counter-picks-chart");
        window.MouseMove(new Point(2, 2));
        UiTestHost.Settle(2);
        Assert.That(bars.HoverIndex, Is.EqualTo(-1));
        Capture("52-counter-picks-opgg");
        counters.ClearEnemiesCommand.Execute(null);

        // Roster cards: the win rate in the group's role; none in groups whose champions have no numbers.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var rosters = Vm.Rosters!;
        Assert.That(rosters.HasMeta, Is.True);
        var middle = rosters.Groups.First(g => g.Name == "Middle");
        var ahriCard = middle.Entries.Single(e => e.ChampionId == "Ahri");
        Assert.That(ahriCard.ShowWinRate, Is.True);
        Assert.That(ahriCard.WinRateText, Is.EqualTo(MetaFormat.Percent(0.514)));
        Assert.That(ahriCard.WinRateTip, Does.Contain("Middle games").And.Contain("Emerald+"));
        Assert.That(rosters.Groups.First(g => g.Name == "Top").Entries.Any(e => e.ShowWinRate), Is.False, "no Top numbers in the test stats");
        UiTestHost.Settle(3);
        Assert.That(window.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "CardWinRate" && b.IsEffectivelyVisible), Is.True);
        rosters.ShowWinRates = false;
        Assert.That(ahriCard.ShowWinRate, Is.False);
        rosters.ShowWinRates = true;

        // Sort a group by win rate: champions without numbers last.
        var before = middle.Entries.Select(e => e.ChampionId).ToList();
        UiTestHost.Run(() => middle.SortByWinRateCommand.ExecuteAsync(null));
        // (Earlier tests may have changed the group; the ones with numbers here are Ahri, Syndra and Orianna.)
        Assert.That(middle.Entries.Take(3).Select(e => e.ChampionId), Is.EqualTo(new[] { "Ahri", "Syndra", "Orianna" }));
        Assert.That(middle.Entries.Skip(3).All(e => e.WinRate is null), Is.True, "champions without numbers last");

        // Pool check: Middle enemies that neither Ahri (Main) nor Orianna (Secondary) beat.
        UiTestHost.Run(() => middle.CheckPoolCommand.ExecuteAsync(null));
        var pool = rosters.PoolCheck!;
        Assert.That(pool, Is.Not.Null);
        Assert.That(pool.Gaps.Select(g => g.EnemyId), Is.EqualTo(new[] { "Ahri", "Katarina", "Ekko", "Fizz", "Kassadin", "Annie" }), "most picked first");
        Assert.That(pool.Covered.Select(c => c.EnemyId), Does.Contain("Zed").And.Contain("Galio").And.Not.Contain("Fizz"));
        Assert.That(pool.Gaps.Single(g => g.EnemyId == "Fizz").BestText, Is.EqualTo("Ahri · your note: weak"), "your note decides over OP.GG");
        Assert.That(pool.Gaps.Single(g => g.EnemyId == "Ahri").Row.Best!.Entry.ChampionId, Is.Not.EqualTo("Ahri"), "your Ahri isn't an answer to Ahri");
        Assert.That(pool.Summary, Is.EqualTo("Your Mains and Secondaries in Middle beat 7 of the 13 champions OP.GG publishes Middle stats for; 6 have no answer. Most picked first."));
        UiTestHost.Settle(3);
        Assert.That(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PoolCheckDialog").IsEffectivelyVisible, Is.True);
        Capture("53-pool-check");
        pool.IncludeAll = true;
        Assert.That(pool.Summary, Does.StartWith("Your champions in Middle"));
        Assert.That(pool.Gaps.Single(g => g.EnemyId == "Ahri").Row.Best!.WinRate, Is.GreaterThanOrEqualTo(1 - 5082 / 9703.0 - 1e-9), "Syndra (Learning, 47.6%) now counts");
        pool.CloseCommand.Execute(null);
        Assert.That(rosters.PoolCheck, Is.Null);

        // Put the group back as it was for the other shots.
        for (var i = 0; i < before.Count; i++)
        {
            var at = middle.Entries.ToList().FindIndex(e => e.ChampionId == before[i]);
            if (at != i) middle.Entries.Move(at, i);
        }
        UiTestHost.Run(() => middle.SaveOrderAsync());

        // Champions library: sort by OP.GG's win rate (each champion's main role when no role is picked).
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Champions));
        var library = (LibraryViewModel)Vm.CurrentPage!;
        library.Browser.ClearFiltersCommand.Execute(null);
        library.Browser.SetSortCommand.Execute(ChampionBrowserViewModel.WinRateSort);
        Assert.That(library.Browser.Tiles[0].Id, Is.EqualTo("Annie"));
        Assert.That(library.Browser.Tiles[0].MetaText, Is.EqualTo(MetaFormat.Percent(0.52) + " · Middle"));
        library.Browser.SetSortCommand.Execute(ChampionBrowserViewModel.BanRateSort);
        Assert.That(library.Browser.Tiles[0].Id, Is.EqualTo("Zed"));
        library.Browser.SetSortCommand.Execute("A–Z");
        Assert.That(library.Browser.Tiles.All(t => !t.HasMetaText), Is.True);

        // Champion stats: OP.GG columns.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Stats));
        var stats = (ChampionStatsViewModel)Vm.CurrentPage!;
        WaitFor(() => stats.Rows.Any(r => r.Champion.Id == "Ahri" && r.Cells.Any(c => c.Text.EndsWith('%'))));
        var win = StatColumn.All.ToList().FindIndex(c => c.Key == "winrate");
        var ban = StatColumn.All.ToList().FindIndex(c => c.Key == "banrate");
        var ahriRow = stats.Rows.Single(r => r.Champion.Id == "Ahri");
        Assert.That(ahriRow.Cells[win].Text, Is.EqualTo(RosterControl.Core.Rules.ChampionMath.Number(51.4, 1) + "%"));
        Assert.That(ahriRow.Cells[win].ToolTipText, Does.Contain("Ahri in Middle"));
        Assert.That(stats.Rows.Single(r => r.Champion.Id == "Darius").Cells[ban].Text, Is.EqualTo("—"));
        Assert.That(stats.ToCsv(), Does.Contain("Win rate % (OP.GG)"));

        // The Meta tab warns when the newest stats are a few days old (the nightly collection stopped).
        Vm.OpenChampion("Ahri", ChampionTab.Meta);
        UiTestHost.Settle(5);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        WaitFor(() => !page.Meta.IsLoading && page.Meta.ShowContent);
        Assert.That(page.Meta.IsStale, Is.False);
        MetaViewModel.Now = () => DateTimeOffset.UtcNow.AddDays(5);
        try
        {
            UiTestHost.Run(() => page.Meta.RefreshCommand.ExecuteAsync(null));
            Assert.That(page.Meta.IsStale, Is.True);
            Assert.That(page.Meta.StaleText, Does.Contain("may have stopped"));
        }
        finally
        {
            MetaViewModel.Now = () => DateTimeOffset.UtcNow;
        }
        UiTestHost.Run(() => page.Meta.RefreshCommand.ExecuteAsync(null));
        Assert.That(page.Meta.IsStale, Is.False);
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(5);
    }

    [AvaloniaTest, Order(53)]
    public void Draft_suggests_your_pick_blind_and_into_your_lane_opponent()
    {
        var window = Window();
        window.KeyPressQwerty(PhysicalKey.Digit9, RawInputModifiers.Control);
        UiTestHost.Settle(10);
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Draft), "Ctrl+9 opens the draft");
        var draft = Vm.Draft!;
        WaitFor(() => draft.HasMeta);
        draft.NewDraftCommand.Execute(null);
        draft.IsBlue = true;
        draft.SeatNumber = 4;
        draft.SelectedGroup = draft.Groups.Single(g => g.Label == "Middle");
        void Add(string id) => draft.AddChampionCommand.Execute(draft.Picker.Find(id)!);

        // Bans: suggestions for your pool; a ban fills the highlighted slot.
        Assert.That(draft.IsBanPhase, Is.True);
        Assert.That(draft.ShowBans, Is.True);
        Add("Zed");
        Assert.That(draft.BlueBans[0].Champion!.Id, Is.EqualTo("Zed"));
        Assert.That(draft.StatusText, Does.StartWith("Bans · 1 of 10"));
        draft.SkipBansCommand.Execute(null);
        Assert.That(draft.CurrentSlot, Is.SameAs(draft.BluePicks[0]));

        // Picks in draft order: B1, R1, R2, B2, B3 (the enemy's roles set by hand here).
        Add("Jinx");
        Assert.That(draft.CurrentSlot, Is.SameAs(draft.RedPicks[0]), "R1 is next");
        Add("LeeSin");
        draft.RedPicks[0].SetRoleCommand.Execute(Position.Jungle);
        Add("Jhin");
        draft.RedPicks[1].SetRoleCommand.Execute(Position.Bottom);
        Add("Garen");
        Add("Draven");
        Assert.That(draft.CurrentSlot, Is.SameAs(draft.RedPicks[2]));
        Assert.That(draft.IsYourTurn, Is.False);

        // Blind: no Middle enemy yet; ranked against everyone who could still play Middle.
        Assert.That(draft.LaneText, Does.StartWith("Blind pick"));
        Assert.That(draft.Options[0].Name, Is.EqualTo("Ahri"));
        Assert.That(draft.Options[0].WinRateLabel, Is.EqualTo("expected"));
        Assert.That(draft.Options[0].Threats.Select(t => t.Text), Does.Contain("Fizz " + MetaFormat.Percent(2344 / 4735.0)), "your weak note against Fizz");
        var orianna = draft.Options.Single(o => o.Name == "Orianna");
        Assert.That(orianna.RiskText, Does.StartWith("Countered by"));
        Assert.That(draft.MixWarning, Does.Contain("all physical"), "Jinx, Garen and Draven");
        Assert.That(draft.Options[0].DamageText, Is.EqualTo("Adds magic damage"));
        Assert.That(draft.Options.Any(o => o.Name == "Zed"), Is.False);

        // R3 Katarina: guessed Middle, so she's your lane opponent; R4, then it's your turn.
        Add("Katarina");
        Assert.That(draft.RedPicks[2].Role, Is.EqualTo(Position.Middle));
        Add("Thresh");
        draft.RedPicks[3].SetRoleCommand.Execute(Position.Support);
        Assert.That(draft.IsYourTurn, Is.True);
        Assert.That(draft.StatusText, Is.EqualTo("Your pick! (B4)"));
        Assert.That(draft.LaneText, Does.StartWith("Lane opponent: Katarina"));
        Assert.That(draft.Options[^1].Name, Is.EqualTo("Orianna"), "45% into Katarina is weak");
        Assert.That(draft.Options[^1].WinRateLabel, Is.EqualTo("vs Katarina"));
        var galio = draft.Outside.Single(o => o.Name == "Galio");
        Assert.That(galio.DeltaText, Does.StartWith("Good here, unlike"));
        UiTestHost.Settle(3);
        Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "DraftStatus").Text, Is.EqualTo("Your pick! (B4)"));
        Capture("54-draft");

        // Lock in the top suggestion: it fills your slot and the draft moves on.
        var top = draft.Options[0];
        draft.LockInCommand.Execute(top);
        Assert.That(draft.BluePicks[3].Champion!.Id, Is.EqualTo(top.Champion.Id));
        Assert.That(draft.YourPickText, Is.EqualTo("Your pick: " + top.Name));
        Assert.That(draft.CurrentSlot, Is.SameAs(draft.BluePicks[4]));
        Assert.That(draft.Options.Single(o => o.IsLockedIn).Name, Is.EqualTo(top.Name));

        // Adding a champion already in the draft is refused.
        Add("Jinx");
        Assert.That(draft.BluePicks[4].HasChampion, Is.False);
        draft.NewDraftCommand.Execute(null);
        Assert.That(draft.Slots.Any(s => s.HasChampion), Is.False);
    }

    private static FakeLeagueClient League => (FakeLeagueClient)UiTestHost.Services.GetRequiredService<RosterControl.UI.Services.ILeagueClient>();

    /// <summary>A champ select from the League client: champion ids are turned into the client's numeric keys.</summary>
    private static ChampSelectState ChampSelect(int session, DraftSide side, (string? Locked, string? Hover, Position Role)[] allies, int yourSlot,
        string?[] enemies, string?[] allyBans, string?[] enemyBans, ChampSelectTurn? turn)
    {
        int Key(string? id) => id is null ? 0 : Vm.Game.Champion(id)!.Key;
        return new ChampSelectState(session, side,
            allies.Select((a, i) => new ChampSelectAlly(i, Key(a.Locked), Key(a.Hover), a.Role, i == yourSlot)).ToList(),
            enemies.Select(Key).ToList(), allyBans.Select(Key).ToList(), enemyBans.Select(Key).ToList(), turn, false);
    }

    [AvaloniaTest, Order(53)]
    public void Draft_follows_the_League_client()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Draft));
        var draft = Vm.Draft!;
        WaitFor(() => draft.HasMeta);
        draft.NewDraftCommand.Execute(null);
        string?[] noBans = [null, null, null, null, null];

        // On the Draft page a new champ select asks first; Not now leaves the page alone.
        League.Set(ChampSelect(1, DraftSide.Blue, [("Jinx", null, Position.Bottom), (null, "LeeSin", Position.Jungle), (null, null, Position.Top), (null, null, Position.Middle), (null, null, Position.Support)],
            3, ["Katarina", null, null, null, null], ["Zed", null, null, null, null], ["Yasuo", null, null, null, null], new ChampSelectTurn(ChampSelectTurnKind.Pick, DraftSide.Red, 1)));
        WaitFor(() => Vm.Dialog is not null);
        Assert.That(Vm.Dialog!.Title, Is.EqualTo("Draft detected"));
        Assert.That(Vm.Dialog.CancelText, Is.EqualTo("Not now"));
        Vm.Dialog.CancelCommand.Execute(null);
        UiTestHost.Settle(3);
        Assert.That(draft.IsTracking, Is.False);
        Assert.That(draft.Slots.Any(s => s.HasChampion), Is.False);

        // The next champ select: Track it fills the board in. You're B4 in Middle (the client's role picks your group).
        League.Set(null);
        League.Set(ChampSelect(2, DraftSide.Blue, [("Jinx", null, Position.Bottom), (null, "LeeSin", Position.Jungle), (null, null, Position.Top), (null, null, Position.Middle), (null, null, Position.Support)],
            3, ["Katarina", null, null, null, null], ["Zed", null, null, null, null], ["Yasuo", null, null, null, null], new ChampSelectTurn(ChampSelectTurnKind.Pick, DraftSide.Red, 1)));
        WaitFor(() => Vm.Dialog is not null);
        Vm.Dialog!.ConfirmCommand.Execute(null);
        WaitFor(() => draft.IsTracking);
        Assert.That(draft.ClientText, Does.StartWith("Following the champ select"));
        Assert.That(draft.Seat, Is.EqualTo(3));
        Assert.That(draft.Role, Is.EqualTo(Position.Middle));
        Assert.That(draft.SelectedGroup!.Label, Is.EqualTo("Middle"));
        Assert.That(draft.BlueBans[0].Champion!.Id, Is.EqualTo("Zed"));
        Assert.That(draft.RedBans[0].Champion!.Id, Is.EqualTo("Yasuo"));
        Assert.That(draft.BluePicks[0].Champion!.Id, Is.EqualTo("Jinx"));
        Assert.That(draft.BluePicks[1].IsHovering, Is.True, "a teammate's hover shows faded");
        Assert.That(draft.BluePicks[1].Hover!.Id, Is.EqualTo("LeeSin"));
        Assert.That(draft.BluePicks[1].ShowClientRole, Is.True);
        Assert.That(draft.BluePicks[1].CanClear, Is.False);
        Assert.That(draft.RedPicks[0].Champion!.Id, Is.EqualTo("Katarina"));
        Assert.That(draft.CurrentSlot, Is.SameAs(draft.RedPicks[1]));
        Assert.That(draft.StatusText, Is.EqualTo("Next: enemy pick R2"));
        Assert.That(draft.OptionsHeader, Is.EqualTo("YOUR BEST PICKS"));
        Assert.That(draft.Options.Select(o => o.Name), Does.Contain("Ahri"), "your Middle group");
        Assert.That(draft.Options.All(o => o.InPool), Is.True);

        // Read only: champions can't be put in by hand while following the client.
        draft.AddChampionCommand.Execute(draft.Picker.Find("Garen")!);
        Assert.That(draft.Slots.Any(s => s.Champion?.Id == "Garen"), Is.False);

        // A teammate: picks for their role from every champion, not your pool.
        draft.BluePicks[2].SelectCommand.Execute(null);
        Assert.That(draft.FocusedSlot, Is.SameAs(draft.BluePicks[2]));
        Assert.That(draft.BluePicks[2].IsFocused, Is.True);
        Assert.That(draft.OptionsHeader, Is.EqualTo("BEST PICKS FOR B3"));
        Assert.That(draft.HasOptions, Is.True);
        Assert.That(draft.Options, Has.Count.LessThanOrEqualTo(DraftViewModel.EveryoneCount));
        Assert.That(draft.Options.All(o => !o.InPool && !o.HasPriority), Is.True);
        Assert.That(draft.Options.Any(o => o.Name is "Jinx" or "LeeSin" or "Zed" or "Yasuo" or "Katarina"), Is.False, "picked, hovered and banned champions are out");
        draft.FocusYouCommand.Execute(null);
        Assert.That(draft.OptionsHeader, Is.EqualTo("YOUR BEST PICKS"));

        // Swaps: a role swap moves you to Top (and your Top group); a pick order swap moves you to B2.
        League.Set(ChampSelect(2, DraftSide.Blue, [("Jinx", null, Position.Bottom), (null, null, Position.Top), ("LeeSin", null, Position.Jungle), (null, null, Position.Middle), (null, null, Position.Support)],
            1, ["Katarina", "Thresh", null, null, null], ["Zed", null, null, null, null], ["Yasuo", null, null, null, null], new ChampSelectTurn(ChampSelectTurnKind.Pick, DraftSide.Blue, 1)));
        UiTestHost.Settle(3);
        Assert.That(draft.Seat, Is.EqualTo(1));
        Assert.That(draft.BluePicks[1].IsYou, Is.True);
        Assert.That(draft.Role, Is.EqualTo(Position.Top));
        Assert.That(draft.SelectedGroup!.Label, Is.EqualTo("Top"));
        Assert.That(draft.IsYourTurn, Is.True);
        Assert.That(draft.BluePicks[2].Champion!.Id, Is.EqualTo("LeeSin"));

        // B4 is now the Middle player: picks for them from every champion, into Katarina.
        draft.BluePicks[3].SelectCommand.Execute(null);
        Assert.That(draft.OptionsHeader, Is.EqualTo("BEST PICKS FOR B4"));
        Assert.That(draft.Options, Has.Count.EqualTo(DraftViewModel.EveryoneCount));
        Assert.That(draft.LaneText, Does.StartWith("Lane opponent: Katarina"));
        UiTestHost.Settle(3);
        Capture("54-draft-league-client");
        draft.FocusYouCommand.Execute(null);

        // The champ select ends: the draft stays, and you can edit it again.
        League.Set(null);
        UiTestHost.Settle(3);
        Assert.That(draft.IsTracking, Is.False);
        Assert.That(draft.ClientText, Does.StartWith("The champ select ended"));
        Assert.That(draft.BluePicks[0].Champion!.Id, Is.EqualTo("Jinx"));
        Assert.That(draft.BluePicks[0].CanClear, Is.True);

        // Off the Draft page: a toast offers to open it.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        League.Set(ChampSelect(3, DraftSide.Red, [(null, null, Position.Top), (null, null, Position.Jungle), (null, null, Position.Middle), (null, null, Position.Bottom), (null, null, Position.Support)],
            0, [null, null, null, null, null], noBans, noBans, new ChampSelectTurn(ChampSelectTurnKind.Ban, DraftSide.Red, 0)));
        UiTestHost.Settle(3);
        var toast = Vm.Toasts.Last();
        Assert.That(toast.Message, Is.EqualTo("Champ select started in the League client."));
        Assert.That(toast.ActionText, Is.EqualTo("Open Draft"));
        Assert.That(Vm.Dialog, Is.Null);
        UiTestHost.Run(async () => { await toast.Action!(); return true; });
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Draft));
        Assert.That(Vm.Dialog, Is.Null, "the toast was the question");
        Assert.That(draft.IsTracking, Is.True);
        Assert.That(draft.Side, Is.EqualTo(DraftSide.Red));
        Assert.That(draft.CurrentSlot, Is.SameAs(draft.RedBans[0]));

        // Stop following: the board can be edited again and the same champ select isn't offered again.
        draft.StopTrackingCommand.Execute(null);
        Assert.That(draft.IsTracking, Is.False);
        League.Set(ChampSelect(3, DraftSide.Red, [(null, null, Position.Top), (null, null, Position.Jungle), (null, null, Position.Middle), (null, null, Position.Bottom), (null, null, Position.Support)],
            0, [null, null, null, null, null], ["Zed", null, null, null, null], noBans, new ChampSelectTurn(ChampSelectTurnKind.Ban, DraftSide.Red, 1)));
        UiTestHost.Settle(3);
        Assert.That(draft.IsTracking, Is.False);
        Assert.That(Vm.Dialog, Is.Null);
        League.Set(null);

        // The setting starts and stops watching the client: every item on by default.
        Vm.LeagueClientEnabled = true;
        Assert.That(League.Features, Is.EqualTo(LeagueClientFeatures.All));
        // Item by item: Draft sync off stops following the champ select at once; the other items keep reading.
        League.Set(ChampSelect(4, DraftSide.Red, [(null, null, Position.Top), (null, null, Position.Jungle), (null, null, Position.Middle), (null, null, Position.Bottom), (null, null, Position.Support)],
            0, [null, null, null, null, null], noBans, noBans, new ChampSelectTurn(ChampSelectTurnKind.Ban, DraftSide.Red, 0)));
        UiTestHost.Settle(3);
        Assert.That(Vm.Dialog!.Title, Is.EqualTo("Draft detected"));
        Vm.Dialog!.ConfirmCommand.Execute(null);
        UiTestHost.Settle(3);
        Assert.That(draft.IsTracking, Is.True, "a new champ select, followed");
        Vm.LeagueClientDraft = false;
        Assert.That(League.Features, Is.EqualTo(LeagueClientFeatures.AfterGame | LeagueClientFeatures.InGame));
        Assert.That(draft.IsTracking, Is.False);
        League.Set(null);
        // Every item off with the main switch on: the client isn't read at all, and Settings says so.
        Assert.That(Vm.LeagueClientReadsNothing, Is.False);
        Vm.LeagueClientAfterGame = false;
        Vm.LeagueClientInGame = false;
        Assert.That(League.Features, Is.EqualTo(LeagueClientFeatures.None));
        Assert.That(League.Enabled, Is.False);
        Assert.That(Vm.LeagueClientReadsNothing, Is.True);
        Vm.LeagueClientDraft = true;
        Vm.LeagueClientAfterGame = true;
        Vm.LeagueClientInGame = true;
        Assert.That(League.Features, Is.EqualTo(LeagueClientFeatures.All));

        // Settings: the main switch and its items (the card shows on Windows only; shown here for the picture).
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        UiTestHost.Settle(3);
        var card = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "LeagueClientCard");
        card.IsVisible = true;
        Vm.LeagueClientDraft = false;
        UiTestHost.Settle(3);
        card.BringIntoView();
        UiTestHost.Settle(3);
        Capture("54-settings-league-client-items");
        Vm.LeagueClientDraft = true;
        card.IsVisible = false;
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Draft));
        Vm.LeagueClientEnabled = false;
        Assert.That(League.Enabled, Is.False);
        draft.NewDraftCommand.Execute(null);
        Assert.That(draft.ClientText, Is.Empty);
    }

    private static FakeNextPatch NextPatch => (FakeNextPatch)UiTestHost.Services.GetRequiredService<INextPatchService>();

    /// <summary>
    /// The Next patch page: the test server's changes A–Z by kind, numbers with their history across test builds, text
    /// with the changed words marked, your builds that use something changed, filters, and the navigation dot.
    /// </summary>
    [AvaloniaTest, Order(31)]
    public void Next_patch_shows_the_test_servers_changes()
    {
        var window = Window();
        var prefs = UiTestHost.Services.GetRequiredService<PreferencesStore>();
        var changedAt = DateTimeOffset.UtcNow.AddHours(-2);
        prefs.Set(MainWindowViewModel.NextPatchSeenKey, "");
        NextPatch.Preview = FakeNextPatch.Sample(Game, changedAt);
        try
        {
            // A new test build: the dot shows on the sidebar item until the page is opened.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            UiTestHost.Run(async () => { await Vm.RefreshNextPatchAsync(); return true; });
            Assert.That(Vm.HasUnseenNextPatch, Is.True);
            var nav = window.GetVisualDescendants().OfType<RadioButton>().Single(r => r.Name == "NextPatchNav");
            Assert.That(nav.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single().IsEffectivelyVisible, Is.True);
            Capture("91a-next-patch-nav-dot");

            UiTestHost.Run(() => Vm.NavigateAsync(Section.NextPatch));
            UiTestHost.Settle(30);
            var page = (NextPatchViewModel)Vm.CurrentPage!;
            Assert.That(Vm.HasUnseenNextPatch, Is.False, "opening the page clears the dot");
            Assert.That(prefs.Get(MainWindowViewModel.NextPatchSeenKey, ""), Is.Not.Empty);
            Assert.That(page.Heading, Is.EqualTo($"NEXT PATCH · {NextPatch.Preview.Patch}"));
            Assert.That(page.Champions.Select(c => c.Name), Is.EqualTo(new[] { "Ahri", "Aurelia", "Garen" }));
            Assert.That(page.Items.Select(i => i.StatusText), Is.EqualTo(new[] { "Adjusted", "New", "Removed" }));
            Assert.That((page.Runes.Count, page.Spells.Count), Is.EqualTo((1, 1)));

            var ahri = page.Champions[0];
            Assert.That((ahri.IsNerf, ahri.StatusText, ahri.IsLatest), Is.EqualTo((true, "Nerfed", true)));
            Assert.That(ahri.Lines.Select(l => $"{l.SlotText} · {l.Label}: {l.ChangeText}"), Is.EqualTo(new[]
            {
                "Stats · Health: 590 → 570",
                "Q · Total damage: 40/65/90/115/140 (+45% AP) → 35/60/85/110/135 (+45% AP)",
                "E · Cooldown: 12",
            }));
            Assert.That(ahri.Lines[0].HistoryText, Does.StartWith("Changed on ").And.EndWith(" · was 580"));
            Assert.That(ahri.Lines[1].HistoryText, Does.StartWith("Added on "));
            Assert.That((ahri.Lines[2].IsReverted, ahri.Lines[2].HistoryText), Is.EqualTo((true, $"Back to live on {NextPatchViewModel.Date(changedAt)} (the test server had 13)")));
            Assert.That(page.Champions[1].StatusText, Is.EqualTo("New champion"));

            var luden = page.Items[0];
            Assert.That(luden.Lines.Select(l => $"{l.Label}: {l.ChangeText}"), Is.EqualTo(new[] { "Ability Power: 90 → 100", "Gold: 2,750 → 2,850" }));
            Assert.That(luden.TextParts.Where(p => p.Kind == WordChange.Removed).Select(p => p.Text), Is.EqualTo(new[] { "100", "enemy" }));
            Assert.That(luden.TextParts.Where(p => p.Kind == WordChange.Added).Select(p => p.Text), Is.EqualTo(new[] { "120", "two enemies" }));
            Assert.That(page.Items[1].Lines.Select(l => $"{l.Label}: {l.ChangeText}"), Is.EqualTo(new[] { "Ability Power: 60", "Gold: 2,600" }));
            Assert.That(page.Spells[0].Lines.Single().ChangeText, Is.EqualTo("300 → 280"));

            // Both seeded Ahri builds use Luden's, Zhonya's (removed), Electrocute and Flash (other tests add builds too).
            var ahriBuilds = page.Builds.Where(b => b.Build.ChampionId == "Ahri").ToList();
            Assert.That(ahriBuilds.Select(b => b.BuildName), Is.SupersetOf(new[] { "Standard", "vs Assassins" }));
            Assert.That(ahriBuilds[0].Changes.Select(c => c.Name), Is.SupersetOf(new[] { "Luden's Echo", "Zhonya's Hourglass" }));
            Assert.That(ahriBuilds[0].Changes.Single(c => c.Name == "Zhonya's Hourglass").StatusText, Is.EqualTo("removed"));
            Capture("91-next-patch");

            // Filters: kinds, buffs or nerfs, the newest test build, search.
            page.ShowItems = true;
            Assert.That((page.Champions.Count, page.Items.Count, page.Runes.Count), Is.EqualTo((0, 3, 0)));
            page.ShowItems = false;
            page.OnlyBuffs = true;
            Assert.That(page.Champions.Select(c => c.Name), Is.EqualTo(new[] { "Garen" }));
            Assert.That(page.Spells, Has.Count.EqualTo(1));
            page.OnlyNerfs = true;
            Assert.That(page.OnlyBuffs, Is.False, "one or the other");
            Assert.That(page.Champions.Select(c => c.Name), Is.EqualTo(new[] { "Ahri" }));
            page.ClearFiltersCommand.Execute(null);
            page.OnlyLatest = true;
            Assert.That(page.Champions.Select(c => c.Name).Concat(page.Spells.Select(s => s.Id)), Is.EqualTo(new[] { "Ahri", "SummonerFlash" }));
            page.ClearFiltersCommand.Execute(null);
            page.Search = "gar";
            Assert.That(page.Champions.Select(c => c.Name), Is.EqualTo(new[] { "Garen" }));
            Assert.That(page.NothingMatches, Is.False);
            page.Search = "zzz";
            Assert.That(page.NothingMatches, Is.True);
            page.ClearFiltersCommand.Execute(null);

            // Seen: the same preview doesn't bring the dot back; a later change does.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            UiTestHost.Run(async () => { await Vm.RefreshNextPatchAsync(); return true; });
            Assert.That(Vm.HasUnseenNextPatch, Is.False);
            NextPatch.Preview = NextPatch.Preview with { ChangedAt = changedAt.AddHours(1) };
            UiTestHost.Run(async () => { await Vm.RefreshNextPatchAsync(); return true; });
            Assert.That(Vm.HasUnseenNextPatch, Is.True);

            // Phones: the More tab and its row carry the dot.
            var phone = Window(402, 874);
            UiTestHost.Settle(10);
            var moreTab = phone.GetVisualDescendants().OfType<RadioButton>().Single(r => r.Name == "MoreTab");
            Assert.That(moreTab.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single().IsEffectivelyVisible, Is.True);
            UiTestHost.Run(() => Vm.NavigateAsync(Section.NextPatch));
            UiTestHost.Settle(30);
            Capture("91b-next-patch-phone");
        }
        finally
        {
            NextPatch.Preview = null;
            UiTestHost.Run(async () => { await Vm.RefreshNextPatchAsync(); return true; });
            Window();
        }
    }

    // ── Phones, the iPhone Duo and iPads ────────────────────────────────────────────────────────────

    /// <summary>
    /// Screen sizes in points (iOS) or interface units: name, width, height, whether it's an iPhone, and the layout and
    /// navigation capsules expected. Touchscreens follow Apple's size classes (tab bar when compact, sidebar or top tabs
    /// when regular), except that iPhones keep phone navigation; only the Windows window gets the icon rail.
    /// </summary>
    private static readonly (string Name, int Width, int Height, bool Phone, ShellLayout Layout, NavCapsules Capsules)[] Devices =
    [
        ("iphone", 402, 874, true, ShellLayout.Compact, NavCapsules.None),
        ("iphone-landscape", 874, 402, true, ShellLayout.Compact, NavCapsules.None),
        ("duo-folded", 466, 678, true, ShellLayout.Compact, NavCapsules.Right),
        ("duo-open", 669, 951, true, ShellLayout.Floating, NavCapsules.Bottom),
        ("duo-open-landscape", 951, 669, true, ShellLayout.Floating, NavCapsules.Right),
        ("ipad-mini", 744, 1133, false, ShellLayout.Tabs, NavCapsules.None),
        ("windows-narrow", 1000, 820, false, ShellLayout.Medium, NavCapsules.None),
        ("ipad-pro-landscape", 1376, 1032, false, ShellLayout.Expanded, NavCapsules.None),
        // Android (dp), by Material's window size classes: a phone, a Galaxy Z Fold's cover screen and inner screen
        // (a Pixel Fold's is about the same), and a tablet.
        ("android-phone", 412, 915, true, ShellLayout.Compact, NavCapsules.None),
        ("android-phone-landscape", 915, 412, true, ShellLayout.Medium, NavCapsules.None),
        ("android-fold-cover", 344, 882, true, ShellLayout.Compact, NavCapsules.None),
        ("android-fold-open", 673, 841, false, ShellLayout.Medium, NavCapsules.None),
        ("android-fold-open-landscape", 841, 673, false, ShellLayout.Expanded, NavCapsules.None),
        ("android-tablet", 800, 1280, false, ShellLayout.Medium, NavCapsules.None),
        ("android-tablet-landscape", 1280, 800, false, ShellLayout.Expanded, NavCapsules.None),
    ];

    /// <summary>
    /// Every page at phone, folded and unfolded Duo, iPad and narrow-window sizes (artifacts/screenshots/devices), shown
    /// the way the iOS app shows it: the shared view without a desktop window's caption buttons.
    /// </summary>
    // One test per device, so they can run side by side (tools/ui-tests.mjs).
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_iphone() => EveryPageAdaptsTo("iphone");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_iphone_landscape() => EveryPageAdaptsTo("iphone-landscape");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_duo_folded() => EveryPageAdaptsTo("duo-folded");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_duo_open() => EveryPageAdaptsTo("duo-open");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_duo_open_landscape() => EveryPageAdaptsTo("duo-open-landscape");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_ipad_mini() => EveryPageAdaptsTo("ipad-mini");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_windows_narrow() => EveryPageAdaptsTo("windows-narrow");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_ipad_pro_landscape() => EveryPageAdaptsTo("ipad-pro-landscape");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_android_phone() => EveryPageAdaptsTo("android-phone");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_android_phone_landscape() => EveryPageAdaptsTo("android-phone-landscape");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_android_fold_cover() => EveryPageAdaptsTo("android-fold-cover");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_android_fold_open() => EveryPageAdaptsTo("android-fold-open");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_android_fold_open_landscape() => EveryPageAdaptsTo("android-fold-open-landscape");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_android_tablet() => EveryPageAdaptsTo("android-tablet");
    [AvaloniaTest, Order(54)] public void Every_page_adapts_to_android_tablet_landscape() => EveryPageAdaptsTo("android-tablet-landscape");

    [Test]
    public void Every_device_has_its_layout_test() =>
        Assert.That(Devices.Select(d => "Every_page_adapts_to_" + d.Name.Replace('-', '_')),
            Is.SubsetOf(typeof(AppScreenTests).GetMethods().Select(m => m.Name)));

    /// <summary>
    /// Small screens scroll whole pages (PageScroll): halfway down, the sticky rows (search, tabs, column headers) must
    /// still be on screen, held at the top. Saved as "-scrolled".
    /// </summary>
    private static void CaptureScrolled(Window window, string device, string name)
    {
        if (Sheet.DismissTop()) return; // a sheet's capture, not the page's
        var scroll = window.GetVisualDescendants().OfType<PageScroll>().FirstOrDefault(p => p.IsEffectivelyVisible);
        if (scroll is null || scroll.Extent.Height < scroll.Viewport.Height + 120) return;
        scroll.Offset = new Vector(0, (scroll.Extent.Height - scroll.Viewport.Height) / 2);
        UiTestHost.Settle(3);
        WaitForImages(12);
        foreach (var sticky in scroll.GetVisualDescendants().OfType<Control>().Where(c => PageScroll.GetSticky(c) && c.IsEffectivelyVisible))
        {
            // Never scrolled off the top: where it would be, it's held there (stuck) instead.
            var top = sticky.TranslatePoint(default, scroll)!.Value.Y;
            Assert.That(top, Is.InRange(-1, scroll.Viewport.Height / 2), $"{device} {name}: {sticky.Name} stays on screen while scrolled");
            if (sticky.Classes.Contains("stuck")) Assert.That(top, Is.LessThan(sticky.Bounds.Height * 3), $"{device} {name}: {sticky.Name} held at the top");
        }
        window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", $"{device}-{name}-scrolled.png"));
        scroll.Offset = default;
        UiTestHost.Settle(2);
    }

    private static void EveryPageAdaptsTo(string deviceName)
    {
        Window();
        CloseWindow(_window);
        _window = null;
        var dir = Path.Combine(UiTestHost.ScreenshotDirectory, "devices");
        Directory.CreateDirectory(dir);
        // Narrow pages' switches and sheets (Add champions, What to roll…) live in the views. A sheet only opens where it
        // is one (inline on wide pages, where it's always shown).
        void Check(Window window, string name)
        {
            var controls = window.GetLogicalDescendants().OfType<Control>().Where(c => c.Name == name && c.IsEffectivelyVisible).ToList();
            controls.OfType<RadioButton>().ToList().ForEach(r => r.IsChecked = true);
            controls.OfType<Sheet>().ToList().ForEach(s => s.IsOpen = true);
        }
        void CloseSheets() { while (Sheet.DismissTop()) { } }
        var pages = new (string Name, Action<Window> Open)[]
        {
            ("rosters", _ => UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters))),
            ("rosters-pool", _ => Vm.Rosters!.ShowPool = true),
            ("champions", _ =>
            {
                Vm.Rosters!.ShowPool = false;
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Champions));
            }),
            ("champions-filters", w => Check(w, "FiltersSheet")),
            ("champion", _ => Vm.OpenChampion("Ahri", ChampionTab.Builds)),
            ("champion-items", _ => ((ChampionDetailViewModel)Vm.CurrentPage!).SelectedBuild!.IsItemsTab = true),
            ("champion-spells", _ => ((ChampionDetailViewModel)Vm.CurrentPage!).SelectedBuild!.IsSpellsTab = true),
            ("champion-matchups", _ =>
            {
                var page = (ChampionDetailViewModel)Vm.CurrentPage!;
                page.SelectedBuild!.IsRunesTab = true;
                page.IsMatchupsTab = true;
            }),
            ("champion-notes", _ => ((ChampionDetailViewModel)Vm.CurrentPage!).IsNotesTab = true),
            ("champion-abilities", _ => ((ChampionDetailViewModel)Vm.CurrentPage!).IsAbilitiesTab = true),
            ("champion-meta", _ => ((ChampionDetailViewModel)Vm.CurrentPage!).IsMetaTab = true),
            ("quick-look", _ => Vm.OpenQuickLook("Ahri")),
            ("compare", _ =>
            {
                ((ChampionDetailViewModel)Vm.CurrentPage!).IsBuildsTab = true;
                Vm.OpenCompare("Ahri", "Syndra");
            }),
            ("patch-review", _ =>
            {
                // With a patch's champion changes (yours first, a flagged drop) as well as the builds.
                ShowPatchChanges(true);
                Vm.OpenPatchReview();
            }),
            ("next-patch", _ =>
            {
                NextPatch.Preview ??= FakeNextPatch.Sample(Game, DateTimeOffset.UtcNow.AddHours(-2));
                UiTestHost.Run(() => Vm.NavigateAsync(Section.NextPatch));
            }),
            ("items", _ =>
            {
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Items));
                Vm.Items!.ClearSelectionCommand.Execute(null);
            }),
            ("items-filters", w => Check(w, "FiltersSheet")),
            ("items-detail", _ => Vm.Items!.SelectFirstCommand.Execute(null)),
            ("items-table", _ =>
            {
                // Phones keep the tiles, each showing the stat sorted by.
                Vm.Items!.ClearSelectionCommand.Execute(null);
                Vm.Items.IsTableView = true;
                Vm.Items.SelectedSortOption = Vm.Items.SortOptions.Single(o => o.Key == "Ability Power");
            }),
            ("runes", _ =>
            {
                Vm.Items!.IsTableView = false;
                Vm.Items.SelectedSortOption = Vm.Items.SortOptions[0];
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Runes));
                Vm.Runes!.ClearSelectionCommand.Execute(null);
            }),
            ("runes-detail", _ => Vm.Runes!.SelectFirstCommand.Execute(null)),
            ("stats", _ =>
            {
                Vm.Items!.ClearSelectionCommand.Execute(null);
                Vm.Runes!.ClearSelectionCommand.Execute(null);
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Stats));
            }),
            ("stats-detail", _ => Vm.Stats!.ShowDetailCommand.Execute(Vm.Stats.Rows[0])),
            ("random", _ =>
            {
                Vm.Stats!.Detail = null;
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Random));
            }),
            ("random-result", _ =>
            {
                var pick = Vm.RandomPick!;
                pick.SpeedScale = 0.05;
                pick.UseSingleCommand.Execute(null);
                pick.UseAllChampionsCommand.Execute(null);
                pick.Random = new Random(3);
                UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
            }),
            ("random-options", w => Check(w, "OptionsSheet")),
            ("counters", _ => UiTestHost.Run(() => Vm.NavigateAsync(Section.Counters))),
            ("counters-picker", w => Check(w, "PickerSheet")),
            ("matchup", _ => UiTestHost.Run(() => Vm.OpenMatchupAsync("Ahri", "Zed"))),
            ("counter-plan", _ =>
            {
                UiTestHost.Run(() => Vm.Repository.AddCounterAnswerAsync(Position.Middle, "Katarina", "Galio", "Taunt her ult"));
                UiTestHost.Run(() => Vm.Repository.AddCounterAnswerAsync(Position.Middle, "Katarina", "Annie"));
                Vm.CounterPlan!.PlannedOnly = false;
                UiTestHost.Run(() => Vm.OpenCounterPlanAsync(Position.Middle, "Katarina"));
            }),
            ("draft", _ => UiTestHost.Run(() => Vm.NavigateAsync(Section.Draft))),
            ("draft-picker", w => Check(w, "PickerSheet")),
            ("gallery", _ =>
            {
                // This week's picks for your rosters at the top (two of the sample builds).
                var gallery = (FakeBuildGallery)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IBuildGallery>();
                Vm.Preferences.Set(GalleryPicksState.Key, new GalleryPicksState { Week = GalleryPicks.WeekOf(DateTime.Now), Builds = [.. gallery.Builds.Where(b => b.Name != "First Strike poke").Take(2)] });
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Gallery));
                Vm.GalleryPage?.RefreshPicks();
            }),
            ("tier-lists", _ =>
            {
                UiTestHost.Run(() => Vm.NavigateAsync(Section.TierLists));
                var tiers = Vm.TierLists!;
                if (!tiers.HasList) UiTestHost.Run(() => tiers.NewListCommand.ExecuteAsync("Middle"));
                foreach (var (id, row) in new[] { ("Ahri", 0), ("Syndra", 0), ("Orianna", 1), ("Viktor", 1), ("Lux", 2), ("Zed", 3) })
                    if (tiers.RowOf(id) is null) tiers.Place(Vm.Game.Champion(id)!, tiers.Tiers[row]);
            }),
            ("tier-lists-pool", _ => Vm.TierLists!.ShowPool = true),
            ("champion-tiers", _ =>
            {
                Vm.TierLists!.ShowPool = false;
                Vm.OpenChampion("Ahri", ChampionTab.Builds);
            }),
            ("settings", _ => UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings))),
            ("settings-sync", w => w.GetLogicalDescendants().OfType<Control>().First(c => c.Name == "SyncCard").BringIntoView()),
        };
        Vm.Toasts.Clear();
        foreach (var device in Devices.Where(d => d.Name == deviceName))
        {
            DeviceInfo.IsTouch = device.Name != "windows-narrow"; // touch wording, read when the views are created
            var android = device.Name.StartsWith("android-", StringComparison.Ordinal);
            DeviceInfo.IsAndroid = android;
            DeviceInfo.IsPhone = device.Phone && !android; // iOS's flag (Android goes by window size alone)
            var view = new MainView { DataContext = Vm };
            var window = new Window { Content = view, Width = device.Width, Height = device.Height };
            window.Show();
            try
            {
                UiTestHost.Settle(5);
                Assert.That(Vm.Layout, Is.EqualTo(device.Layout), device.Name);
                // The Duo's navigation floats in capsules (right side folded or in landscape, bottom unfolded in portrait),
                // with back and search in their own capsule instead of the title bar.
                var capsules = device.Capsules != NavCapsules.None;
                Assert.That(Vm.Capsules, Is.EqualTo(device.Capsules), device.Name + ": capsules");
                Assert.That(view.FindControl<Border>("BottomBar")!.IsVisible, Is.EqualTo(device.Layout == ShellLayout.Compact && !capsules), device.Name + ": tab bar on phones only");
                Assert.That(view.FindControl<DockPanel>("CapsuleNav")!.IsVisible, Is.EqualTo(capsules), device.Name + ": capsules on the Duo only");
                Assert.That(view.FindControl<Button>("CapsuleSearchButton")!.IsEffectivelyVisible, Is.EqualTo(capsules), device.Name + ": search in the capsule");
                Assert.That(view.FindControl<Button>("CompactSearchButton")!.IsVisible, Is.EqualTo(!capsules && !Vm.ShowTitleDetails), device.Name + ": search in the title bar");
                Assert.That(view.FindControl<Border>("TopTabs")!.IsVisible, Is.EqualTo(device.Layout == ShellLayout.Tabs), device.Name + ": top tabs on portrait iPads");
                Assert.That(Vm.ShowSidebar, Is.EqualTo(device.Layout is ShellLayout.Medium or ShellLayout.Expanded), device.Name + ": sidebar");
                // Android's rail (Material) shows each page's name under its icon.
                Assert.That(Vm.IsRail, Is.EqualTo(android && device.Layout == ShellLayout.Medium), device.Name + ": Android's rail");
                Assert.That(Vm.ShowSidebarLabels, Is.EqualTo(device.Layout == ShellLayout.Expanded || Vm.IsRail), device.Name + ": sidebar labels");
                if (capsules)
                {
                    // The capsules sit beside the pages, not over them.
                    var nav = view.FindControl<DockPanel>("CapsuleNav")!.Bounds;
                    var pagesHost = view.FindControl<Control>("Pages")!;
                    var pageBox = new Rect(pagesHost.TranslatePoint(default, view)!.Value, pagesHost.Bounds.Size);
                    Assert.That(pageBox.Intersects(nav), Is.False, device.Name + ": capsules clear of the page");
                    if (device.Capsules == NavCapsules.Right) Assert.That(nav.Width, Is.LessThan(70), device.Name + ": one column");
                    else Assert.That(nav.Height, Is.LessThan(70), device.Name + ": one row");
                }
                foreach (var (name, open) in pages)
                {
                    open(window);
                    UiTestHost.Settle(4);
                    WaitForImages(12);
                    window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"{device.Name}-{name}.png"));
                    CaptureScrolled(window, device.Name, name);
                    Vm.Toasts.Clear();
                    CloseSheets();
                }
                if (device.Layout is ShellLayout.Compact or ShellLayout.Tabs or ShellLayout.Floating)
                {
                    // "More" holds the pages that aren't on the tab bar; choosing one closes it.
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
                    var more = device.Layout == ShellLayout.Tabs ? "TopMoreTab" : capsules ? "CapsuleMoreTab" : "MoreTab";
                    view.FindControl<RadioButton>(more)!.Command!.Execute(null);
                    UiTestHost.Settle(3);
                    Assert.That(Vm.IsMoreOpen, Is.True);
                    // Every row can be reached: the sheet stays on the screen and scrolls when its rows don't fit.
                    var sheet = view.FindControl<Border>("MoreSheet")!;
                    var top = sheet.TranslatePoint(default, view)!.Value.Y;
                    Assert.That(top, Is.GreaterThanOrEqualTo(-0.5), device.Name + ": More starts on the screen");
                    Assert.That(top + sheet.Bounds.Height, Is.LessThanOrEqualTo(view.Bounds.Height + 0.5), device.Name + ": More ends on the screen");
                    var moreScroll = view.FindControl<ScrollViewer>("MoreScroll")!;
                    var settingsRow = moreScroll.GetVisualDescendants().OfType<RadioButton>().Last(r => r.Classes.Contains("morerow"));
                    settingsRow.BringIntoView();
                    UiTestHost.Settle(2);
                    var rowBottom = settingsRow.TranslatePoint(new Point(0, settingsRow.Bounds.Height), view)!.Value.Y;
                    Assert.That(rowBottom, Is.LessThanOrEqualTo(view.Bounds.Height + 0.5), device.Name + ": the last row (Settings) can be scrolled to");
                    moreScroll.Offset = default;
                    UiTestHost.Settle(2);
                    window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"{device.Name}-more.png"));
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Draft));
                    Assert.That(Vm.IsMoreOpen, Is.False);
                    Assert.That(Vm.IsMoreSection, Is.True, "More stays highlighted on its pages");
                    if (capsules)
                    {
                        // A page opened on top of a section (a champion) puts Back in the capsule with search.
                        Assert.That(view.FindControl<Button>("CapsuleBackButton")!.IsEffectivelyVisible, Is.False, device.Name + ": no back on a section");
                        Vm.OpenChampion("Ahri", ChampionTab.Builds);
                        UiTestHost.Settle(4);
                        Assert.That(view.FindControl<Button>("CapsuleBackButton")!.IsEffectivelyVisible, Is.True, device.Name + ": back joins search in the capsule");
                        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"{device.Name}-back.png"));
                        UiTestHost.Run(() => Vm.GoBackCommand.ExecuteAsync(null));
                    }
                    Vm.OpenPaletteCommand.Execute(null);
                    Vm.Palette.Query = "ah";
                    UiTestHost.Settle(4);
                    WaitForImages(8);
                    window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"{device.Name}-search.png"));
                    Vm.Palette.Close();
                }
            }
            finally
            {
                CloseWindow(window);
                DeviceInfo.IsTouch = false;
                DeviceInfo.IsPhone = false;
                DeviceInfo.IsAndroid = false;
                ShowPatchChanges(false);
            }
        }
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
    }

    [AvaloniaTest, Order(55)]
    public void Layouts_switch_at_the_breakpoints_and_grids_stack_when_narrow()
    {
        Assert.That(MainWindowViewModel.LayoutFor(402), Is.EqualTo(ShellLayout.Compact), "iPhone");
        Assert.That(MainWindowViewModel.LayoutFor(599), Is.EqualTo(ShellLayout.Compact));
        Assert.That(MainWindowViewModel.LayoutFor(600), Is.EqualTo(ShellLayout.Medium));
        Assert.That(MainWindowViewModel.LayoutFor(1099), Is.EqualTo(ShellLayout.Medium));
        Assert.That(MainWindowViewModel.LayoutFor(1100), Is.EqualTo(ShellLayout.Expanded), "desktop");
        Assert.That(MainWindowViewModel.LayoutFor(599, touch: true), Is.EqualTo(ShellLayout.Compact), "compact width: tab bar");
        Assert.That(MainWindowViewModel.LayoutFor(744, touch: true), Is.EqualTo(ShellLayout.Expanded), "iPad mini: regular width, sidebar");
        Assert.That(MainWindowViewModel.LayoutFor(744, touch: true, height: 1133), Is.EqualTo(ShellLayout.Tabs), "portrait iPad: tabs at the top");
        Assert.That(MainWindowViewModel.LayoutFor(744, touch: true, height: 1133, portraitSidebar: true), Is.EqualTo(ShellLayout.Expanded), "the sidebar, when chosen");
        Assert.That(MainWindowViewModel.LayoutFor(1133, touch: true, height: 744), Is.EqualTo(ShellLayout.Expanded), "landscape iPad: sidebar");
        Assert.That(MainWindowViewModel.LayoutFor(744, touch: false, height: 1133), Is.EqualTo(ShellLayout.Medium), "tall desktop windows keep the rail");
        Assert.That(MainWindowViewModel.LayoutFor(669, touch: true, height: 951, phone: true), Is.EqualTo(ShellLayout.Floating), "unfolded Duo: no sidebar or top tabs");
        Assert.That(MainWindowViewModel.LayoutFor(951, touch: true, height: 669, phone: true), Is.EqualTo(ShellLayout.Floating), "unfolded Duo in landscape");
        Assert.That(MainWindowViewModel.LayoutFor(466, touch: true, height: 678, phone: true), Is.EqualTo(ShellLayout.Compact), "folded Duo");
        Assert.That(MainWindowViewModel.LayoutFor(750, touch: true, height: 380, phone: true, compactHeight: true), Is.EqualTo(ShellLayout.Compact), "iPhone on its side: tab bar");
        Assert.That(MainWindowViewModel.CapsulesFor(874, 402, ShellLayout.Compact, touch: true), Is.EqualTo(NavCapsules.None), "iPhone on its side: no capsules");
        Assert.That(MainWindowViewModel.CapsulesFor(466, 678, ShellLayout.Compact, touch: true), Is.EqualTo(NavCapsules.Right), "folded Duo: capsules on the right");
        Assert.That(MainWindowViewModel.CapsulesFor(951, 669, ShellLayout.Floating, touch: true), Is.EqualTo(NavCapsules.Right), "unfolded Duo in landscape: on the right");
        Assert.That(MainWindowViewModel.CapsulesFor(669, 951, ShellLayout.Floating, touch: true), Is.EqualTo(NavCapsules.Bottom), "unfolded Duo in portrait: along the bottom");
        Assert.That(MainWindowViewModel.CapsulesFor(402, 874, ShellLayout.Compact, touch: true), Is.EqualTo(NavCapsules.None), "iPhone: tab bar");
        Assert.That(MainWindowViewModel.CapsulesFor(466, 678, ShellLayout.Compact, touch: false), Is.EqualTo(NavCapsules.None), "narrow desktop window: tab bar");
        Assert.That(MainWindowViewModel.CapsulesFor(744, 1133, ShellLayout.Tabs, touch: true), Is.EqualTo(NavCapsules.None), "iPad: top tabs");
        // Android goes by Material's window size classes: bar, rail (also at a compact height), drawer.
        Assert.That(MainWindowViewModel.LayoutFor(599, true, 900, android: true), Is.EqualTo(ShellLayout.Compact), "Android phone: navigation bar");
        Assert.That(MainWindowViewModel.LayoutFor(600, true, 900, android: true), Is.EqualTo(ShellLayout.Medium), "unfolded foldable: rail");
        Assert.That(MainWindowViewModel.LayoutFor(800, true, 1280, android: true), Is.EqualTo(ShellLayout.Medium), "portrait tablet: rail, no top tabs");
        Assert.That(MainWindowViewModel.LayoutFor(840, true, 673, android: true), Is.EqualTo(ShellLayout.Expanded), "landscape foldable: drawer");
        Assert.That(MainWindowViewModel.LayoutFor(915, true, 412, android: true), Is.EqualTo(ShellLayout.Medium), "phone on its side: rail");
        Assert.That(MainWindowViewModel.CapsulesFor(466, 678, ShellLayout.Compact, touch: true, android: true), Is.EqualTo(NavCapsules.None), "Android: never capsules");

        // A side column (*,24,360) stacks under the main one below the breakpoint, and comes back when wide again.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,24,360"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        var main = new Border { Height = 40 };
        var side = new Border { Height = 30 };
        var footnote = new Border { Height = 10 };
        Grid.SetColumn(side, 2);
        Grid.SetRow(footnote, 1);
        Grid.SetColumnSpan(footnote, 3);
        grid.Children.AddRange([main, side, footnote]);
        Responsive.SetStackBelow(grid, 700);
        var window = new Window { Content = grid, Width = 500, Height = 400 };
        window.Show();
        try
        {
            UiTestHost.Settle(4);
            Assert.That(Responsive.IsStacked(grid), Is.True);
            Assert.That(grid.ColumnDefinitions, Has.Count.EqualTo(1));
            Assert.That(new[] { Grid.GetRow(main), Grid.GetRow(side), Grid.GetRow(footnote) }, Is.EqualTo(new[] { 0, 1, 2 }), "reading order");
            Assert.That(side.Bounds.Width, Is.EqualTo(500).Within(1), "full width");

            window.Width = 1000;
            UiTestHost.Settle(4);
            Assert.That(Responsive.IsStacked(grid), Is.False);
            Assert.That(grid.ColumnDefinitions.Select(c => c.Width.ToString()), Is.EqualTo(new[] { "1*", "24", "360" }));
            Assert.That(grid.RowDefinitions, Has.Count.EqualTo(2));
            Assert.That((Grid.GetColumn(side), Grid.GetRow(footnote), Grid.GetColumnSpan(footnote)), Is.EqualTo((2, 1, 3)));
            Assert.That(side.Bounds.Width, Is.EqualTo(360).Within(1));
        }
        finally
        {
            CloseWindow(window);
        }
    }

    /// <summary>
    /// Touch: an empty group's "Add champions" opens the pool for that group, where tapping a champion adds it there and
    /// tapping it again takes it out; a tap without a group opens the "Add to…" menu, filled in like a long press's (not an empty menu).
    /// </summary>
    [AvaloniaTest, Order(56)]
    public void The_pool_opened_for_a_group_adds_to_it_and_a_tap_fills_the_menu()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        UiTestHost.Settle(5);
        var rosters = Vm.Rosters!;
        var group = rosters.Groups[0];
        var tile = rosters.Pool.All.First(t => group.Entries.All(e => e.ChampionId != t.Id));

        rosters.AddChampionsToCommand.Execute(group);
        Assert.That((rosters.ShowPool, rosters.PoolTitle, rosters.TapOpensPoolMenu), Is.EqualTo((true, $"Add to {group.Name}", false)));
        rosters.PoolTileClickedCommand.Execute(tile);
        UiTestHost.Settle(5);
        Assert.That(group.Entries.Any(e => e.ChampionId == tile.Id), Is.True, "added to the group the pool was opened for");
        Assert.That(tile.IsSelected, Is.True, "marked as in the group");
        // A second tap takes it out again (a picker, not "already in"), and a third puts it back.
        rosters.PoolTileClickedCommand.Execute(tile);
        UiTestHost.Settle(5);
        Assert.That((group.Entries.Any(e => e.ChampionId == tile.Id), tile.IsSelected), Is.EqualTo((false, false)), "a second tap removes it");
        rosters.PoolTileClickedCommand.Execute(tile);
        UiTestHost.Settle(5);
        Assert.That((group.Entries.Any(e => e.ChampionId == tile.Id), tile.IsSelected), Is.EqualTo((true, true)), "a third adds it back");
        rosters.ShowViewCommand.Execute("groups");
        Assert.That(tile.IsSelected, Is.False, "no group, no marks");
        Assert.That((rosters.PoolTarget, rosters.TapOpensPoolMenu, rosters.PoolTitle), Is.EqualTo(((RosterGroupViewModel?)null, true, "Add champions")));

        // A tap on a pool tile (touch) raises a context request, so the menu builds its "Add to <group>" items.
        var poolTile = window.GetVisualDescendants().OfType<Border>()
            .First(b => b.ContextMenu is not null && b.DataContext is ChampionTileViewModel && b.IsEffectivelyVisible);
        var request = new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent, Source = poolTile };
        poolTile.RaiseEvent(request);
        UiTestHost.Settle(3);
        var menu = poolTile.ContextMenu!;
        Assert.That(menu.IsOpen, Is.True);
        Assert.That(menu.ItemsSource?.Cast<object>().OfType<MenuItem>().Select(i => i.Header as string), Has.Some.StartsWith("Add to"));
        menu.Close();

        var added = group.Entries.First(e => e.ChampionId == tile.Id);
        UiTestHost.Run(() => added.RemoveCommand.ExecuteAsync(null));
        UiTestHost.Settle(3);
    }

    /// <summary>
    /// Touch: a tap selects a card and a second tap on the same spot unselects it, for every card on screen, on each
    /// phone shape. The selection's actions take the navigation's place at the same size (iOS's selection toolbar), so
    /// nothing on the page moves or is covered (they used to float over the bottom cards, catching the second tap).
    /// </summary>
    [AvaloniaTest, Order(57)]
    public void A_second_tap_unselects_every_card_on_phones()
    {
        // One view of the roster at a time: the shared desktop window's would size the groups for its own width.
        Window();
        CloseWindow(_window);
        _window = null;
        DeviceInfo.IsTouch = true;
        DeviceInfo.IsPhone = true;
        try
        {
            foreach (var (name, w, h, inCapsule) in new[]
                     {
                         ("iphone", 402, 874, false), ("iphone-landscape", 874, 402, false), ("duo-folded", 466, 678, true),
                         ("duo-open", 669, 951, true), ("duo-open-landscape", 951, 669, true),
                     })
            {
                var view = new MainView { DataContext = Vm };
                var window = new Window { Content = view, Width = w, Height = h };
                window.Show();
                try
                {
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
                    UiTestHost.Settle(20);
                    var rosters = Vm.Rosters!;
                    rosters.ClearSelectionCommand.Execute(null);
                    UiTestHost.Settle(5);
                    Assert.That(Vm.SelectionInNavigation, Is.True, name);
                    Control Nav() => inCapsule ? view.FindControl<Border>("TabCapsule")! : view.FindControl<Avalonia.Controls.Primitives.UniformGrid>("BottomTabs")!;
                    Control Tools() => inCapsule ? view.FindControl<Border>("SelectionCapsule")! : view.FindControl<SelectionToolbar>("BarSelectionTools")!;
                    var navTop = Nav().TranslatePoint(default, view)!.Value.Y;
                    var navHeight = Nav().Bounds.Height;

                    Border? CardFor(RosterEntryViewModel entry) => view.GetVisualDescendants().OfType<Border>()
                        .FirstOrDefault(b => b.Classes.Contains("rostercard") && ReferenceEquals(b.DataContext, entry) && b.IsEffectivelyVisible);
                    // The name's line: on a narrow card the middle is the stars (a tap there rates), the priority on the line below.
                    Point Centre(Border card) => card.TranslatePoint(new Point(card.Bounds.Width / 2, Math.Min(18, card.Bounds.Height / 2)), window)!.Value;
                    void Tap(Point at)
                    {
                        using var touch = window.TouchBegin(at);
                        Dispatcher.UIThread.RunJobs();
                        window.TouchEnd(touch, at);
                        UiTestHost.Settle(4);
                    }

                    var tapped = 0;
                    foreach (var entry in rosters.AllEntries.ToList())
                    {
                        if (CardFor(entry) is not { } card) continue;
                        var at = Centre(card);
                        // Cards whose middle is on screen (cards scrolled out of view, or clipped by their group, can't be tapped).
                        if (at.Y < 0 || at.Y >= navTop || at.X < 0 || at.X >= w) continue;
                        if (window.InputHitTest(at) is not Visual hit || !hit.GetSelfAndVisualAncestors().Contains(card)) continue;
                        Tap(at);
                        Assert.That(entry.IsSelected, Is.True, $"{name}: a tap selects {entry.Name}");
                        Assert.That(Centre(CardFor(entry)!), Is.EqualTo(at), $"{name}: {entry.Name} stays put");
                        Assert.That((Tools().IsEffectivelyVisible, Nav().IsEffectivelyVisible), Is.EqualTo((true, false)), $"{name}: the actions replace the tabs");
                        if (tapped == 0)
                            window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", $"{name}-rosters-selected.png"));
                        Tap(at);
                        Assert.That(entry.IsSelected, Is.False, $"{name}: a second tap unselects {entry.Name}");
                        Assert.That((Tools().IsEffectivelyVisible, Nav().IsEffectivelyVisible), Is.EqualTo((false, true)), $"{name}: the tabs come back");
                        tapped++;
                    }
                    Assert.That(tapped, Is.GreaterThanOrEqualTo(2), $"{name}: cards to tap");

                    // Same place and size as the tabs: nothing on the page is covered.
                    var first = rosters.AllEntries.First(e => CardFor(e) is { } c && window.InputHitTest(Centre(c)) is Visual v && v.GetSelfAndVisualAncestors().Contains(c));
                    Tap(Centre(CardFor(first)!));
                    var tools = Tools();
                    if (inCapsule)
                    {
                        var page = view.FindControl<PageHost>("Pages")!;
                        var pageBounds = new Rect(page.TranslatePoint(default, view)!.Value, page.Bounds.Size);
                        var toolBounds = new Rect(tools.TranslatePoint(default, view)!.Value, tools.Bounds.Size);
                        Assert.That(pageBounds.Intersects(toolBounds), Is.False, $"{name}: the capsule is beside the page");
                    }
                    else
                    {
                        Assert.That(tools.TranslatePoint(default, view)!.Value.Y, Is.EqualTo(navTop).Within(0.5), $"{name}: where the tabs were");
                        Assert.That(tools.Bounds.Height, Is.EqualTo(navHeight).Within(0.5), $"{name}: the tabs' height");
                    }
                    Assert.That(view.FindControl<Border>("SelectionBar") is null || !rosters.ShowSelectionBar, Is.True, $"{name}: no bar over the cards");
                    rosters.ClearSelectionCommand.Execute(null);
                    UiTestHost.Settle(3);
                }
                finally
                {
                    CloseWindow(window);
                }
            }
        }
        finally
        {
            DeviceInfo.IsTouch = false;
            DeviceInfo.IsPhone = false;
            Vm.SyncSelectionInNavigation();
        }
    }

    /// <summary>
    /// The phone's four tabs are chosen in Settings: a page put on a tab leaves More, the one it replaced joins More,
    /// picking a page another tab has swaps the two, the bar, the Duo's capsules and More follow, and "Use the default
    /// tabs" goes back. Settings offers it only where there's a tab bar.
    /// </summary>
    [AvaloniaTest, Order(57)]
    public void Phone_tabs_are_chosen_in_settings()
    {
        var desktop = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        UiTestHost.Settle(10);
        Assert.That(desktop.GetVisualDescendants().OfType<Border>().First(b => b.Name == "TabsCard").IsVisible, Is.False, "no tab bar on the desktop");
        CloseWindow(_window);
        _window = null;
        DeviceInfo.IsTouch = true;
        DeviceInfo.IsPhone = true;
        try
        {
            foreach (var (name, w, h) in new[] { ("iphone", 402, 874), ("duo-folded", 466, 678) })
            {
                var view = new MainView { DataContext = Vm };
                var window = new Window { Content = view, Width = w, Height = h };
                window.Show();
                try
                {
                    Vm.ResetTabsCommand.Execute(null);
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
                    UiTestHost.Settle(20);
                    Assert.That(view.GetVisualDescendants().OfType<Border>().First(b => b.Name == "TabsCard").IsVisible, Is.True, name);
                    Assert.That(Vm.HasChosenTabs, Is.False);
                    List<string> Shown() => [.. view.GetVisualDescendants().OfType<RadioButton>()
                        .Where(r => (r.Classes.Contains("bottomtab") || r.Classes.Contains("capsuletab")) && r.IsEffectivelyVisible && r.Command == Vm.NavigateCommand)
                        .Select(r => r.CommandParameter is Section s ? s.ToString() : "?")];
                    Assert.That(Shown(), Is.EqualTo(new[] { "Rosters", "Champions", "Items", "Runes" }), name);

                    // Draft on the third tab: Items moves to More.
                    Vm.TabSlots[2].Page = MainWindowViewModel.TabPages.First(p => p.Section == Section.Draft);
                    UiTestHost.Settle(5);
                    Assert.That(Shown(), Is.EqualTo(new[] { "Rosters", "Champions", "Draft", "Runes" }), name);
                    Assert.That(Vm.MoreRows.Select(r => r.Section), Does.Contain(Section.Items).And.Not.Contain(Section.Draft));
                    Assert.That(Vm.Preferences.Get(MainWindowViewModel.TabsKey, ""), Is.EqualTo("Rosters,Champions,Draft,Runes"), "saved");
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Draft));
                    UiTestHost.Settle(10);
                    Assert.That(Vm.Tab3.IsSelected, Is.True, "Draft's tab is highlighted");
                    Assert.That(Vm.IsMoreSection, Is.False, "not More");
                    window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", $"{name}-chosen-tabs.png"));
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Items));
                    UiTestHost.Settle(10);
                    Assert.That(Vm.IsMoreSection, Is.True, "Items is in More now");

                    // A page another tab has: the two swap.
                    Vm.TabSlots[0].Page = MainWindowViewModel.TabPages.First(p => p.Section == Section.Draft);
                    UiTestHost.Settle(5);
                    Assert.That(Shown(), Is.EqualTo(new[] { "Draft", "Champions", "Rosters", "Runes" }), name);
                    Assert.That(Vm.TabSlots.Select(s => s.Page!.Section), Is.EqualTo(new[] { Section.Draft, Section.Champions, Section.Rosters, Section.Runes }), "the pickers follow");

                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
                    UiTestHost.Settle(10);
                    view.GetVisualDescendants().OfType<Border>().First(b => b.Name == "TabsCard").BringIntoView();
                    UiTestHost.Settle(5);
                    window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", $"{name}-settings-tabs.png"));
                    Vm.ResetTabsCommand.Execute(null);
                    UiTestHost.Settle(5);
                    Assert.That(Shown(), Is.EqualTo(new[] { "Rosters", "Champions", "Items", "Runes" }), name + ": back to the default");
                    Assert.That(Vm.HasChosenTabs, Is.False);
                }
                finally
                {
                    Vm.ResetTabsCommand.Execute(null);
                    CloseWindow(window);
                }
            }
        }
        finally
        {
            DeviceInfo.IsTouch = false;
            DeviceInfo.IsPhone = false;
            Vm.SyncSelectionInNavigation();
        }
    }


    /// <summary>
    /// Discord integration: in My history with a Riot account; a webhook link (checked, then shown without its token), on
    /// and off, a preview that follows the choices, a test post, new games posted once each, and a deleted webhook told
    /// apart. Then the page on a phone. Late in its process: it closes the window for the phone's.
    /// </summary>
    [AvaloniaTest, Order(64)]
    public void Discord_integration_posts_your_finished_games()
    {
        var window = Window();
        var discord = (FakeDiscord)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IDiscordWebhook>();
        discord.Posts.Clear();
        discord.Next = RosterControl.Core.Abstractions.DiscordPostResult.Sent;
        var pause = MainWindowViewModel.DiscordPause;
        MainWindowViewModel.DiscordPause = TimeSpan.Zero;
        const string hook = "https://discord.com/api/webhooks/123456789012345678/abcdefghijklmnopqrstuvwxyz_0123456789-ABCD";
        Assert.That(Vm.ShowDiscord, Is.False, "only with a Riot account");
        ConnectTestAccount();
        try
        {
            Assert.That(window.GetVisualDescendants().OfType<RadioButton>().First(b => b.Name == "NavDiscord").IsEffectivelyVisible, Is.True);
            Assert.That(Vm.AvailablePages.Any(p => p.Section == Section.Discord), Is.True, "in the phone's More too");
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Discord));
            UiTestHost.Settle(5);
            var page = Vm.DiscordPage!;
            Assert.That(Vm.CurrentPage, Is.SameAs(page));
            Assert.That((page.HasWebhook, page.Enabled), Is.EqualTo((false, false)));
            Assert.That(window.GetVisualDescendants().OfType<ToggleSwitch>().First(t => t.Name == "DiscordToggle").IsEnabled, Is.False, "nothing to post to yet");

            // A link that isn't a webhook is turned down; a webhook is kept, and shown without its token.
            page.WebhookInput = "https://discord.com/channels/123/456";
            Assert.That((page.WebhookError, page.SaveWebhookCommand.CanExecute(null)), Is.EqualTo((page.WebhookError, false)));
            Assert.That(page.WebhookError, Is.Not.Null);
            page.WebhookInput = hook;
            Assert.That(page.WebhookError, Is.Null);
            page.SaveWebhookCommand.Execute(null);
            UiTestHost.Settle(3);
            Assert.That(page.HasWebhook, Is.True);
            Assert.That(page.MaskedWebhook, Does.Not.Contain("abcdefghij"));
            Assert.That(UiTestHost.Services.GetRequiredService<PreferencesStore>().GetJson("discord"), Does.Contain(hook), "kept on this device");
            Assert.That(RosterControl.Data.BackupService.HistoryKeys, Does.Not.Contain("discord"), "not in backups");

            // The preview: the newest game, following the choices.
            Assert.That(page.HasPreview, Is.True);
            Assert.That(page.PreviewTitle, Does.Match("^(Victory|Defeat) as "));
            Assert.That(page.PreviewAuthor, Is.EqualTo("TBiggs#1414"));
            Assert.That(page.PreviewLines[0].Strong, Does.Match(@"^\d+ / \d+ / \d+$"));
            page.ShowRiotId = false;
            UiTestHost.Settle(3);
            Assert.That(page.PreviewAuthor, Is.Null);
            page.ShowRiotId = true;
            UiTestHost.Settle(3);

            // A test post goes out now, marked as one.
            UiTestHost.Run(() => page.SendTestCommand.ExecuteAsync(null));
            Assert.That(discord.Posts, Has.Count.EqualTo(1));
            Assert.That(discord.Posts[0].Webhook, Is.EqualTo(hook));
            // The game card picture by default (Save as image's), a PNG, with a line saying it's a test.
            static bool Png(byte[]? b) => b is { Length: > 1000 } && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G';
            Assert.That(page.IsImageStyle, Is.True);
            Assert.That(page.PreviewCard, Is.Not.Null, "the picture's preview");
            Assert.That(Png(discord.Posts[0].Message.Image), Is.True);
            Assert.That(discord.Posts[0].Message.Embed, Is.Null);
            Assert.That(discord.Posts[0].Message.Content, Does.StartWith("-# Test post from Roster Control"));
            Assert.That(page.TestText, Does.StartWith("Sent."));

            // On: the games already there aren't posted; two new ones are, oldest first, then never again.
            page.Enabled = true;
            UiTestHost.Settle(3);
            Assert.That(Vm.DiscordSettings.Enabled, Is.True);
            Assert.That(page.StatusText, Does.StartWith("On:"));
            Vm.DiscordSettings.EnabledAt = DateTimeOffset.UtcNow.AddHours(-3).ToUnixTimeMilliseconds(); // the made-up newer games ended minutes ago
            Riot.NewerGames = 2;
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            WaitFor(() => discord.Posts.Count == 3);
            Assert.That(discord.Posts.Skip(1).All(p => Png(p.Message.Image)), Is.True, "both as pictures");
            UiTestHost.Settle(5);
            Assert.That(page.StatusText, Does.StartWith("Last post: Victory as Ahri"));
            Assert.That(discord.Posts[2].Message.Content, Does.Contain("Gold II"), "the rank after the newest game, under the picture");
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            UiTestHost.Settle(5);
            Assert.That(discord.Posts, Has.Count.EqualTo(3), "each game once");
            Vm.Toasts.Clear();
            UiTestHost.Settle(3);
            WaitForImages(12);
            CaptureWindow(window, "89-discord");

            // The text card instead: the same two games again, as embeds, oldest first.
            page.SetStyleCommand.Execute("text");
            UiTestHost.Settle(3);
            Assert.That((page.IsImageStyle, Vm.DiscordSettings.Style), Is.EqualTo((false, "text")));
            Vm.DiscordSettings.PostedThrough = 0;
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            WaitFor(() => discord.Posts.Count == 5);
            var games = discord.Posts.Skip(3).Select(p => p.Message.Embed!).ToList();
            Assert.That(games.All(e => e.Title.StartsWith("Victory as Ahri", StringComparison.Ordinal)), Is.True, string.Join(" | ", games.Select(e => e.Title)));
            Assert.That(games[0].Timestamp, Is.LessThan(games[1].Timestamp), "oldest first");
            Assert.That(games[1].Description, Does.Contain("Ranked Solo/Duo"));
            Assert.That(games[1].Color, Is.EqualTo(MainWindowViewModel.DiscordWin));
            CaptureWindow(window, "89-discord-text");

            // The webhook was deleted in Discord: said on the page.
            discord.Next = RosterControl.Core.Abstractions.DiscordPostResult.Gone;
            Vm.DiscordSettings.PostedThrough = 0; // the two games again, as if they were new
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            WaitFor(() => Vm.DiscordSettings.LastError == "gone");
            UiTestHost.Settle(5);
            Assert.That(page.StatusIsError, Is.True, page.StatusText);
            Assert.That(page.StatusText, Does.Contain("no longer exists"));
            Assert.That(discord.Posts, Has.Count.EqualTo(6), "stops at the first: the rest wait for a new webhook");
            discord.Next = RosterControl.Core.Abstractions.DiscordPostResult.Sent;
            Vm.DiscordSettings.LastError = null;
            page.SetStyleCommand.Execute("image");

            // On a phone: the cards one under another, nothing cut off.
            CloseWindow(_window);
            _window = null;
            DeviceInfo.IsTouch = true;
            DeviceInfo.IsPhone = true;
            var view = new MainView { DataContext = Vm };
            var phone = new Window { Content = view, Width = 402, Height = 874 };
            phone.Show();
            try
            {
                Directory.CreateDirectory(Path.Combine(UiTestHost.ScreenshotDirectory, "devices"));
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Discord));
                Vm.Toasts.Clear();
                UiTestHost.Settle(10);
                WaitForImages(12);
                phone.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "iphone-discord.png"));
                var preview = view.GetVisualDescendants().OfType<Border>().First(b => b.Name == "DiscordPreview");
                preview.BringIntoView();
                UiTestHost.Settle(5);
                WaitForImages(12);
                Assert.That(preview.Bounds.Width, Is.LessThanOrEqualTo(402));
                phone.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "iphone-discord-preview.png"));
            }
            finally
            {
                DeviceInfo.IsTouch = false;
                DeviceInfo.IsPhone = false;
                CloseWindow(phone);
            }
        }
        finally
        {
            MainWindowViewModel.DiscordPause = pause;
            Vm.DiscordPage?.RemoveWebhookCommand.Execute(null);
            discord.Posts.Clear();
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// An opened game shows each player's rank now (the game's queue; you too) with a note that it's current, and a name
    /// opens the player's quick details: both queues with Riot's flags, your games with them, Copy Riot ID. Desktop and phone.
    /// </summary>
    [AvaloniaTest, Order(64)]
    public void Opened_game_shows_ranks_and_player_quick_details()
    {
        var window = Window();
        ConnectTestAccount();
        try
        {
            var connected = Vm.PlayerStats;
            WaitFor(() => Vm.PlayerStats is { } stats && stats != connected && !Vm.IsRiotBusy, 400);
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            var games = Vm.Games!;
            UiTestHost.Settle(2);
            var game = games.Games.First(g => g.Match.Players.Any(p => p.Puuid == "duo-friend") && g.Match.Players.Any(p => p.Puuid == "repeat-rival") && g.Match.Queue == 420);
            var asked = Riot.RankLookups.Count;
            game.IsExpanded = true;
            WaitFor(() => game.HasRanks);
            Assert.That(Riot.RankLookups, Has.Count.EqualTo(asked + 1), "one lookup for the game");
            Assert.That(Riot.RankLookups[^1], Has.Count.EqualTo(10), "all ten, you included");
            var players = game.Teams.SelectMany(t => t.Players).ToList();
            Assert.That(players.Single(p => p.IsYou).RankText, Is.EqualTo("Gold II, 64 LP"));
            Assert.That(players.Single(p => p.Player.Puuid == "repeat-rival").RankText, Is.EqualTo("Diamond III, 41 LP"));
            var unranked = players.Single(p => p.Player.Puuid.StartsWith("ally-1-", StringComparison.Ordinal));
            Assert.That((unranked.RankText, unranked.RankOpacity), Is.EqualTo(("Unranked", 0.6)));
            Assert.That(game.RanksNote, Is.EqualTo("Ranks are each player's current Solo/Duo rank, not the rank they had in this game."));
            UiTestHost.Settle(5);
            Assert.That(window.GetVisualDescendants().OfType<StackPanel>().Any(s => s.Name == "GameRanksNote" && s.IsEffectivelyVisible), Is.True);

            // A name opens their quick details.
            var friend = players.Single(p => p.Player.Puuid == "duo-friend");
            friend.ShowDetailsCommand.Execute(null);
            var details = games.PlayerDetails!;
            Assert.That(games.IsPlayerDetailsOpen, Is.True);
            Assert.That(details.Title, Is.EqualTo(friend.RiotId));
            Assert.That(details.Player.RankLines.Select(l => (l.Queue, l.RankText)),
                Is.EqualTo(new[] { ("Ranked Solo/Duo", "Platinum IV, 23 LP"), ("Ranked Flex", "Gold I, 70 LP") }));
            Assert.That(details.Player.RankLines[0].RecordText, Is.EqualTo("88W 80L · 52% this season"));
            Assert.That(details.Player.RankLines[0].Tags.Select(t => t.Text), Is.EqualTo(new[] { "Win streak", "Veteran" }));
            Assert.That(details.HasTogether, Is.True);
            Assert.That(details.WithText, Does.Match(@"^\d+ games on your team · \d+W \d+L$"));
            Assert.That(details.AgainstText, Is.EqualTo("No games against you"));
            var rival = players.Single(p => p.Player.Puuid == "repeat-rival");
            rival.ShowDetailsCommand.Execute(null);
            Assert.That(games.PlayerDetails!.Player.RankLines.Select(l => l.RankText), Is.EqualTo(new[] { "Diamond III, 41 LP", "Unranked" }));
            Assert.That(games.PlayerDetails.Player.RankLines[0].Tags.Select(t => t.Text), Is.EqualTo(new[] { "Inactive" }));
            Assert.That(games.PlayerDetails.AgainstText, Does.Match(@"^\d+ games against you · \d+W \d+L$"));
            // You: no "games with them".
            players.Single(p => p.IsYou).ShowDetailsCommand.Execute(null);
            Assert.That(games.PlayerDetails.HasTogether, Is.False);
            friend.ShowDetailsCommand.Execute(null);
            UiTestHost.Settle(10);
            WaitForImages(12);
            Assert.That(window.GetVisualDescendants().OfType<StackPanel>().Any(s => s.Name == "PlayerDetails" && s.IsEffectivelyVisible), Is.True, "the card shows");
            Capture("62f-player-details");
            games.IsPlayerDetailsOpen = false;
            UiTestHost.Settle(2);
            window.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Name == "GameTeams" && c.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            WaitForImages(12);
            Capture("62e-game-ranks");

            // On a phone: the rank under each name, the details as a bottom sheet.
            CloseWindow(_window);
            _window = null;
            DeviceInfo.IsTouch = true;
            DeviceInfo.IsPhone = true;
            var view = new MainView { DataContext = Vm };
            var phone = new Window { Content = view, Width = 402, Height = 874 };
            phone.Show();
            try
            {
                Directory.CreateDirectory(Path.Combine(UiTestHost.ScreenshotDirectory, "devices"));
                Vm.Toasts.Clear();
                UiTestHost.Settle(10);
                view.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Name == "GameTeams" && c.IsEffectivelyVisible).BringIntoView();
                UiTestHost.Settle(5);
                WaitForImages(12);
                phone.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "iphone-game-ranks.png"));
                friend.ShowDetailsCommand.Execute(null);
                UiTestHost.Settle(15);
                WaitForImages(12);
                phone.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "iphone-player-details.png"));
                games.IsPlayerDetailsOpen = false;
                UiTestHost.Settle(5);
            }
            finally
            {
                DeviceInfo.IsTouch = false;
                DeviceInfo.IsPhone = false;
                CloseWindow(phone);
            }
            game.IsExpanded = false;
        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// The timelines' statistics on a phone: the champions' ranges on Insights, and where your gold comes from, CS efficiency
    /// and where you spend your time on Roles, each fitting the narrow screen (the heat map above its zone bars). Last in its
    /// process: it fetches the games and their timelines, which later tests don't expect.
    /// </summary>
    [AvaloniaTest, Order(65)]
    public void Game_statistics_fit_a_phone()
    {
        Window();
        ConnectTestAccount();
        MainWindowViewModel.FetchTimelinesInBackground = true;
        try
        {
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            var rift = Vm.RiotHistory.Matches.Count(MainWindowViewModel.HasLanes);
            WaitFor(() => Vm.LaneReports.Count == rift && Vm.TimelinesPending == 0);
        }
        finally
        {
            MainWindowViewModel.FetchTimelinesInBackground = false;
        }
        CloseWindow(_window);
        _window = null;
        DeviceInfo.IsTouch = true;
        DeviceInfo.IsPhone = true;
        var view = new MainView { DataContext = Vm };
        var window = new Window { Content = view, Width = 402, Height = 874 };
        window.Show();
        void Shot(string card, string name)
        {
            view.GetVisualDescendants().OfType<Border>().First(b => b.Name == card && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            WaitForImages(12);
            window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", $"iphone-{name}.png"));
        }
        try
        {
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Insights));
            UiTestHost.Settle(20);
            Assert.That(Vm.Insights!.RangePoints, Is.Not.Empty);
            Shot("InsightsRanges", "champion-ranges");
            UiTestHost.Run(() => Vm.NavigateAsync(Section.RoleInsights));
            UiTestHost.Settle(20);
            var roles = Vm.RoleInsights!;
            Assert.That((roles.GoldSources is not null, roles.HasFarm, roles.MapTime is not null), Is.EqualTo((true, true, true)), roles.MapTimeText);
            Shot("InsightsGoldSources", "gold-sources");
            Shot("InsightsFarm", "cs-efficiency");
            Shot("InsightsMapTime", "time-on-map");
            // Narrow: the heat map above the zone bars, both as wide as the card.
            var heat = view.GetVisualDescendants().OfType<MapHeat>().First(h => h.Name == "MapHeat" && h.IsEffectivelyVisible);
            var zones = view.GetVisualDescendants().OfType<RowBarChart>().First(z => z.Name == "MapZones" && z.IsEffectivelyVisible);
            Assert.That(zones.TranslatePoint(default, heat)!.Value.Y, Is.GreaterThanOrEqualTo(heat.Bounds.Height - 1), "stacked");
        }
        finally
        {
            DeviceInfo.IsTouch = false;
            DeviceInfo.IsPhone = false;
            CloseWindow(window);
        }
    }

    /// <summary>
    /// Phones with a Riot account: Match history and Insights take two of the tabs (until tabs are chosen), and the
    /// history pages' queue and role fold into one line that opens them in a sheet.
    /// </summary>
    [AvaloniaTest, Order(57)]
    public void History_tabs_and_filters_on_phones()
    {
        Window();
        ConnectTestAccount();
        CloseWindow(_window);
        _window = null;
        DeviceInfo.IsTouch = true;
        DeviceInfo.IsPhone = true;
        var view = new MainView { DataContext = Vm };
        var window = new Window { Content = view, Width = 402, Height = 874 };
        window.Show();
        try
        {
            Vm.ResetTabsCommand.Execute(null);
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Insights));
            UiTestHost.Settle(20);
            List<Section> Shown() => [.. view.GetVisualDescendants().OfType<RadioButton>()
                .Where(r => r.Classes.Contains("bottomtab") && r.IsEffectivelyVisible && r.Command == Vm.NavigateCommand)
                .Select(r => r.CommandParameter is Section s ? s : Section.Settings)];
            Assert.That(Shown(), Is.EqualTo(new[] { Section.Rosters, Section.Champions, Section.Games, Section.Insights }), "history tabs with an account");
            Assert.That(Vm.Tab4.IsSelected, Is.True);
            Assert.That(Vm.MoreRows.Where(r => r.HasHeading).Select(r => r.Heading), Is.EqualTo(new[] { "PREPARE", "MY HISTORY", "LIBRARY" }));

            // One line for the queue and role; the chips are in its sheet.
            var insights = Vm.Insights!;
            Assert.That(insights.FilterSummary, Is.EqualTo("Summoner's Rift · All roles"));
            var summary = view.GetVisualDescendants().OfType<Button>().First(b => b.Name == "InsightsFilterSummary" && b.IsEffectivelyVisible);
            Assert.That(view.GetVisualDescendants().OfType<ItemsControl>().Any(i => i.Name == "InsightsQueues" && i.IsEffectivelyVisible), Is.False, "no chips on the page");
            summary.Command!.Execute(null);
            UiTestHost.Settle(20);
            Assert.That(insights.FiltersOpen, Is.True);
            var middle = view.GetVisualDescendants().OfType<Button>()
                .First(b => b.IsEffectivelyVisible && b.DataContext is FilterOption { Value: Position.Middle } && b.Classes.Contains("chip"));
            middle.Command!.Execute(middle.CommandParameter);
            UiTestHost.Settle(10);
            Assert.That(insights.FilterSummary, Is.EqualTo("Summoner's Rift · Middle"));
            Assert.That(middle.Classes.Contains("role") && middle.Classes.Contains("selected"), Is.True, "the role's colour");
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "iphone-history-filters.png"));
            insights.FiltersOpen = false;
            insights.SetRoleCommand.Execute(insights.RoleOptions[0]);
            UiTestHost.Settle(10);
            window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "iphone-history-tabs.png"));

            // Match history: the same line.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            UiTestHost.Settle(20);
            Assert.That(view.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "GamesFilterSummary" && b.IsEffectivelyVisible), Is.True);
            Assert.That(Vm.Games!.FilterSummary, Is.EqualTo("All queues · All roles"));

            // Chosen tabs win over the automatic ones.
            Vm.TabSlots[3].Page = MainWindowViewModel.TabPages.First(p => p.Section == Section.Draft);
            UiTestHost.Settle(5);
            Assert.That(Shown(), Is.EqualTo(new[] { Section.Rosters, Section.Champions, Section.Games, Section.Draft }));
            Vm.ResetTabsCommand.Execute(null);
            UiTestHost.Settle(5);

            // Without the account: the default tabs, and no My history group in More.
            RemoveTestAccount();
            UiTestHost.Settle(10);
            Assert.That(Shown(), Is.EqualTo(new[] { Section.Rosters, Section.Champions, Section.Items, Section.Runes }));
            Assert.That(Vm.MoreRows.Any(r => r.Section == Section.Insights), Is.False);
        }
        finally
        {
            Vm.ResetTabsCommand.Execute(null);
            CloseWindow(window);
            DeviceInfo.IsTouch = false;
            DeviceInfo.IsPhone = false;
            Vm.SyncSelectionInNavigation();
            RemoveTestAccount();
        }
    }
    /// <summary>
    /// Touch screens whose navigation isn't along the bottom (iPads): the selection bar floats over the bottom of the
    /// groups, so the cards don't move between taps, and a card it would cover scrolls clear of it.
    /// </summary>
    [AvaloniaTest, Order(58)]
    public void A_tablet_selection_bar_keeps_the_tapped_card_clear()
    {
        Window();
        CloseWindow(_window);
        _window = null;
        DeviceInfo.IsTouch = true;
        var view = new MainView { DataContext = Vm };
        var window = new Window { Content = view, Width = 1024, Height = 640 };
        window.Show();
        try
        {
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            UiTestHost.Settle(20);
            var rosters = Vm.Rosters!;
            rosters.ClearSelectionCommand.Execute(null);
            Assert.That(Vm.SelectionInNavigation, Is.False);
            var bar = view.GetVisualDescendants().OfType<Border>().First(b => b.Name == "SelectionBar");
            Border? CardFor(RosterEntryViewModel entry) => view.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(b => b.Classes.Contains("rostercard") && ReferenceEquals(b.DataContext, entry) && b.IsEffectivelyVisible);
            // The name's line: on a narrow card the middle is the stars (a tap there rates), the priority on the line below.
            Point Centre(Border card) => card.TranslatePoint(new Point(card.Bounds.Width / 2, Math.Min(18, card.Bounds.Height / 2)), window)!.Value;
            // The lowest card on screen (columns scrolled off to the side don't count): the bar appears over it.
            var lowest = rosters.AllEntries.Select(e => (e, c: CardFor(e))).Where(x => x.c is not null && Centre(x.c).Y < 640 && Centre(x.c).X < window.Bounds.Width)
                .OrderByDescending(x => Centre(x.c!).Y).First();
            var at = Centre(lowest.c!);
            using (var touch = window.TouchBegin(at))
            {
                Dispatcher.UIThread.RunJobs();
                window.TouchEnd(touch, at);
            }
            UiTestHost.Settle(10);
            Assert.That(lowest.e.IsSelected, Is.True);
            Assert.That(bar.IsEffectivelyVisible, Is.True);
            var card = CardFor(lowest.e)!;
            var cardBottom = card.TranslatePoint(new Point(0, card.Bounds.Height), view)!.Value.Y;
            Assert.That(cardBottom, Is.LessThanOrEqualTo(bar.TranslatePoint(default, view)!.Value.Y + 0.5), "the tapped card is clear of the bar");
            var again = Centre(card);
            using (var touch = window.TouchBegin(again))
            {
                Dispatcher.UIThread.RunJobs();
                window.TouchEnd(touch, again);
            }
            UiTestHost.Settle(5);
            Assert.That(lowest.e.IsSelected, Is.False, "a second tap on it unselects");
        }
        finally
        {
            CloseWindow(window);
            DeviceInfo.IsTouch = false;
            Vm.SyncSelectionInNavigation();
        }
    }

    /// <summary>
    /// Touch: a long press shows the context menu as an iOS-style action sheet (header with the champion, the main action
    /// beside close, rows in groups), not a desktop popup; "Move to" opens its groups in the sheet, and choosing one
    /// moves the champion. A pool champion's sheet lists "Add to" each group. The What's new title wraps on the Duo.
    /// </summary>
    [AvaloniaTest, Order(59)]
    public void A_long_press_shows_an_action_sheet_on_touch()
    {
        Window();
        CloseWindow(_window);
        _window = null;
        DeviceInfo.IsTouch = true;
        DeviceInfo.IsPhone = true;
        var view = new MainView { DataContext = Vm };
        var window = new Window { Content = view, Width = 402, Height = 874 };
        window.Show();
        try
        {
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            UiTestHost.Settle(20);
            var rosters = Vm.Rosters!;
            var host = view.FindControl<ActionSheetView>("ActionSheetHost")!;
            Point Centre(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value;
            void Press(Point at, bool hold)
            {
                using var touch = UiTestHost.TouchBegin(window, at, hold);
                Dispatcher.UIThread.RunJobs();
                if (hold)
                {
                    // Past the hold delay: timers only fire while the dispatcher's loop runs.
                    using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                    Dispatcher.UIThread.MainLoop(cts.Token);
                }
                window.TouchEnd(touch, at);
                UiTestHost.Settle(4);
            }
            Button Row(string name) => host.GetVisualDescendants().OfType<Button>()
                .First(b => AutomationProperties.GetName(b) == name && b.IsEffectivelyVisible);

            var group = rosters.Groups.First(g => g.Entries.Count > 0);
            var entry = group.Entries[0];
            var card = view.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("rostercard") && ReferenceEquals(b.DataContext, entry) && b.IsEffectivelyVisible);
            Press(Centre(card), hold: true);
            Assert.That(host.IsVisible, Is.True, "a long press opens the sheet");
            Assert.That(card.ContextMenu!.IsOpen, Is.False, "not the desktop popup");
            var model = host.Model!;
            Assert.That((model.Title, model.Subtitle, model.Primary?.Header), Is.EqualTo((entry.Name, group.Name, "Open builds")));
            var rows = model.Groups.SelectMany(g => g.Actions).Select(a => a.Header).ToList();
            Assert.That(rows, Is.SupersetOf(new[] { "Open matchups", "Quick look", "Main", "Move to", "Copy to", "Remove from group" }));
            Assert.That(model.Groups.SelectMany(g => g.Actions).Single(a => a.Header == entry.Priority.ToString()).IconKind, Is.EqualTo("check"), "the current priority is checked");
            Assert.That(model.Groups.SelectMany(g => g.Actions).Single(a => a.Header == "Remove from group").IsDestructive, Is.True);
            Assert.That(model.Groups.Count, Is.GreaterThanOrEqualTo(3), "separators start new groups");
            Assert.That(entry.IsSelected, Is.False, "a long press doesn't select");
            window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "iphone-action-sheet.png"));

            // Move to → a group: the sheet shows the groups, then closes and moves the champion.
            Press(Centre(Row("Move to")), hold: false);
            Assert.That(model.InSubList, Is.True);
            var target = rosters.Groups.First(g => !ReferenceEquals(g, group) && g.Entries.All(e => e.ChampionId != entry.ChampionId));
            window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "iphone-action-sheet-move.png"));
            Press(Centre(Row(target.Name)), hold: false);
            UiTestHost.Settle(5);
            Assert.That(host.IsVisible, Is.False, "choosing closes the sheet");
            Assert.That((target.Entries.Any(e => e.ChampionId == entry.ChampionId), group.Entries.Any(e => e.ChampionId == entry.ChampionId)), Is.EqualTo((true, false)), "moved");
            // And back, so later tests see the roster as it was.
            UiTestHost.Run(async () =>
            {
                rosters.MoveOrCopy(target.Entries.First(e => e.ChampionId == entry.ChampionId), group, copy: false);
                await Task.Delay(50);
            });
            UiTestHost.Settle(5);

            // The close button and the backdrop close it.
            card = view.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("rostercard") && b.IsEffectivelyVisible);
            Press(Centre(card), hold: true);
            Assert.That(host.IsVisible, Is.True);
            Press(Centre(host.FindControl<Button>("CloseSheet")!), hold: false);
            Assert.That(host.IsVisible, Is.False, "close");

            // A pool champion (pool not opened for a group): a tap opens the sheet with "Add to" each group.
            rosters.ShowPool = true;
            UiTestHost.Settle(10);
            var tile = view.GetVisualDescendants().OfType<Border>().First(b => b.DataContext is ChampionTileViewModel && b.ContextMenu is not null && b.IsEffectivelyVisible);
            Press(Centre(tile), hold: false);
            Assert.That(host.IsVisible, Is.True, "a tap on a pool champion opens its sheet");
            Assert.That(host.Model!.Primary?.Header, Is.EqualTo("Open"));
            Assert.That(host.Model.Groups.SelectMany(g => g.Actions).Select(a => a.Header), Has.Some.StartsWith("Add to").Or.Some.StartsWith("Already in"));
            host.Model.Close();
            rosters.ShowPool = false;
            UiTestHost.Settle(5);
        }
        finally
        {
            CloseWindow(window);
        }

        // What's new after an update: the long title wraps inside the card on the folded Duo.
        var duo = new MainView { DataContext = Vm };
        var duoWindow = new Window { Content = duo, Width = 466, Height = 678 };
        duoWindow.Show();
        try
        {
            UiTestHost.Settle(10);
            Vm.WhatsNew = new WhatsNewViewModel(Vm, "What's new in Roster Control 1.12.1",
                RosterControl.Core.Rules.Changelog.Parse("## 1.12.1\n\n- The change under the Meta tab's win rate shows hundredths of a point.\n"));
            UiTestHost.Settle(5);
            var title = duo.FindControl<TextBlock>("WhatsNewTitle")!;
            var titleCard = title.GetVisualAncestors().OfType<Border>().First(b => b.Classes.Contains("card"));
            var right = title.TranslatePoint(new Point(title.Bounds.Width, 0), titleCard)!.Value.X;
            Assert.That(right, Is.LessThanOrEqualTo(titleCard.Bounds.Width), "the title stays inside the card");
            Assert.That(title.Bounds.Height, Is.GreaterThan(30), "it wraps");
            duoWindow.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "duo-folded-whats-new.png"));
            Vm.WhatsNew = null;
        }
        finally
        {
            CloseWindow(duoWindow);
            DeviceInfo.IsTouch = false;
            DeviceInfo.IsPhone = false;
            Vm.SyncSelectionInNavigation();
        }
    }

    /// <summary>
    /// Top, mid and ADC games get their own sections: the lane duel and turret plates (top and mid), roams and your part in
    /// your jungler's fights and objectives (mid), your share of the team's damage (mid and ADC), and for the ADC the bottom
    /// lane pair, the first items against the enemy ADC's, gold on hand at each trip and how deaths after laning came about.
    /// Insights has a card for each.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Top_mid_and_adc_games_get_their_own_views()
    {
        var window = Window();
        Riot.KeyOf = id => Vm.Game.Champion(id)!.Key;
        Riot.TopGames = 4;
        Riot.AdcGames = 4;
        try
        {
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
            Vm.SelectedRiotRegion = Vm.RiotRegions.First(r => r.Region.Platform == "na1");
            Vm.RiotIdInput = "TBiggs#1414";
            MainWindowViewModel.FetchTimelinesInBackground = true;
            try
            {
                UiTestHost.Run(() => Vm.ConnectRiotCommand.ExecuteAsync(null));
                WaitFor(() => Vm.PlayerStats is not null && !Vm.IsRiotBusy);
                var rift = Vm.RiotHistory.Matches.Count(MainWindowViewModel.HasLanes);
                WaitFor(() => Vm.LaneReports.Count == rift && Vm.TimelinesPending == 0);
            }
            finally
            {
                MainWindowViewModel.FetchTimelinesInBackground = false;
            }
            Assert.That(Vm.LaneReports.Count(r => r.Duel is not null), Is.EqualTo(25), "21 mid games and 4 top");
            Assert.That(Vm.LaneReports.Count(r => r.Adc is not null), Is.EqualTo(4));

            // Mid: the lane duel and the plates, a roam to the dragon, your jungler's fight and the dragon, damage.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            var games = Vm.Games!;
            var midGame = games.Games[0];
            Assert.That(midGame.Me.ChampionName, Is.EqualTo("Ahri"));
            midGame.IsExpanded = true;
            WaitFor(() => midGame.HasTimeline);
            var mid = midGame.Timeline!;
            Assert.That((mid.IsDuel, mid.IsMid, mid.IsAdc), Is.EqualTo((true, true, false)));
            Assert.That(mid.DuelSummary, Is.EqualTo("Against Zed before 14:00: won 1, lost 1 · plates 2–1 · their tower fell first (13:00)."));
            Assert.That(mid.DuelKills.Select(k => (k.TimeText, k.Text)), Is.EqualTo(new[]
            {
                ("6:40", "You killed Zed · with a teammate's help"), ("8:00", "Zed killed you · with their jungler"),
            }));
            Assert.That(mid.Plates.Select(p => (p.TimeText, p.Text)), Is.EqualTo(new[] { ("5:00", "Plate: you"), ("5:30", "Plate: your team"), ("8:40", "Plate: Zed") }));
            Assert.That(mid.Stats.Single(t => t.Label == "Turret plates").Value, Is.EqualTo("2 taken · 1 lost"));
            Assert.That(mid.MidRoams.Select(r => (r.TimeText, r.Text)), Is.EqualTo(new[] { ("9:00–12:00", "1 objective · CS +1") }));
            Assert.That(mid.MidRoamSummary, Is.EqualTo("1 roam before 14:00, 1 with a takedown or an objective."));
            Assert.That(mid.JungleHelp.Select(h => (h.Label, h.TimeText, h.TeamText, h.WardsText)), Is.EqualTo(new[]
            {
                ("Fight with your jungler · 1 kill", "3:20", "Won", "You weren't there"), ("Dragon", "11:40", "Your team", "You were near"),
            }));
            UiTestHost.Settle(6);
            Assert.That(window.GetVisualDescendants().OfType<StackPanel>().Any(sp => sp.Name == "DuelGame" && sp.IsEffectivelyVisible), Is.True);
            Assert.That(window.GetVisualDescendants().OfType<StackPanel>().Any(sp => sp.Name == "MidGame" && sp.IsEffectivelyVisible), Is.True);
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "MidGame").BringIntoView();
            UiTestHost.Settle(6);
            Capture("83-games-mid");
            midGame.IsExpanded = false;

            // Top: three kills on Darius (alone, with a teammate, with your jungler), one death to him and their jungler.
            games.ChampionQuery = "garen";
            UiTestHost.Settle(4);
            var topGame = games.Games.First(g => g.Me.ChampionName == "Garen" && g.Match.Map == 11);
            topGame.IsExpanded = true;
            WaitFor(() => topGame.HasTimeline);
            var top = topGame.Timeline!;
            Assert.That((top.IsDuel, top.IsMid, top.IsAdc), Is.EqualTo((true, false, false)));
            Assert.That(top.DuelSummary, Is.EqualTo("Against Darius before 14:00: won 3, lost 1 · plates 1–2 · your tower fell first (13:20)."));
            Assert.That(top.DuelKills.Select(k => k.Text), Is.EqualTo(new[]
            {
                "You killed Darius · alone", "You killed Darius · with a teammate's help", "You killed Darius · with your jungler", "Darius killed you · with their jungler",
            }));
            Assert.That(top.Stats.Single(t => t.Label == "Solo kills").Value, Is.EqualTo("2 vs 1"));
            Assert.That(top.Stats.Select(t => t.Label), Does.Not.Contain("Share of team damage"), "top's picks were the duel and the plates");
            topGame.IsExpanded = false;

            // ADC: the pair, the items race, damage and time dead, gold on hand, deaths after 14:00.
            games.ChampionQuery = "jinx";
            UiTestHost.Settle(4);
            var adcGame = games.Games.First(g => g.Me.ChampionName == "Jinx" && g.Match.Map == 11);
            adcGame.IsExpanded = true;
            WaitFor(() => adcGame.HasTimeline);
            var adc = adcGame.Timeline!;
            Assert.That((adc.IsDuel, adc.IsMid, adc.IsAdc), Is.EqualTo((false, false, true)));
            Assert.That(adc.Stats.Select(t => t.Label), Is.EqualTo(new[]
            {
                "CS at 10", "Gold at 10", "Bottom lane gold at 10", "XP at 10", "CS at 15", "Gold at 15", "Bottom lane gold at 15", "XP at 15", "Level 6",
                "First legendary item", "Second legendary item", "Share of team damage", "Damage per 1,000 gold", "Time dead",
            }));
            Assert.That(adc.Stats.Single(t => t.Label == "First legendary item").Difference, Is.EqualTo("1:00 sooner"));
            Assert.That(adc.Stats.Single(t => t.Label == "Second legendary item").Difference, Is.EqualTo("1:00 later"));
            Assert.That(adc.Stats.Single(t => t.Label == "Share of team damage").Value, Is.EqualTo("32% vs 27%"));
            Assert.That(adc.Stats.Single(t => t.Label == "Time dead").Difference, Is.EqualTo("0:45 less"));
            Assert.That(adc.LateDeaths.Select(d => (d.TimeText, d.CauseText)), Is.EqualTo(new[]
            {
                ("16:40", "Caught alone"), ("21:40", "First of your team to die in a fight"), ("24:10", "Died in a fight, after a teammate"),
            }));
            Assert.That(adc.Trips.Select(t => (t.TimeText, t.GoldText)), Is.EqualTo(new[]
            {
                ("0:10", ""), ("8:00", "~1,346 g"), ("15:00", "~805 g"), ("20:00", "~1,490 g"), ("25:00", "~675 g"),
            }), "the starting items aren't a trip back");
            Assert.That(adc.TripGoldSummary, Is.EqualTo("Gold on hand at a trip to the shop: about 1,079 on average; 0 of 4 with 1,500 or more."));
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Assert.That(window.GetVisualDescendants().OfType<StackPanel>().Any(sp => sp.Name == "AdcGame" && sp.IsEffectivelyVisible), Is.True);
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "AdcGame" && sp.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(6);
            Capture("84-games-adc");
            games.ChampionQuery = "";

            // The Roles page: a card for each role, shown with the role picked.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.RoleInsights));
            var insights = Vm.RoleInsights!;
            insights.SetRoleCommand.Execute(insights.RoleOptions.First(o => Equals(o.Value, Position.Top)));
            WaitFor(() => insights.HasTop);
            Assert.That((insights.ShowMid, insights.ShowAdc), Is.EqualTo((false, false)), "one role at a time with the filter on");
            Assert.That(insights.TopCoverageText, Is.EqualTo("From 4 top games, 4 of them with timelines."));
            Assert.That(insights.TopTiles.Select(t => t.Label), Is.EqualTo(new[] { "Lane duel", "Their jungler", "Solo kills", "Turret plates", "First tower in your lane" }));
            Assert.That(insights.TopTiles[0].Value, Is.EqualTo("3.0–1.0"));
            Assert.That(insights.TopDuelBars.Select(b => b.Value), Is.EqualTo(new[] { 4.0, 4.0, 4.0, 0.0, 4.0, 0.0 }));
            Assert.That(insights.TopText, Is.EqualTo("Before 14:00 you kill your opponent 3.0 times a game and die to them 1.0; 33% of your kills are alone."));
            UiTestHost.Settle(6);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsTop" && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("85-insights-top");

            insights.SetRoleCommand.Execute(insights.RoleOptions.First(o => Equals(o.Value, Position.Middle)));
            WaitFor(() => insights.HasMid);
            Assert.That(insights.MidTiles.Select(t => t.Label), Is.EqualTo(new[]
            {
                "Lane duel", "Their jungler", "Turret plates", "First tower in your lane", "Roams", "CS on a roam", "Your team's early objectives", "Your jungler's fights",
                "Share of team damage", "Damage per 1,000 gold",
            }));
            Assert.That(insights.MidRoamBars.Select(b => b.Value), Is.EqualTo(new[] { 21.0, 0.0, 0.0 }));
            UiTestHost.Settle(6);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsMid" && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("86-insights-mid");

            insights.SetRoleCommand.Execute(insights.RoleOptions.First(o => Equals(o.Value, Position.Bottom)));
            WaitFor(() => insights.HasAdc);
            Assert.That(insights.AdcTiles.Select(t => t.Label), Is.EqualTo(new[]
            {
                "Bottom lane gold at 15", "First legendary item", "Gold on hand at the shop", "Share of team damage", "Damage per 1,000 gold", "Time dead", "Deaths after 14:00",
            }));
            Assert.That(insights.AdcDeathBars.Select(b => b.Value), Is.EqualTo(new[] { 4.0, 4.0, 4.0 }));
            Assert.That(insights.AdcText, Is.EqualTo("After 14:00 you die 3.0 times a game: 33% as the first of your team in a fight, 33% caught alone."));
            UiTestHost.Settle(6);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsAdc" && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("87-insights-adc");
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);
        }
        finally
        {
            Riot.TopGames = 0;
            Riot.AdcGames = 0;
            if (Vm.HasRiotAccount)
            {
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
                var removing = Vm.RemoveRiotCommand.ExecuteAsync(null);
                WaitFor(() => Vm.Dialog is not null);
                Vm.Dialog!.ConfirmCommand.Execute(null);
                UiTestHost.Run(() => removing);
            }
            // A later test in this process connects the same account and expects only its own suggestions.
            Vm.ClearNotificationsCommand.Execute(null);
            UiTestHost.Services.GetRequiredService<PreferencesStore>().Set<List<string>>("suggestions.seen", []);
            CloseWindow(window);
        }
    }

    /// <summary>
    /// Android: a long press's menu is Material's modal bottom sheet (no close button: back or a tap outside closes it),
    /// and system back closes what's on top (the sheet, More, the search palette), then goes back a page, and on the
    /// first page is left to Android (which leaves the app).
    /// </summary>
    [AvaloniaTest, Order(59)]
    public void Android_back_closes_sheets_then_goes_back()
    {
        Window();
        CloseWindow(_window);
        _window = null;
        DeviceInfo.IsTouch = true;
        DeviceInfo.IsAndroid = true;
        var view = new MainView { DataContext = Vm };
        var window = new Window { Content = view, Width = 412, Height = 915 };
        window.Show();
        try
        {
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            UiTestHost.Settle(20);
            Assert.That(view.Classes, Does.Contain("android"));
            Assert.That(Vm.Layout, Is.EqualTo(ShellLayout.Compact));
            bool Back()
            {
                var args = new RoutedEventArgs(TopLevel.BackRequestedEvent);
                window.RaiseEvent(args);
                UiTestHost.Settle(4);
                return args.Handled;
            }

            var host = view.FindControl<ActionSheetView>("ActionSheetHost")!;
            var card = view.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("rostercard") && b.IsEffectivelyVisible);
            using (var touch = UiTestHost.TouchBegin(window, card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), window)!.Value, hold: true))
            {
                Dispatcher.UIThread.RunJobs();
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                Dispatcher.UIThread.MainLoop(cts.Token);
                window.TouchEnd(touch, card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), window)!.Value);
            }
            UiTestHost.Settle(6);
            Assert.That(host.IsVisible, Is.True, "a long press opens the sheet");
            Assert.That(host.Classes, Does.Contain("android"), "Material's bottom sheet");
            Assert.That(host.FindControl<Button>("CloseSheet")!.IsEffectivelyVisible, Is.False, "no close button on Android");
            Assert.That(host.FindControl<Border>("Handle")!.IsEffectivelyVisible, Is.True, "a drag handle");
            window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "android-phone-action-sheet.png"));
            Assert.That(Back(), Is.True);
            Assert.That(host.IsVisible, Is.False, "back closes the sheet");

            Vm.ToggleMoreCommand.Execute(null);
            UiTestHost.Settle(3);
            Assert.That(Back(), Is.True);
            Assert.That(Vm.IsMoreOpen, Is.False, "back closes More");

            Vm.OpenPaletteCommand.Execute(null);
            UiTestHost.Settle(3);
            Assert.That(view.FindControl<Border>("PaletteCard")!.CornerRadius, Is.EqualTo(new CornerRadius(28)), "Material's search shape");
            Assert.That(Back(), Is.True);
            Assert.That(Vm.Palette.IsOpen, Is.False, "back closes search");

            // Bottom sheets are Material's: 28 dp corners and a handle, closed by back, a swipe or the scrim (no close button).
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Champions));
            UiTestHost.Settle(6);
            var filters = view.GetLogicalDescendants().OfType<Sheet>().First(s => s.Name == "FiltersSheet" && s.IsEffectivelyVisible);
            filters.IsOpen = true;
            UiTestHost.Settle(4);
            var sheetCard = view.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("sheetcard") && b.IsEffectivelyVisible);
            Assert.That(sheetCard.CornerRadius, Is.EqualTo(new CornerRadius(28, 28, 0, 0)));
            Assert.That(sheetCard.GetVisualDescendants().OfType<Button>().Any(b => b.Classes.Contains("sheetclose") && b.IsEffectivelyVisible), Is.False, "no close button");
            Assert.That(Back(), Is.True);
            Assert.That(filters.IsOpen, Is.False, "back closes the sheet");

            // Toasts are snackbars: no icon, small corners.
            Vm.ShowToast("Saved");
            UiTestHost.Settle(3);
            var toast = view.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("toast"));
            Assert.That((toast.CornerRadius, toast.BorderThickness), Is.EqualTo((new CornerRadius(4), new Thickness(0))));
            Assert.That(toast.GetVisualDescendants().OfType<LucideIcon>().First(i => i.Classes.Contains("toasticon")).IsVisible, Is.False);
            window.CaptureRenderedFrame()?.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "devices", "android-phone-snackbar.png"));
            Vm.Toasts.Clear();
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
            Assert.That(Vm.Settings!.SystemThemeText, Is.EqualTo("Match system"), "Android's wording for following the system theme");
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            UiTestHost.Settle(3);

            Vm.OpenChampion("Ahri", ChampionTab.Builds);
            UiTestHost.Settle(6);
            Assert.That(Back(), Is.True);
            Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Rosters), "back goes back a page");
            Assert.That(Vm.CurrentPage, Is.InstanceOf<RostersViewModel>());
            Assert.That(Vm.CanGoBack, Is.False);
            Assert.That(Back(), Is.False, "on the first page Android handles back (leaves the app)");
        }
        finally
        {
            CloseWindow(window);
            DeviceInfo.IsTouch = false;
            DeviceInfo.IsAndroid = false;
            Vm.SyncSelectionInNavigation();
        }
    }

    /// <summary>
    /// Share codes: a roster gets a code (and QR code) that the other device enters to add it, once; the code expires; a
    /// whole backup goes the same way and asks before replacing everything; a scanned QR code's link opens the code.
    /// </summary>
    private static FakeRiot Riot => (FakeRiot)UiTestHost.Services.GetRequiredService<IRiotService>();

    /// <summary>The made-up account's Solo/Duo rank after <see cref="PlayTwoMoreGames"/>: promoted from Gold II, 64 LP.</summary>
    private static readonly RiotRank Promoted = new("RANKED_SOLO_5x5", "GOLD", "I", 12, 43, 33);

    /// <summary>
    /// Connects the made-up account (<see cref="FakeRiot"/>) on a clean slate: no notifications, no suggestions seen. Each
    /// My history test connects its own and removes it after (<see cref="RemoveTestAccount"/>), so they run in any order.
    /// </summary>
    private void ConnectTestAccount()
    {
        Riot.KeyOf = id => Vm.Game.Champion(id)!.Key;
        Vm.ClearNotificationsCommand.Execute(null);
        UiTestHost.Services.GetRequiredService<PreferencesStore>().Set<List<string>>("suggestions.seen", []);
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        Vm.SelectedRiotRegion = Vm.RiotRegions.First(r => r.Region.Platform == "na1");
        Vm.RiotIdInput = "TBiggs#1414";
        UiTestHost.Run(() => Vm.ConnectRiotCommand.ExecuteAsync(null));
        WaitFor(() => Vm.PlayerStats is not null && !Vm.IsRiotBusy);
    }

    [AvaloniaTest]
    public void A_refresh_with_the_same_games_rebuilds_nothing()
    {
        var account = new RiotAccount("na1", FakeRiot.Puuid, "TBiggs", "1414");
        var riot = new FakeRiot { KeyOf = _ => 103 };
        var history = UiTestHost.Run(() => riot.GetHistoryAsync(account, false, null, CancellationToken.None));
        // The saved-game reader hands back the same game objects for unchanged files; the check time and errors don't count.
        var again = history with { CheckedAt = DateTimeOffset.Now.AddMinutes(5), Pending = 0, Error = "Rate limited", Ranks = history.Ranks.ToList() };
        Assert.That(MainWindowViewModel.SameGames(history, again), Is.True);
        Assert.That(MainWindowViewModel.SameGames(history, history with { Matches = history.Matches.Skip(1).ToList() }), Is.False, "a game more or less");
        Assert.That(MainWindowViewModel.SameGames(history, history with { Matches = history.Matches.Select(m => m with { }).ToList() }), Is.False, "a game file read again");
        Assert.That(MainWindowViewModel.SameGames(history, history with { Ranks = [history.Ranks[0] with { Lp = history.Ranks[0].Lp + 1 }, .. history.Ranks.Skip(1)] }), Is.False, "LP moved");
    }

    /// <summary>Two wins since the made-up month, and the promotion they brought (Gold II, 64 LP → Gold I, 12 LP), seen on a refresh.</summary>
    private void PlayTwoMoreGames()
    {
        Riot.NewerGames = 2;
        Riot.Solo = Promoted;
        UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
    }

    /// <summary>Removes the made-up account (and what it left), and sets the fake back as the next test expects it.</summary>
    private void RemoveTestAccount()
    {
        Riot.NewerGames = Riot.SupportGames = Riot.JungleGames = Riot.TopGames = Riot.AdcGames = 0;
        Riot.FailWith = null;
        Riot.Solo = new RiotRank("RANKED_SOLO_5x5", "GOLD", "II", 64, 41, 33);
        Riot.TimelineGate?.TrySetResult();
        Riot.TimelineGate = null;
        MainWindowViewModel.FetchTimelinesInBackground = false;
        if (Vm.HasRiotAccount)
        {
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
            var removing = Vm.RemoveRiotCommand.ExecuteAsync(null);
            WaitFor(() => Vm.Dialog is not null);
            Vm.Dialog!.ConfirmCommand.Execute(null);
            UiTestHost.Run(() => removing);
        }
        Vm.ClearNotificationsCommand.Execute(null);
        UiTestHost.Services.GetRequiredService<PreferencesStore>().Set<List<string>>("suggestions.seen", []);
        Vm.Toasts.Clear();
    }

    /// <summary>
    /// Connecting a Riot account (Settings): your record on the champion page and its Meta tab, the roster cards and
    /// suggestions, Counter Picks and the Draft, builds from your games; a backup carries the account, removing it clears it.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Riot_account_fills_in_your_games()
    {
        try
        {
            var window = Window();
            Riot.KeyOf = id => Vm.Game.Champion(id)!.Key;
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
            Assert.That(Vm.RiotSupported, Is.True);
            Assert.That(Vm.HasRiotAccount, Is.False);

            // A Riot ID needs its tag; an unknown one says so under the box.
            Vm.RiotIdInput = "TBiggs";
            UiTestHost.Run(() => Vm.ConnectRiotCommand.ExecuteAsync(null));
            Assert.That(Vm.RiotConnectError, Does.Contain("Name#TAG"));
            Vm.RiotIdInput = "Nobody#000";
            UiTestHost.Run(() => Vm.ConnectRiotCommand.ExecuteAsync(null));
            Assert.That(Vm.RiotConnectError, Does.StartWith("No Riot account is called Nobody#000"));
            Assert.That(Vm.HasRiotAccount, Is.False);

            Vm.SelectedRiotRegion = Vm.RiotRegions.First(r => r.Region.Platform == "na1");
            Vm.RiotIdInput = "TBiggs#1414";
            UiTestHost.Run(() => Vm.ConnectRiotCommand.ExecuteAsync(null));
            WaitFor(() => Vm.PlayerStats is not null && !Vm.IsRiotBusy);
            Assert.That(Vm.RiotAccountText, Is.EqualTo("TBiggs#1414 · North America"));
            Assert.That(Vm.RiotRankText, Is.EqualTo("Solo/Duo: Gold II, 64 LP · Flex: Silver I, 12 LP"));
            Assert.That(Vm.RiotGamesText, Does.StartWith("21 Summoner's Rift games · 5 ARAM games · updated"));
            Assert.That(Vm.RiotError, Is.Null);

            // A failed refresh says why once it's done (the line was hidden while busy and stayed hidden).
            Riot.FailWith = "Riot lookups aren't available right now. Try again later.";
            var changed = new List<string?>();
            Vm.PropertyChanged += Track;
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            Vm.PropertyChanged -= Track;
            Assert.That(Vm.RiotError, Is.EqualTo("Riot lookups aren't available right now. Try again later."));
            Assert.That(changed, Does.Contain(nameof(Vm.RiotError)), "the card is told to show it");
            Riot.FailWith = null;
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            Assert.That(Vm.RiotError, Is.Null);
            void Track(object? _, System.ComponentModel.PropertyChangedEventArgs e) { if (!Vm.IsRiotBusy) changed.Add(e.PropertyName); }
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            window.GetVisualDescendants().OfType<Control>().First(b => b.Name == "RiotCard" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(5);
            Capture("59-settings-riot-account");

            // The champion page: Rift and ARAM apart, mastery, and the lane record on Matchups.
            Vm.OpenChampion("Ahri", ChampionTab.Matchups);
            UiTestHost.Settle(30);
            var page = (ChampionDetailViewModel)Vm.CurrentPage!;
            WaitFor(() => page.HasPlayerStats);
            Assert.That(page.RiftText, Is.EqualTo("12 games · 8W 4L · 67% · " + page.RiftText.Split(" · ")[3]));
            Assert.That(page.AramText, Does.StartWith("2 games · 1W 1L · 50%"));
            Assert.That(page.MasteryText, Is.EqualTo("Mastery 21 · 245,310 points"));
            page.Matchups.SelectedRole = null;
            Assert.That(page.Matchups.HasPlayerVersus, Is.True);
            Assert.That(page.Matchups.PlayerVersus.Select(v => (v.Name, v.RecordText)).Take(3),
                Is.EqualTo(new[] { ("Zed", "4W 1L"), ("Katarina", "0W 2L"), ("Syndra", "2W 0L") }));
            Assert.That(page.Matchups.PlayerVersusText, Is.EqualTo("From your 12 games on Summoner's Rift"));
            Capture("60-champion-your-games");

            // The Meta tab: your win rate, CS a minute or KDA on the champion over your games, against your average on every champion.
            var yours = page.Meta;
            WaitFor(() => yours.HasYourGames);
            Assert.That(yours.YourGamesTitle, Is.EqualTo("YOUR GAMES ON AHRI"));
            // Your record and the range your win rate is likely in.
            Assert.That(yours.YourRecordText, Does.StartWith("Your record: "));
            Assert.That(yours.YourRangeText, Does.StartWith("Likely ").Or.StartWith("One game"));
            Assert.That(yours.YourRangeLow, Is.LessThanOrEqualTo(yours.YourWinRate));
            Assert.That(yours.YourRangeHigh, Is.GreaterThanOrEqualTo(yours.YourWinRate));
            Assert.That(yours.YourGames.Stats.Select(x => x.Label), Is.EqualTo(new[] { "Win rate", "CS/min", "KDA" }));
            var me = Vm.RiotAccount!.Puuid;
            var riftGames = Vm.RiotHistory.Matches.Where(m => !m.Remake && RiotQueues.ModeOf(m.Queue) == RiotGameMode.Rift && m.Player(me) is not null)
                .Select(m => (m, m.Player(me)!)).ToList();
            var ahriGames = riftGames.Where(g => g.Item2.Champion == Game.Champion("Ahri")!.Key).ToList();
            Assert.That(yours.YourGames.Points, Has.Count.EqualTo(12), "the 12 Rift games");
            Assert.That(yours.YourGames.Points[^1].Y, Is.EqualTo(StatTrends.Of(TrendStat.WinRate, ahriGames.OrderBy(g => g.m.Start).TakeLast(10).ToList())));
            Assert.That(yours.YourGames.AverageValue, Is.EqualTo(StatTrends.Of(TrendStat.WinRate, riftGames)).Within(1e-9), "every champion's");
            Assert.That(yours.YourGames.Text, Does.StartWith("Last 10 games on Ahri: ").And.Contain("win rate"));
            yours.YourGames.SelectStatCommand.Execute(yours.YourGames.Stats[2]);
            Assert.That(yours.YourGames.Text, Does.Contain(" KDA"));
            Assert.That(Vm.Preferences.Get("champion.trend.stat", TrendStat.WinRate), Is.EqualTo(TrendStat.Kda), "remembered");
            page.IsMetaTab = true;
            UiTestHost.Settle(10);
            var yourCard = window.GetVisualDescendants().OfType<Border>().First(b => b.Name is "MetaYourGames" or "MetaYourGamesAlone" && b.IsEffectivelyVisible);
            yourCard.BringIntoView();
            UiTestHost.Settle(10);
            Capture("60b-champion-your-games-trend");
            yours.YourGames.SelectStatCommand.Execute(yours.YourGames.Stats[0]);
            page.IsMatchupsTab = true;

            // The roster cards: your games in the group's role.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
            UiTestHost.Settle(10);
            var ahri = Vm.Rosters!.Groups.First(g => g.Role == Position.Middle).Entries.First(e => e.ChampionId == "Ahri");
            Assert.That(ahri.HasPlayerStat, Is.True);
            Assert.That(ahri.PlayerStatText, Is.EqualTo("12"));
            Assert.That(ahri.PlayerStatTip, Does.StartWith("Your games as Ahri in Middle: 12 games"));

            // Suggested from your games: played (3+ Rift games) first, then high mastery; never champions already in the roster.
            var rosters = Vm.Rosters!;
            Assert.That(rosters.Suggestions.Select(x => (x.Champion.Id, x.Text)), Is.EqualTo(new[] { ("Viktor", "3 games · 67%"), ("Lux", "Mastery 12") }));
            Capture("61-rosters-suggested-from-your-games");
            rosters.Suggestions[1].DismissCommand.Execute(null);
            Assert.That(rosters.Suggestions.Select(x => x.Champion.Id), Is.EqualTo(new[] { "Viktor" }), "dismissed for good");
            UiTestHost.Run(() => rosters.Suggestions[0].AddCommand.ExecuteAsync(null));
            Assert.That(rosters.Groups.First(g => g.Role == Position.Middle).Entries.Any(e => e.ChampionId == "Viktor"), Is.True, "added to the role he's played in");
            Assert.That(rosters.HasSuggestions, Is.False);
            var middleGroup = rosters.Groups.First(g => g.Role == Position.Middle);
            UiTestHost.Run(() => middleGroup.RemoveAsync(middleGroup.Entries.First(e => e.ChampionId == "Viktor"), toast: false));
            UiTestHost.Services.GetRequiredService<PreferencesStore>().Set<List<string>>("rosters.suggestions.dismissed", []);

            // Counter Picks: your record with each suggestion against the enemies entered.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Counters));
            var counters = Vm.Counters!;
            counters.ClearEnemiesCommand.Execute(null);
            counters.AddEnemyCommand.Execute(counters.Picker.Find("Zed")!);
            var vsZed = counters.Strong.Concat(counters.Risky).Concat(counters.Neutral).First(r => r.Champion.Id == "Ahri");
            Assert.That(vsZed.YourText, Is.EqualTo("You: 4W 1L vs these"));
            Assert.That(vsZed.YourTip, Does.EndWith("vs Zed: 4W 1L"));
            counters.ClearEnemiesCommand.Execute(null);

            // Draft: your record in the role with each of your options.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Draft));
            var draft = Vm.Draft!;
            WaitFor(() => draft.HasMeta);
            draft.NewDraftCommand.Execute(null);
            draft.IsBlue = true;
            draft.SeatNumber = 1;
            draft.SelectedGroup = draft.Groups.First(g => g.Role == Position.Middle);
            WaitFor(() => draft.Options.Any(o => o.Champion.Id == "Ahri"));
            Assert.That(draft.Options.First(o => o.Champion.Id == "Ahri").YourText, Is.EqualTo("You: 8W 4L in Middle"));
            Assert.That(draft.Options.Where(o => o.Champion.Id is not ("Ahri" or "Orianna" or "Syndra" or "Viktor")).All(o => !o.HasYourText), Is.True, "only champions you've played");

            // A champion's Builds tab: what you built in your games, saved as a build in one click.
            Vm.OpenChampion("Ahri", ChampionTab.Builds);
            UiTestHost.Settle(20);
            var ahriPage = (ChampionDetailViewModel)Vm.CurrentPage!;
            WaitFor(() => ahriPage.HasPlayedBuilds);
            var played = ahriPage.PlayedBuilds[0];
            Assert.That(played.Items.Count, Is.EqualTo(4), "Luden's, Sorcerer's Shoes, Rabadon's, Void Staff");
            var buildCount = ahriPage.Builds.Count;
            UiTestHost.Run(() => played.SaveCommand.ExecuteAsync(null));
            Assert.That(ahriPage.Builds, Has.Count.EqualTo(buildCount + 1));
            Assert.That(ahriPage.SelectedBuild!.Name, Does.StartWith("From your games ("));
            Assert.That(ahriPage.SelectedBuild.Model.Runes.PrimaryPerks[0], Is.EqualTo(8112));
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("66-builds-from-your-games");
            // Builds → Runes: what each rune did itself in your games on Ahri, Rift and ARAM apart, the page's runes marked.
            ahriPage.SelectedBuild.EditorTab = 0;
            var yourRunes = ahriPage.YourRunes;
            Assert.That((yourRunes.HasGames, yourRunes.HasBothModes, yourRunes.IsAram), Is.EqualTo((true, true, false)));
            var electrocute = yourRunes.Runes[0];
            Assert.That((electrocute.Name, electrocute.IsKeystone, electrocute.IsInBuild), Is.EqualTo(("Electrocute", true, true)), "the keystone first, on the page");
            Assert.That(electrocute.Lines.Single().Label, Is.EqualTo("Total Damage Dealt"));
            Assert.That(electrocute.Lines.Single().PerMinuteText, Does.EndWith(" a minute"));
            Assert.That(yourRunes.Runes.Single(r => r.Name == "Magical Footwear").Lines.Single().PerGameText, Does.Match(@"^10:0\d$"), "a time, averaged as one");
            Assert.That(yourRunes.Caption, Does.Contain("Summoner's Rift games on Ahri"));
            yourRunes.IsAram = true;
            Assert.That(yourRunes.Caption, Does.Contain("ARAM games on Ahri"));
            yourRunes.IsAram = false;
            UiTestHost.Settle(10);
            var yourRunesPanel = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "YourRunes" && b.IsEffectivelyVisible);
            yourRunesPanel.BringIntoView();
            UiTestHost.Settle(10);
            Capture("66b-your-runes");
            UiTestHost.Run(() => Vm.Repository.DeleteBuildAsync(ahriPage.SelectedBuild.Model.Id));
            // A backup now carries the account, its LP history and goals (restored after removing, below).
            var backups = UiTestHost.Services.GetRequiredService<BackupService>();
            var riotId = Vm.RiotAccount!.RiotId;
            var checks = Vm.RankSnapshots.Count;
            var goals = Vm.GoalViewModels().Count;
            using var backupStream = new MemoryStream();
            UiTestHost.Run(() => backups.ExportAsync(backupStream, "16.23.1"));
            Assert.That(checks, Is.GreaterThan(0));

            // Remove: asks, then everything of it goes.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
            var clearsBefore = Riot.Clears; // earlier tests in this process may have removed an account
            var removing = Vm.RemoveRiotCommand.ExecuteAsync(null);
            WaitFor(() => Vm.Dialog is not null);
            Assert.That(Vm.Dialog!.Title, Is.EqualTo("Remove your Riot account?"));
            Vm.Dialog.ConfirmCommand.Execute(null);
            UiTestHost.Run(() => removing);
            Assert.That((Vm.HasRiotAccount, Vm.PlayerStats), Is.EqualTo((false, (PlayerStatsIndex?)null)));
            Assert.That(Riot.Clears, Is.EqualTo(clearsBefore + 1));
            Assert.That(ahri.HasPlayerStat, Is.False);
            Assert.That(Vm.Games!.HasAccount, Is.False);
            Assert.That(UiTestHost.Services.GetRequiredService<PreferencesStore>().Get<RiotAccount?>("riot.account", null), Is.Null);
            Assert.That(Vm.RankSnapshots, Is.Empty);
            Assert.That(UiTestHost.Services.GetRequiredService<PreferencesStore>().Get("riot.rankHistory", new List<RosterControl.Core.Rules.RankSnapshot>()), Is.Empty, "the LP history goes too");

            // Restoring the backup brings them back (Riot only gives the current rank, so the history couldn't be fetched).
            backupStream.Position = 0;
            var backup = UiTestHost.Run(() => BackupService.ReadAsync(backupStream));
            var restoring = Vm.Settings!.ImportBackupAsync(backup, "The backup");
            WaitFor(() => Vm.Dialog is not null);
            Assert.That(Vm.Dialog!.Message, Does.EndWith($"It also has My history, which replaces this device's: the Riot account {riotId}, LP history points: {checks}, goals: {goals}."));
            Vm.Dialog.ConfirmCommand.Execute(null);
            UiTestHost.Run(() => restoring);
            Assert.That((Vm.HasRiotAccount, Vm.RiotAccount?.RiotId, Vm.RankSnapshots.Count, Vm.GoalViewModels().Count), Is.EqualTo((true, riotId, checks, goals)));
            Assert.That(Riot.Clears, Is.EqualTo(clearsBefore + 1), "nothing to clear: no other account was linked");

            // Leave no account for the tests after this one.
            var removingAgain = Vm.RemoveRiotCommand.ExecuteAsync(null);
            WaitFor(() => Vm.Dialog is not null);
            Vm.Dialog!.ConfirmCommand.Execute(null);
            UiTestHost.Run(() => removingAgain);
            Assert.That(Vm.HasRiotAccount, Is.False);
        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// Match history: every game with filters and pages, a game's scoreboard (and its bars) and timeline, the calendar,
    /// and the page at phone, Duo, iPad and Android sizes.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Match_history_lists_your_games_with_scoreboards()
    {
        var window = Window();
        ConnectTestAccount();
        try
        {
            // Connecting also reads the saved games again two seconds later, which rebuilds the rows: let that happen
            // first, so the game opened below is the one shown.
            var connected = Vm.PlayerStats;
            WaitFor(() => Vm.PlayerStats is { } stats && stats != connected && !Vm.IsRiotBusy, 400);
            // Games: every game, newest first, with a summary; filters; a row opens the scoreboard.
            Assert.That(window.GetVisualDescendants().OfType<RadioButton>().First(b => b.Name == "NavGames").IsVisible, Is.True, "in the sidebar once connected");
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            var games = Vm.Games!;
            // Art that's missing (Data Dragon has no "centered" image for Fiddlesticks) falls back to the other one, even
            // when the fallback arrives after the source, as bindings set them.
            var art = new AssetImage { DecodeWidth = 96 };
            art.Source = AssetUrls.ChampionCentered("NoSuchChampion");
            art.FallbackSource = AssetUrls.ChampionSquare(Game.Version, Game.Champion("Ahri")!.ImageFile);
            for (var i = 0; i < 150 && !art.HasImage; i++) { UiTestHost.Settle(1); Thread.Sleep(40); }
            Assert.That(art.HasImage, Is.True, "fallback shown");
            UiTestHost.Settle(2); // the rest of the page after the first few games
            Assert.That(games.Games, Has.Count.EqualTo(26));
            Assert.That(games.CountText, Is.EqualTo("26 games"));
            Assert.That(games.Games[0].Me.ChampionName, Is.EqualTo("Ahri"));
            Assert.That(games.Games[0].ResultText, Is.EqualTo("Victory"));
            Assert.That(games.Games[0].OpponentText, Is.EqualTo("vs Zed"));
            Assert.That(games.Games[0].Me.Items.Count(i => !i.IsEmpty), Is.EqualTo(5), "four items and the trinket; empty slots stay as gaps");
            Assert.That(games.Games[0].Me.Spells.Select(sp => sp.Name), Is.EqualTo(new[] { "Flash", "Ignite" }));
            Assert.That(games.Games[0].Me.Keystone!.Name, Is.EqualTo("Electrocute"));
            Assert.That(games.TopChampions[0].Name, Is.EqualTo("Ahri"));
            // Opened (an earlier test in the same run may have left it open: the page is kept)
            if (!games.Games[0].IsExpanded) games.Games[0].ToggleCommand.Execute(null);
            Assert.That(games.Games[0].Teams.Select(t => t.Players.Count), Is.EqualTo(new[] { 5, 5 }));
            Assert.That(games.Games[0].Teams[0].IsYours, Is.True, "your team first");
            Assert.That(games.Games[0].Teams[0].Players.Single(p => p.IsYou).RiotId, Is.EqualTo("TBiggs#1414"));
            Assert.That(games.Games[0].Teams[1].Players.Select(p => p.RiotId), Does.Contain("Opponent#NA1"));
            Assert.That(games.Games[0].Teams[0].Bans.Select(b => b.Name), Is.EqualTo(new[] { "Zed", "Yasuo" }));
            // The scoreboard as bars: damage to champions (or gold, or vision) for all ten, your team first in its result's colour.
            var opened = games.Games[0];
            Assert.That(opened.ScoreBars, Has.Count.EqualTo(10));
            Assert.That(opened.ScoreBars.Select((b, i) => b.GroupStart ? i : -1).Where(i => i >= 0), Is.EqualTo(new[] { 0, 5 }), "a gap between the teams");
            Assert.That(opened.ScoreBars.Single(b => b.Strong).Label, Is.EqualTo("Ahri (you)"));
            Assert.That(opened.ScoreBars.Take(5).Select(b => b.ColorHex).Distinct(), Is.EqualTo(new[] { Palette.Good }), "your team won");
            Assert.That(opened.ScoreBars.Skip(5).Select(b => b.ColorHex).Distinct(), Is.EqualTo(new[] { Palette.Bad }));
            Assert.That(opened.ScoreBars.Single(b => b.Strong).Value, Is.EqualTo(opened.Me.Player.Damage));
            Assert.That(opened.ScoreText, Does.StartWith($"Yours: {opened.Me.Player.Damage:N0} damage to champions, "));
            opened.SetScoreStatCommand.Execute("Vision");
            Assert.That((opened.ScoreByVision, opened.ScoreBars.Single(b => b.Strong).Value), Is.EqualTo((true, (double)opened.Me.Player.Vision)));
            Assert.That(opened.ScoreText, Does.Contain(" vision score, "));
            // Runes: each player's runes with their own numbers, yours against your average a minute on Ahri.
            Assert.That(opened.HasRuneNumbers, Is.True);
            opened.SetScoreStatCommand.Execute("Runes");
            Assert.That((opened.ScoreByRunes, opened.ShowScoreBars, opened.RuneLines.Count), Is.EqualTo((true, false, 10)));
            Assert.That(opened.RuneLines.Select((l, i) => l.TeamStart ? i : -1).Where(i => i >= 0), Is.EqualTo(new[] { 5 }), "a gap before the other team");
            var myRunes = opened.RuneLines.Single(l => l.Player.IsYou);
            Assert.That(myRunes.Runes[0].ValueText, Is.EqualTo(opened.Me.Player.Runes!.Vars![0][0].ToString("N0", L.Culture)));
            Assert.That(myRunes.Runes[0].Tip, Does.StartWith("Electrocute\nTotal Damage Dealt: "));
            Assert.That(myRunes.Runes[0].Trend, Is.Not.Null, "compared with your average on Ahri");
            UiTestHost.Settle(10);
            UiTestHost.Settle(2); // the opened game's details are built on the next layout pass
            window.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Name == "GameRunes" && c.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            Capture("67b-game-runes");
            opened.SetScoreStatCommand.Execute("Damage");
            UiTestHost.Settle(10);
            var scoreChart = window.GetVisualDescendants().OfType<RowBarChart>().First(c => c.Name == "ScoreChart" && c.IsEffectivelyVisible);
            scoreChart.BringIntoView();
            UiTestHost.Settle(10);
            var myRow = opened.ScoreBars.ToList().FindIndex(b => b.Strong);
            // Under load the scroll from BringIntoView can still be settling: move again until the chart sees the pointer.
            for (var i = 0; i < 20 && scoreChart.HoverIndex != myRow; i++)
            {
                window.MouseMove(new Point(2, 2));
                window.MouseMove(scoreChart.TranslatePoint(new Point(scoreChart.Bounds.Width / 2, myRow * 24 + 12), window)!.Value);
                UiTestHost.Settle(2);
                if (scoreChart.HoverIndex != myRow) Thread.Sleep(50);
            }
            Assert.That(scoreChart.HoverIndex, Is.EqualTo(myRow), "your row");
            Capture("62c-games-scoreboard-bars");
            window.MouseMove(new Point(2, 2));
            if (opened.HasBreakdowns)
            {
                window.GetVisualDescendants().OfType<StackPanel>().First(p => p.Name == "GameBreakdowns" && p.IsEffectivelyVisible).BringIntoView();
                UiTestHost.Settle(8);
                Capture("62d-games-in-parts");
            }

            // Opening a game fetches its timeline (once): the lane at 10 and 15 minutes, the gold lead, skill order and items.
            WaitFor(() => games.Games[0].HasTimeline);
            var timelinesFetched = Riot.TimelineRequests; // earlier tests in this process may have fetched some
            var timeline = games.Games[0].Timeline!;
            Assert.That(timeline.Stats.Select(t => t.Label), Is.EqualTo(new[]
            {
                "CS at 10", "Gold at 10", "XP at 10", "CS at 15", "Gold at 15", "XP at 15", "Level 6", "Turret plates", "Share of team damage", "Damage per 1,000 gold",
            }));
            Assert.That(timeline.Stats[0].Value, Is.EqualTo("73 vs 70"));
            Assert.That(timeline.Stats[0].Difference, Is.EqualTo("+3"));
            // Each "you vs them" tile has a lead bar; level 6 sooner is ahead.
            Assert.That((timeline.Stats[0].HasBar, timeline.Stats[0].Mine, timeline.Stats[0].Theirs), Is.EqualTo((true, 73.0, 70.0)));
            var six = timeline.Stats.Single(t => t.Label == "Level 6");
            Assert.That(six.LowerIsBetter, Is.True);
            Assert.That(Math.Sign(LeadBar.Lead(six.Mine, six.Theirs, lowerIsBetter: true)), Is.EqualTo(six.Difference.EndsWith("sooner") ? 1 : six.Difference.EndsWith("later") ? -1 : 0));
            // Your damage, damage taken, CS and healing, each split into its parts.
            Assert.That(games.Games[0].Breakdowns.Select(b => b.Title), Is.SubsetOf(new[] { "Damage to champions", "Damage coming at you", "CS", "Healing and shields" }));
            Assert.That(timeline.ChartTitle, Is.EqualTo("Gold lead over Zed"));
            Assert.That(timeline.GoldPoints, Has.Count.EqualTo(26));
            Assert.That(string.Concat(timeline.Skills.Select(k => k.Letter)), Is.EqualTo("QWEQQRQWQWRWWEEREE"));
            Assert.That(timeline.Trips.Select(t => (t.TimeText, t.Items.Count)), Is.EqualTo(new[] { ("0:10", 1), ("8:00", 2), ("15:00", 1), ("20:00", 1), ("25:00", 1) }),
                "potions (and the undone one) aren't the build; buys a minute apart are one trip");
            games.Games[0].IsExpanded = false;
            games.Games[0].IsExpanded = true;
            Assert.That(Riot.TimelineRequests, Is.EqualTo(timelinesFetched), "fetched once: not again on reopening");
            // While Riot is slow, the opened game shows a loading mask instead.
            Riot.TimelineGate = new TaskCompletionSource();
            games.Games[1].IsExpanded = true;
            UiTestHost.Settle(5);
            var gamesList = window.GetVisualDescendants().OfType<ItemsControl>().First(l => l.Name == "GamesList");
            Assert.That(games.Games[1].IsTimelineLoading, Is.True);
            Assert.That(window.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "TimelineLoading" && b.IsEffectivelyVisible), Is.True, "the mask shows");
            Riot.TimelineGate.SetResult();
            Riot.TimelineGate = null;
            WaitFor(() => games.Games[1].HasTimeline);
            games.Games[1].IsExpanded = false;
            window.GetVisualDescendants().OfType<GamesView>().First().GetVisualDescendants().OfType<ScrollViewer>().First().ScrollToHome();
            // A player who had their Riot ID removed reads as such.
            var byKey = Vm.Game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
            var someone = games.Games[0].Match.Players[1];
            Assert.That(new GamePlayerViewModel(Vm.Game, games.Games[0].Match, someone with { Puuid = "", Name = "", Tag = "", Removed = true }, byKey, isYou: false).RiotId,
                Is.EqualTo("Removed by user"));
            UiTestHost.Settle(10);
            Vm.Toasts.Clear(); // the README and website show this: no leftover notices, nothing unread
            Vm.MarkNotificationsRead();
            UiTestHost.Settle(1);
            // The summary: the newest 20 as squares (LP under the ranked ones), and the queues.
            Assert.That(games.RecentPips.Count, Is.InRange(1, GamesViewModel.RecentGames));
            Assert.That(games.RecentLpBars, Has.Count.EqualTo(games.RecentPips.Count), "a bar slot under each square");
            Assert.That(games.RecentPips.All(p => p.Detail.Length > 0), Is.True);
            Assert.That(games.HasQueueMix, Is.True);
            Assert.That(games.QueueMix.Select(q => q.Label), Does.Contain("ARAM"));
            Capture("62-games");
            // A filter lists the first few games at once and the rest of the page right after the next frame.
            games.SetQueueCommand.Execute(games.QueueOptions.First(q => q.Queue == GamesQueue.Aram));
            UiTestHost.Settle(2);
            Assert.That(games.Games, Has.Count.EqualTo(5));
            Assert.That(games.ShowRoles, Is.False, "no roles in ARAM");
            games.SetQueueCommand.Execute(games.QueueOptions[0]);
            games.ChampionQuery = "ahr";
            Assert.That(games.Games, Has.Count.EqualTo(GamesViewModel.FirstBatch), "the first few at once");
            UiTestHost.Settle(2);
            Assert.That(games.Games, Has.Count.EqualTo(14), "12 on the Rift and 2 in ARAM");
            games.SetRoleCommand.Execute(games.RoleOptions.First(o => Equals(o.Value, Position.Middle)));
            UiTestHost.Settle(2);
            Assert.That(games.Games, Has.Count.EqualTo(12), "a role leaves ARAM out");
            Assert.That(games.RecordText, Is.EqualTo("8W 4L · 67%"));
            games.ClearFiltersCommand.Execute(null);
            UiTestHost.Settle(2);
            Assert.That(games.Games, Has.Count.EqualTo(26));

            // A page of games at a time, more as the page nears its end; line 2's columns match the widest game's (the sizer's)
            // as pages come in; opening a game down the list leaves the scroll where it was; a notification opens the oldest game.
            games.PageSize = 10;
            try
            {
                games.Refresh();
                UiTestHost.Settle(5);
                var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().First(sv => sv.Name == "GamesScroll");
                Assert.That(games.Games.Count, Is.LessThan(26), "not every game yet");
                Assert.That(games.HasMore, Is.True);
                scroll.ScrollToEnd();
                Assert.That(UiTestHost.WaitUntil(() => !games.HasMore, 5), Is.True, "scrolling to the end lists the rest");
                Assert.That(games.Games, Has.Count.EqualTo(26));
                var lineColumns = (IEnumerable<Grid> grids) => grids.Where(g => g.Classes.Contains("gameline") && g.IsEffectivelyVisible).Select(g => g.ColumnDefinitions[1].ActualWidth).ToList();
                var sizer = window.GetVisualDescendants().OfType<ItemsControl>().First(l => l.Name == "GamesSizer");
                var sizerKda = lineColumns(sizer.GetVisualDescendants().OfType<Grid>());
                Assert.That(sizerKda, Is.Not.Empty.And.All.GreaterThan(0));
                Assert.That(lineColumns(gamesList.GetVisualDescendants().OfType<Grid>()), Has.Count.EqualTo(26).And.All.EqualTo(sizerKda[0]), "KDA columns line up with the sizer's");

                var middle = games.Games[15];
                var row = gamesList.ContainerFromItem(middle)!;
                row.BringIntoView();
                UiTestHost.Settle(5);
                var offset = scroll.Offset.Y;
                var top = row.TranslatePoint(default, scroll)!.Value.Y;
                var height = row.Bounds.Height;
                middle.IsExpanded = true;
                UiTestHost.Settle(1);
                Assert.That(row.Bounds.Height, Is.GreaterThan(height + 100), "the scoreboard shows straight away");
                UiTestHost.Settle(5);
                Assert.That(scroll.Offset.Y, Is.EqualTo(offset).Within(1), "the page doesn't scroll");
                Assert.That(row.TranslatePoint(default, scroll)!.Value.Y, Is.EqualTo(top).Within(1), "the game stays where it was");
                middle.IsExpanded = false;

                games.ShowMatch(games.Games[^1].Match.Id);
                Assert.That(games.Games, Has.Count.EqualTo(26), "listed down to it");
                Assert.That(UiTestHost.WaitUntil(() => gamesList.ContainerFromItem(games.Games[^1]) is { IsEffectivelyVisible: true }, 5), Is.True);
                Assert.That(games.Games[^1].IsExpanded, Is.True);
                games.Games[^1].IsExpanded = false;
                scroll.ScrollToHome();
            }
            finally
            {
                games.PageSize = 30;
                games.Refresh();
            }

            // The Games page at phone, Duo, iPad and Android sizes (artifacts/screenshots/devices), the first game's scoreboard open.
            var devicesDir = Path.Combine(UiTestHost.ScreenshotDirectory, "devices");
            Directory.CreateDirectory(devicesDir);
            CloseWindow(_window);
            _window = null;
            foreach (var device in Devices.Where(d => d.Name is "iphone" or "duo-folded" or "duo-open" or "ipad-mini" or "android-phone" or "android-fold-open" or "android-tablet-landscape"))
            {
                var android = device.Name.StartsWith("android-", StringComparison.Ordinal);
                DeviceInfo.IsTouch = true;
                DeviceInfo.IsAndroid = android;
                DeviceInfo.IsPhone = device.Phone && !android;
                var deviceWindow = new Window { Content = new MainView { DataContext = Vm }, Width = device.Width, Height = device.Height };
                deviceWindow.Show();
                try
                {
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
                    UiTestHost.Settle(6);
                    WaitForImages(12);
                    Vm.Games!.Games[0].IsExpanded = true;
                    UiTestHost.Settle(4);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-games.png"));
                    var you = deviceWindow.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("you") && b.IsEffectivelyVisible);
                    you.BringIntoView();
                    UiTestHost.Settle(4);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-games-scoreboard.png"));
                }
                finally
                {
                    CloseWindow(deviceWindow);
                    DeviceInfo.IsTouch = false;
                    DeviceInfo.IsPhone = false;
                    DeviceInfo.IsAndroid = false;
                }
            }
            window = Window();

            // Match history's calendar: a day picked shows its games.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            var history = Vm.Games!;
            Assert.That(history.HasCalendar, Is.True);
            var newest = DateOnly.FromDateTime(history.Games[0].Match.StartedAt.ToLocalTime().DateTime);
            history.PickDay(newest);
            Assert.That(history.Games.All(g => DateOnly.FromDateTime(g.Match.StartedAt.ToLocalTime().DateTime) == newest), Is.True);
            Assert.That(history.Games.Count, Is.EqualTo(history.CalendarDays[newest].Games));
            history.PickDay(newest);
            Assert.That(history.HasDay, Is.False, "clicking the day again shows them all");

        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// New games: a summary each and the promotion in the notifications, a summary opening its game; roster suggestions
    /// from the games, applied or dismissed.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void New_games_notify_and_suggest_roster_changes()
    {
        var window = Window();
        ConnectTestAccount();
        try
        {
            // New games: a summary each in the notifications (the newest also as a toast), and the LP history records the promotion.
            Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text),
                Is.SupersetOf(new[] { "PREPARE", "MY HISTORY", "LIBRARY" }), "the sidebar's groups");
            IEnumerable<NotificationViewModel> Riots() => Vm.Notifications.Where(n => n.Stored.Kind is not (NotificationKind.Patch or NotificationKind.Update or NotificationKind.Suggestion));
            // Roster suggestions from the games: Ahri is 4-1 against Zed in mid, with no matchup note for it yet.
            var suggestion = Vm.Notifications.Single(n => n.IsSuggestion);
            Assert.That((suggestion.Title, suggestion.Text), Is.EqualTo(("Ahri: good against Zed?", "You won 4 of 5 Middle games as Ahri against Zed. Adds it to Ahri's matchup notes.")));
            Assert.That(suggestion.CanAct, Is.True);
            Assert.That(Riots(), Is.Empty, "the account's first games aren't news");
            Vm.MarkNotificationsRead();
            PlayTwoMoreGames();
            Assert.That(Vm.Notifications.Select(n => n.Stored.Kind).Take(3), Is.EqualTo(new[] { NotificationKind.Rank, NotificationKind.PostGame, NotificationKind.PostGame }));
            Assert.That(Vm.Notifications[0].Title, Is.EqualTo("Promoted to Gold I"));
            Assert.That(Vm.Notifications[0].Text, Is.EqualTo("Ranked Solo/Duo · 12 LP · over 2 games since the last check"), "41W → 43W: two games in one change");
            var recap = Vm.Notifications[1];
            Assert.That(recap.Title, Is.EqualTo("Victory as Ahri"));
            Assert.That(recap.Text, Is.EqualTo("6/3/8, your 7th win against Zed. 4 wins in a row."), "every champion of yours counts: 5 wins against Zed in the month (one on Viktor), and today's two");
            Assert.That(Vm.UnreadNotifications, Is.EqualTo(3));
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            Assert.That(Riots().Count(), Is.EqualTo(3), "a game gets one summary");
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            Vm.ToggleNotificationsCommand.Execute(null);
            UiTestHost.Settle(10);
            Vm.Toasts.Clear();
            UiTestHost.Settle(2);
            Assert.That(window.GetVisualDescendants().OfType<Panel>().Any(x => x.Name == "NotificationsPanel" && x.IsEffectivelyVisible), Is.True);
            Capture("63-notifications");
            // A summary opens its game.
            UiTestHost.Run(() => Vm.OpenNotificationCommand.ExecuteAsync(recap));
            Assert.That((Vm.CurrentSection, Vm.IsNotificationsOpen, Vm.UnreadNotifications), Is.EqualTo((Section.Games, false, 0)), "closing marks them read");
            Assert.That(Vm.Games!.Games.First(g => g.Match.Id == recap.Stored.MatchId).IsExpanded, Is.True);
            Assert.That(Vm.Notifications.Count(n => n.IsSuggestion), Is.EqualTo(1), "made once: not again with the new games");

            // Apply: the matchup note is written (and the suggestion says so); a stale one says it no longer applies; Dismiss.
            UiTestHost.Run(() => Vm.ApplySuggestionCommand.ExecuteAsync(suggestion));
            Assert.That((suggestion.Outcome, suggestion.CanAct, suggestion.OutcomeText), Is.EqualTo(((SuggestionOutcome?)SuggestionOutcome.Applied, false, "Applied")));
            var noted = UiTestHost.Run(() => Repo.GetMatchupsAsync("Ahri")).Single(m => m.OpponentId == "Zed");
            Assert.That((noted.Kind, noted.Role, noted.Note), Is.EqualTo((MatchupKind.GoodAgainst, (Position?)Position.Middle, "From your games: 4W 1L.")));
            UiTestHost.Run(() => Repo.DeleteMatchupAsync(noted.Id));
            Vm.Notify(NotificationKind.Suggestion, "Ahri: Main → Secondary?", "…", toast: false,
                suggestion: new RosterSuggestion("test:stale", SuggestionKind.Demote, "Ahri", Position.Middle, 12, 3, EntryId: 999999, GroupId: 1, From: ChampionPriority.Main, To: ChampionPriority.Secondary));
            var stale = Vm.Notifications[0];
            UiTestHost.Run(() => Vm.ApplySuggestionCommand.ExecuteAsync(stale));
            Assert.That(stale.Outcome, Is.EqualTo(SuggestionOutcome.Stale), "no such entry any more");
            Vm.Notify(NotificationKind.Suggestion, "Add Garen to Middle?", "…", toast: false,
                suggestion: new RosterSuggestion("test:dismiss", SuggestionKind.Add, "Garen", Position.Middle, 5, 3, GroupId: 1, To: ChampionPriority.Pocket));
            var dismissed = Vm.Notifications[0];
            Vm.DismissSuggestionCommand.Execute(dismissed);
            Assert.That(dismissed.Outcome, Is.EqualTo(SuggestionOutcome.Dismissed));
            Assert.That(UiTestHost.Services.GetRequiredService<PreferencesStore>().Get<List<StoredNotification>>("notifications", [])
                .Where(n => n.Suggestion is not null).Select(n => n.Outcome), Is.EqualTo(new SuggestionOutcome?[] { SuggestionOutcome.Dismissed, SuggestionOutcome.Stale, SuggestionOutcome.Applied }), "kept");
            Vm.Notifications.Remove(dismissed);
            Vm.Notifications.Remove(stale);

        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// Sharing a game as a picture: from the Last game strip on Rank and Insights, an opened game in Match history and a
    /// post-game summary; a preview with the Riot ID off until turned on (then remembered); the picture is 1200×630.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void A_game_can_be_shared_as_a_picture()
    {
        var window = Window();
        ConnectTestAccount();
        try
        {
            Vm.Preferences.Set(MainWindowViewModel.GameCardRiotIdKey, false);
            bool Shown(string name) => window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);

            // Rank: the newest game, with Share.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rank));
            UiTestHost.Settle(4);
            var newest = Vm.RiotHistory.Matches.Where(m => m.Player(Vm.RiotAccount!.Puuid) is not null).MaxBy(m => m.Start)!;
            Assert.That(Vm.LastGame?.MatchId, Is.EqualTo(newest.Id));
            Assert.That(Shown("LastGameBorder"), Is.True, "the Last game strip on Rank");
            Vm.ShareLastGameCommand.Execute(null);
            var card = Vm.GameCard!;
            Assert.That((card.Card.Match.Id, card.ShowRiotId), Is.EqualTo((newest.Id, false)), "the Riot ID is off unless turned on");
            UiTestHost.Settle(4);
            WaitForImages();
            Assert.That(Shown("GameCardDialog"), Is.True);
            IEnumerable<string?> PreviewTexts() => window.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "GameCardPreview")
                .GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text);
            Assert.That(PreviewTexts(), Does.Contain(GameCardImage.SiteText), "the small mark saying where it came from");
            Assert.That(PreviewTexts().Any(t => t?.Contains(card.Card.Me.RiotId) == true), Is.False);
            Capture("70-share-game");

            // The Riot ID on: in the picture, and remembered for the next one.
            card.ShowRiotId = true;
            UiTestHost.Settle(2);
            Assert.That(PreviewTexts().Any(t => t?.Contains(card.Card.Me.RiotId) == true), Is.True);
            using (var image = UiTestHost.Run(() => Vm.RenderImage!(GameCardImage.Build(card.Card))))
            {
                Assert.That((image.PixelSize.Width, image.PixelSize.Height), Is.EqualTo((1200, 630)));
                image.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "70b-game-card.png"));
            }
            card.CloseCommand.Execute(null);
            Assert.That(Vm.GameCard, Is.Null);
            Vm.ShareLastGameCommand.Execute(null);
            Assert.That(Vm.GameCard!.ShowRiotId, Is.True, "remembered");
            Vm.GameCard.ShowRiotId = false;
            Vm.GameCard.CloseCommand.Execute(null);

            // Insights has the strip too.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Insights));
            UiTestHost.Settle(4);
            Assert.That(Shown("LastGameBorder"), Is.True, "the Last game strip on Insights");

            // Match history: an opened game's Share button.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            UiTestHost.Settle(2);
            var row = Vm.Games!.Games[1];
            row.IsExpanded = true;
            UiTestHost.Settle(4);
            Assert.That(Shown("ShareGameButton"), Is.True);
            row.ShareCommand.Execute(null);
            Assert.That(Vm.GameCard?.Card.Match.Id, Is.EqualTo(row.Match.Id));
            Vm.GameCard!.CloseCommand.Execute(null);

            // A post-game summary: Share in the notification.
            Vm.Notify(NotificationKind.PostGame, "Victory as Ahri", "a test summary", row.Match.Id, true, toast: false);
            var recap = Vm.Notifications.First(n => n.Stored.MatchId == row.Match.Id && n.Stored.Kind == NotificationKind.PostGame);
            Assert.That(recap.CanShareGame, Is.True);
            Vm.ToggleNotificationsCommand.Execute(null);
            UiTestHost.Settle(4);
            Assert.That(Shown("ShareNotificationGame"), Is.True);
            Vm.ShareNotificationGameCommand.Execute(recap);
            Assert.That((Vm.GameCard?.Card.Match.Id, Vm.IsNotificationsOpen), Is.EqualTo((row.Match.Id, false)));
            Vm.GameCard!.CloseCommand.Execute(null);

            // A ranked game with its LP: the pill by the result.
            var withLp = Vm.GameCardFor(newest.Id)! with { Lp = new GameLp(newest.Id, 21, false, true, newest.StartedAt) };
            using (var image = UiTestHost.Run(() => Vm.RenderImage!(GameCardImage.Build(withLp))))
                image.Save(Path.Combine(UiTestHost.ScreenshotDirectory, "70c-game-card-lp.png"));

            // On a phone: the preview fits the width, with Share in place of Save.
            var phone = Devices.Single(d => d.Name == "iphone");
            DeviceInfo.IsTouch = DeviceInfo.IsPhone = true;
            var phoneWindow = new Window { Content = new MainView { DataContext = Vm }, Width = phone.Width, Height = phone.Height };
            phoneWindow.Show();
            try
            {
                UiTestHost.Settle(5);
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Rank));
                Vm.ShareLastGameCommand.Execute(null);
                Assert.That(Vm.GameCard!.SaveText, Is.EqualTo("Share"));
                UiTestHost.Settle(4);
                WaitForImages(12);
                Vm.Toasts.Clear();
                UiTestHost.Settle(2);
                var dir = Path.Combine(UiTestHost.ScreenshotDirectory, "devices");
                Directory.CreateDirectory(dir);
                phoneWindow.CaptureRenderedFrame()?.Save(Path.Combine(dir, "iphone-share-game.png"));
                Vm.GameCard.CloseCommand.Execute(null);
            }
            finally
            {
                CloseWindow(phoneWindow);
                DeviceInfo.IsTouch = DeviceInfo.IsPhone = false;
            }
            Vm.ShareLastGameCommand.Execute(null);
            using (var image = UiTestHost.Run(() => Vm.RenderImage!(GameCardImage.Build(Vm.GameCard!.Card))))
                Assert.That(image.PixelSize.Width, Is.EqualTo(1200), "the desktop window renders again once the phone's has closed");
        }
        finally
        {
            Vm.GameCard = null;
            RemoveTestAccount();
        }
    }

    /// <summary>The Matchup page: your record against the opponent from your match history, and the latest games.</summary>
    [AvaloniaTest, Order(54)]
    public void Matchup_page_shows_your_games_against_them()
    {
        Window();
        ConnectTestAccount();
        try
        {
            var puuid = Vm.RiotAccount!.Puuid;
            // The opponent you've laned against most, and the champion you played most into them.
            var lanes = Vm.RiotHistory.Matches.Where(m => !m.Remake && m.Map == 11 && m.Player(puuid)?.Role is not null)
                .Select(m => (Me: m.Player(puuid)!, Them: m.Players.FirstOrDefault(p => p.Team != m.Player(puuid)!.Team && p.Role == m.Player(puuid)!.Role)))
                .Where(x => x.Them is not null).ToList();
            Assume.That(lanes, Is.Not.Empty, "the test history has lane games");
            var top = lanes.GroupBy(x => x.Them!.Champion).OrderByDescending(g => g.Count()).First();
            var theirs = Game.Champions.First(c => c.Key == top.Key);
            var mine = Game.Champions.First(c => c.Key == top.GroupBy(x => x.Me.Champion).OrderByDescending(g => g.Count()).First().Key);

            UiTestHost.Run(() => Vm.OpenMatchupAsync(null, theirs.Id));
            var overview = Vm.Matchup!.Overview;
            WaitFor(() => overview.ShowHistory);
            Assert.That(overview.HistoryTitle, Does.Contain(theirs.Name.ToUpperInvariant()));
            Assert.That(overview.HistoryRows, Has.Count.EqualTo(2));
            Assert.That(overview.HistoryRows[0].GamesText, Is.EqualTo(top.Count() == 1 ? "1 game" : $"{top.Count()} games"), "in lane");
            Assert.That(overview.RecentGames, Is.Not.Empty);
            Assert.That(overview.HasHistoryNote, Is.False);

            UiTestHost.Run(() => Vm.OpenMatchupAsync(mine.Id, theirs.Id));
            WaitFor(() => overview.IsComparing && overview.HistoryRows.Count == 2 && overview.HistoryRows[0].Label.StartsWith("As " + mine.Name));
            Assert.That(overview.HistoryRows[0].HasGames, Is.True);
            UiTestHost.Settle(5);
            WaitForImages(12);
            Vm.Toasts.Clear();
            var history = _window!.GetVisualDescendants().OfType<Control>().First(c => c.Name == "MatchupHistory" && c.IsEffectivelyVisible);
            var scroll = history.GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.Offset = new Vector(0, Math.Max(0, history.TranslatePoint(default, (Visual)scroll.Content!)!.Value.Y - 200));
            UiTestHost.Settle(3);
            Capture("71c-matchup-your-games");

            // A champion you never played into them: the note says so, with your other champions' record.
            var never = Game.Champions.First(c => c.Id != theirs.Id && !lanes.Any(x => x.Me.Champion == c.Key)
                && !Vm.RiotHistory.Matches.Any(m => m.Player(puuid)?.Champion == c.Key));
            UiTestHost.Run(() => Vm.OpenMatchupAsync(never.Id, theirs.Id));
            WaitFor(() => overview.HasHistoryNote);
            Assert.That(overview.HistoryRows, Is.Empty);
            Assert.That(overview.HistoryNote, Does.StartWith($"No games as {never.Name} against {theirs.Name} yet."));

            // A recent game opens in Match history, and Back returns.
            UiTestHost.Run(() => Vm.OpenMatchupAsync(null, theirs.Id));
            WaitFor(() => overview.RecentGames.Count > 0 && !overview.IsComparing);
            var first = overview.RecentGames[0];
            first.OpenCommand.Execute(null);
            WaitFor(() => Vm.CurrentSection == Section.Games);
            Assert.That(Vm.CanGoBack, Is.True);
        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// Rank: the current rank, the LP history (estimated between checks), LP and games each day, and goals.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Rank_page_charts_LP_and_sets_goals()
    {
        var window = Window();
        ConnectTestAccount();
        PlayTwoMoreGames();
        try
        {
            // Rank: the current rank and the LP history (from connecting, a point each time it changed).
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rank));
            var rank = Vm.Rank!;
            Assert.That(rank.RankText, Is.EqualTo("Gold I, 12 LP"));
            Assert.That(rank.RecordText, Is.EqualTo("43W 33L · 57%"));
            // The two snapshots, and an estimated point between them for the first of the two games the change covers.
            Assert.That(rank.Points.Select(p => p.Estimated), Is.EqualTo(new[] { false, true, false }));
            Assert.That(rank.HasEstimates, Is.True, "the footnote explains the asterisks and the dashes");
            Assert.That(rank.TypicalText, Is.EqualTo("Until the app has seen a change game by game, estimates use 20 LP a win or loss."), "what the estimates go by");
            Assert.That(rank.Entries.Any(e => e.IsUnusual), Is.False, "nothing to compare with until the usual is the player's own");
            Assert.That(rank.Entries.Select(e => (e.RankText, e.ChangeText)), Is.EqualTo(new[] { ("Gold I, 12 LP", "+48 LP"), ("Gold II, 64 LP", "") }));
            // The change covers two games (the app wasn't checking between them), and says so.
            Assert.That((rank.Entries[0].GamesText, rank.Entries[0].IsCombined), Is.EqualTo(("Over 2 games (2W 0L)", true)));
            Assert.That(rank.Entries[1].GamesText, Is.EqualTo("History starts"));
            Assert.That(rank.SinceText, Does.Contain("Games played while it wasn't running show up as one change."));
            // Each day: LP the app saw the rank move by (the +48 today), and the ranked games played that day.
            Assert.That(rank.HasDays, Is.True);
            Assert.That(rank.LpDayBars, Has.Count.EqualTo(rank.GameDayBars.Count).And.Count.InRange(1, 14));
            Assert.That((rank.LpDayBars[^1].Value, rank.LpDayBars[^1].ValueText), Is.EqualTo((48.0, "+48")));
            Assert.That(rank.LpDayBars.Take(rank.LpDayBars.Count - 1).All(b => b.ValueText == ""), Is.True, "no change seen before today");
            var firstDay = DateOnly.FromDateTime(DateTime.Now).AddDays(1 - rank.GameDayBars.Count);
            var soloGames = Vm.RiotHistory.Matches.Where(m => m.Queue == RiotQueues.RankedSolo && !m.Remake
                && DateOnly.FromDateTime(m.StartedAt.ToLocalTime().DateTime) >= firstDay).ToList();
            Assert.That(rank.GameDayBars.Sum(b => b.Value), Is.EqualTo(soloGames.Count), "Solo/Duo games only");
            Assert.That(rank.DaysText, Does.StartWith($"Last {rank.LpDayBars.Count} days: +48 LP over "));
            rank.SetQueueCommand.Execute(rank.QueueOptions[1]);
            Assert.That(rank.RankText, Is.EqualTo("Silver I, 12 LP"));
            rank.SetQueueCommand.Execute(rank.QueueOptions[0]);

            // Goals: a rank (one division up from where you are), a stat and a habit, set with the form on the Rank page.
            rank.NewGoalCommand.Execute(null);
            Assert.That(rank.IsEditingGoal, Is.True);
            Assert.That((rank.GoalEditor!.Tier.Value, rank.GoalEditor.Division.Value), Is.EqualTo(("PLATINUM", "IV")), "the next division up from Gold I");
            rank.GoalEditor.SaveCommand.Execute(null);
            rank.NewGoalCommand.Execute(null);
            rank.GoalEditor!.Kind = rank.GoalEditor.Kinds.First(k => k.Value == GoalKind.Stat);
            Assert.That((rank.GoalEditor.IsStat, rank.GoalEditor.IsRank, rank.GoalEditor.Target), Is.EqualTo((true, false, 7m)));
            rank.GoalEditor.Target = 8;
            rank.GoalEditor.Champion = rank.GoalEditor.Champions.First(c => c.Label == "Ahri");
            rank.GoalEditor.SaveCommand.Execute(null);
            rank.NewGoalCommand.Execute(null);
            rank.GoalEditor!.Kind = rank.GoalEditor.Kinds.First(k => k.Value == GoalKind.Habit);
            rank.GoalEditor.Habit = rank.GoalEditor.Habits.First(h => h.Value == HabitKind.MaxGamesPerDay);
            rank.GoalEditor.Limit = 1;
            rank.GoalEditor.SaveCommand.Execute(null);
            Assert.That(rank.Goals.Select(g => g.Title), Is.EqualTo(new[] { "Reach Platinum IV in Ranked Solo/Duo", "At least 8.0 CS a minute over my last 20 games (Ahri)", "At most 1 game a day" }));
            Assert.That(rank.Goals[0].ProgressText, Does.StartWith("88 LP to go"));
            // Today's games (the fake's newest are minutes old, so near midnight they're yesterday's): over 1 is over the goal.
            var todays = Vm.RiotHistory.Matches.Count(m => !m.Remake && m.StartedAt.ToLocalTime().Date == DateTimeOffset.Now.Date);
            Assert.That(rank.Goals[2].ProgressText, Is.EqualTo(todays > 1 ? $"Over today ({todays} games)" : todays == 1 ? "Kept today (1 game)" : "Kept today (0 games)"));
            // Each goal as a ring with its share done in the middle.
            Assert.That(rank.Goals.All(g => g.Fraction is >= 0 and <= 1 && g.PercentText.EndsWith('%')), Is.True);
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Assert.That(window.GetVisualDescendants().OfType<ProgressRing>().Count(r => r.Name == "GoalRing" && r.IsEffectivelyVisible), Is.EqualTo(3));
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "GoalsCard").BringIntoView();
            UiTestHost.Settle(6);
            Capture("64c-rank-goals");
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);
            UiTestHost.Settle(6);
            Capture("64-rank");
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "RankDays").BringIntoView();
            UiTestHost.Settle(10);
            var dayBars = window.GetVisualDescendants().OfType<BarChart>().First(b => b.Name == "RankGameDays");
            window.MouseMove(dayBars.TranslatePoint(new Point(dayBars.Bounds.Width - 4, dayBars.Bounds.Height / 2), window)!.Value);
            UiTestHost.Settle(2);
            Assert.That(dayBars.HoverIndex, Is.EqualTo(rank.GameDayBars.Count - 1), "today's bar");
            Capture("64b-rank-days");
            window.MouseMove(new Point(2, 2));

        }
        finally
        {
            RemoveTestAccount();
        }
    }

    private static FakeHomeWidgets HomeWidgets => (FakeHomeWidgets)UiTestHost.Services.GetRequiredService<IHomeWidgets>();

    /// <summary>
    /// Home-screen widgets (iOS, Android): the app hands them today's games and LP and the goals, already written in its
    /// language, whenever those change (and only then); a widget's tap opens Match history or Rank. The snapshot goes to
    /// artifacts/widgets/home.json for the simulator's widget screenshots.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Home_screen_widgets_get_today_and_the_goals()
    {
        Window();
        HomeWidgets.IsSupported = true;
        HomeWidgets.Published.Clear();
        try
        {
            // Without an account: ask for one.
            Vm.PublishHomeWidgets();
            var first = HomeWidgetSnapshot.FromJson(HomeWidgets.Last!)!;
            Assert.That((first.Connected, first.Texts.Connect), Is.EqualTo((false, "Add your Riot account in Roster Control to see your games here.")));

            ConnectTestAccount();
            PlayTwoMoreGames();
            var snapshot = HomeWidgetSnapshot.FromJson(HomeWidgets.Last!)!;
            var todays = Vm.RiotHistory.Matches.Where(m => !m.Remake && m.StartedAt.ToLocalTime().Date == DateTimeOffset.Now.Date)
                .Select(m => m.Player(Vm.RiotAccount!.Puuid)!).ToList();
            Assert.That((snapshot.Connected, snapshot.Account, snapshot.Day), Is.EqualTo((true, "TBiggs#1414", DateTime.Now.ToString("yyyy-MM-dd"))));
            Assert.That(snapshot.Today.Record, Is.EqualTo($"{todays.Count(p => p.Win)}W {todays.Count(p => !p.Win)}L"));
            // The promotion seen today (Gold II, 64 → Gold I, 12): +48 over the two games, both played since the check before.
            Assert.That((snapshot.Today.Lp, snapshot.Today.LpSign, snapshot.Today.LpNote), Is.EqualTo(("+48 LP", 1, (string?)null)));
            Assert.That((snapshot.Today.Rank, snapshot.Today.Tier, snapshot.Today.Queue), Is.EqualTo(("Gold I, 12 LP", "GOLD", "Solo/Duo")));
            Assert.That(snapshot.Goals, Is.Empty);
            Assert.That(snapshot.Texts.NoGoals, Is.EqualTo("Set goals on the Rank page."));

            // Goals: each one as the Rank page words it; a daily habit also says how it starts the next day.
            new GoalEditorViewModel(Vm, () => { }).SaveCommand.Execute(null);
            var stat = new GoalEditorViewModel(Vm, () => { });
            stat.Kind = stat.Kinds.First(k => k.Value == GoalKind.Stat);
            stat.SaveCommand.Execute(null);
            var habit = new GoalEditorViewModel(Vm, () => { });
            habit.Kind = habit.Kinds.First(k => k.Value == GoalKind.Habit);
            habit.Habit = habit.Habits.First(h => h.Value == HabitKind.MaxGamesPerDay);
            habit.Limit = 3;
            habit.SaveCommand.Execute(null);
            snapshot = HomeWidgetSnapshot.FromJson(HomeWidgets.Last!)!;
            var goals = Vm.GoalViewModels();
            Assert.That(snapshot.Goals.Select(g => (g.Title, g.Progress, g.Reached)), Is.EqualTo(goals.Select(g => (g.Title, g.ProgressText, g.Reached))));
            Assert.That(snapshot.Goals[0].Progress, Does.StartWith("88 LP to go"));
            Assert.That(snapshot.Goals[0].NewDayProgress, Is.Null, "a rank goal doesn't start over at midnight");
            Assert.That(snapshot.Goals[1].NewDayProgress, Is.Null, "nor a stat goal");
            Assert.That((snapshot.Goals[2].NewDayProgress, snapshot.Goals[2].NewDayReached), Is.EqualTo(("Kept today (0 games)", (bool?)true)));

            // Only a change is worth a redraw.
            var count = HomeWidgets.Published.Count;
            Vm.PublishHomeWidgets();
            Vm.PublishOverlays();
            Assert.That(HomeWidgets.Published, Has.Count.EqualTo(count));

            // A widget's tap: today's games, or the goals on Rank.
            UiTestHost.Run(() => Vm.ReceiveLinkAsync(new Uri("rostercontrol://rank")));
            Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Rank));
            UiTestHost.Run(() => Vm.ReceiveLinkAsync(new Uri("rostercontrol://games")));
            Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Games));

            var dir = Path.Combine(UiTestHost.ScreenshotDirectory, "..", "widgets");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "home.json"), HomeWidgets.Last!);
        }
        finally
        {
            HomeWidgets.IsSupported = false;
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// Insights: form, any stat over time, champions, when you play, roles and opponents, the early game, who you play
    /// with, the goals; and My history's pages on an iPhone, an iPad and Android.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Insights_find_patterns_in_your_games()
    {
        var window = Window();
        ConnectTestAccount();
        PlayTwoMoreGames();
        new GoalEditorViewModel(Vm, () => { }).SaveCommand.Execute(null);
        try
        {
            // Insights: form, champions, when you play, and the goals; the roles and matchups have pages of their own.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Insights));
            var insights = Vm.Insights!;
            var me = Vm.RiotAccount!.Puuid;
            Assert.That(insights.HasGames, Is.True);
            Assert.That(insights.Champions[0].Name, Is.EqualTo("Ahri"));
            Assert.That(insights.Champions[0].Games, Is.GreaterThan(0));
            Assert.That((insights.WeekdayBars.Count, insights.TimeBars.Count, insights.SessionBars.Count), Is.EqualTo((7, 6, 5)));
            Assert.That(insights.Goals, Has.Count.EqualTo(1));
            Assert.That(insights.ShowEarly, Is.False, "the early game is on the Roles page");
            Assert.That(window.GetVisualDescendants().OfType<Border>().Any(b => b.Name is "InsightsEarly" or "InsightsMatchups" or "InsightsPlayedWith"), Is.False);
            // Any stat over time: CS a minute by default, for every champion or one, against the average.
            var trend = insights.Trend;
            Assert.That(trend.Stats.Select(x => x.Label), Is.EqualTo(new[] { "CS/min", "KDA", "Vision/min", "Damage share", "Kill participation", "Gold/min" }));
            Assert.That(trend.Stat, Is.EqualTo(TrendStat.CsPerMinute));
            var riftNow = Vm.RiotHistory.Matches.Where(m => !m.Remake && RiotQueues.ModeOf(m.Queue) == RiotGameMode.Rift && m.Player(me) is not null)
                .Select(m => (m, m.Player(me)!)).ToList();
            Assert.That(trend.Points, Has.Count.EqualTo(riftNow.Count));
            Assert.That(trend.AverageValue, Is.EqualTo(StatTrends.Of(TrendStat.CsPerMinute, riftNow)).Within(1e-9));
            Assert.That(trend.Text, Does.StartWith("Last 10 games: ").And.Contain("CS/min"));
            Assert.That(trend.ChampionChoices.Select(c => c.Label).Take(2), Is.EqualTo(new[] { "All champions", "Ahri" }), "most played first");
            trend.Champion = trend.ChampionChoices[1];
            Assert.That(trend.Points, Has.Count.EqualTo(riftNow.Count(g => g.Item2.Champion == Game.Champion("Ahri")!.Key)));
            Assert.That(trend.AverageValue, Is.EqualTo(StatTrends.Of(TrendStat.CsPerMinute, riftNow)).Within(1e-9), "still every champion's average");
            Assert.That(trend.Text, Does.StartWith("Last 10 games on Ahri: "));
            trend.SelectStatCommand.Execute(trend.Stats[1]);
            Assert.That(Vm.Preferences.Get("insights.trend.stat", TrendStat.CsPerMinute), Is.EqualTo(TrendStat.Kda));
            UiTestHost.Settle(10);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsTrend").BringIntoView();
            UiTestHost.Settle(10);
            // Tap and drag on a phone: a tap shows a game, lifting the finger hides it.
            var trendChart = window.GetVisualDescendants().OfType<TrendChart>().First(c => c.Name == "TrendChart" && c.IsEffectivelyVisible);
            var tapAt = trendChart.TranslatePoint(new Point(trendChart.Bounds.Width * 0.6, trendChart.Bounds.Height / 2), window)!.Value;
            var touch = window.TouchBegin(tapAt);
            UiTestHost.Settle(1);
            Assert.That(trendChart.HoverIndex, Is.GreaterThanOrEqualTo(0), "a tap shows the nearest game");
            Capture("65b-insights-stat-trend");
            window.TouchEnd(touch, tapAt);
            UiTestHost.Settle(1);
            Assert.That(trendChart.HoverIndex, Is.EqualTo(-1));
            trend.SelectStatCommand.Execute(trend.Stats[0]);
            trend.Champion = trend.ChampionChoices[0];
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);
            // One role: only games played there.
            insights.SetRoleCommand.Execute(insights.RoleOptions.First(o => Equals(o.Value, Position.Top)));
            Assert.That(insights.HasGames, Is.False, "no Top games in the made-up month");
            insights.SetRoleCommand.Execute(insights.RoleOptions.First(o => Equals(o.Value, Position.Middle)));
            Assert.That(insights.HasGames, Is.True);
            Assert.That(insights.Champions.Select(c => c.Name), Does.Contain("Ahri").And.Not.Contain("Lux"), "Lux was only played in ARAM");
            insights.SetQueueCommand.Execute(insights.QueueOptions.First(q => q.Queue == InsightsQueue.Aram));
            Assert.That((insights.ShowRoleFilter, insights.Role), Is.EqualTo((false, (Position?)null)), "no roles in ARAM");
            // Your games in parts (the made-up ARAM games have Riot's damage by type).
            Assert.That(insights.HasGameBreakdowns, Is.True);
            Assert.That(insights.GameBreakdowns[0].Title, Is.EqualTo("Damage to champions"));
            Assert.That(insights.GameBreakdowns[0].Segments.Select(p => p.Label), Is.EqualTo(new[] { "Physical", "Magic", "True" }));
            UiTestHost.Settle(6);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsBreakdowns" && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(8);
            Capture("65c-insights-in-parts");
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);
            insights.SetQueueCommand.Execute(insights.QueueOptions[0]);
            insights.SetRoleCommand.Execute(insights.RoleOptions[0]);
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("65-insights");
            // Your champions with ranges: each one's win rate (or KDA) against its games, and where it would likely land.
            Assert.That(insights.ShowRanges, Is.True);
            Assert.That(insights.RangePoints, Is.Not.Empty, insights.RangeText);
            Assert.That(insights.RangePoints.All(p => p.Low <= p.Value && p.Value <= p.High), Is.True);
            Assert.That(insights.RangePoints[0].Detail, Does.Contain("likely"));
            Assert.That(insights.RangePoints[0].Labelled, Is.True, "the most played is named");
            Assert.That(insights.RangeText, Is.Not.Empty);
            insights.SetRangeStatCommand.Execute("kda");
            Assert.That((insights.IsRangeKda, insights.RangePoints.Count > 0), Is.EqualTo((true, true)));
            insights.SetRangeStatCommand.Execute("win");
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsRanges" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(6);
            Capture("65d-insights-ranges");
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);
            UiTestHost.Settle(4);
            // The other two pages, from the overview's own buttons.
            UiTestHost.Run(() => insights.OpenRolesCommand.ExecuteAsync(null));
            Assert.That(Vm.CurrentSection, Is.EqualTo(Section.RoleInsights));

            // Roles: opens on the role played most, each role beside the others, the role's own stat over time.
            var roles = Vm.RoleInsights!;
            Assert.That((roles.Role, roles.IsAramPicked), Is.EqualTo(((Position?)Position.Middle, false)), "most played");
            Assert.That(roles.RoleOptions.Select(o => o.Label), Is.EqualTo(new[] { "Top", "Jungle", "Middle", "Bottom", "Support", "ARAM" }));
            Assert.That(roles.QueueOptions.Select(q => q.Queue), Does.Not.Contain(InsightsQueue.Aram), "ARAM is a role chip here");
            Assert.That(roles.RoleRows.Single(r => r.IsPicked).Name, Is.EqualTo("Middle"));
            Assert.That(roles.RoleCompareText, Does.StartWith("Middle"));
            // Each role's win rate as a meter, and the games split by role (a colour per role, always the same).
            Assert.That(roles.RoleRows.All(r => r.WinRate is >= 0 and <= 1), Is.True);
            Assert.That(roles.RoleMix.Select(m => m.Label), Is.EqualTo(roles.RoleRows.Select(r => r.Name)));
            Assert.That(roles.RoleMix.Sum(m => m.Value), Is.EqualTo(roles.RoleRows.Sum(r => r.Games)));
            Assert.That(roles.RoleMix.Single(m => m.Label == "Middle").Slot, Is.EqualTo(2), "Middle is the third role");
            Assert.That(roles.Trend.Stat, Is.EqualTo(TrendStat.CsPerMinute));
            Assert.That(roles.Champions.Select(c => c.Name), Does.Contain("Ahri").And.Not.Contain("Lux"));
            // ARAM is a chip of its own: no queues, no lanes; back to the Rift on a role chip.
            roles.SetRoleCommand.Execute(roles.RoleOptions.Last());
            Assert.That((roles.IsAramPicked, roles.ShowQueueChips, roles.HasRoleRows), Is.EqualTo((true, false, false)));
            Assert.That(roles.Champions.Select(c => c.Name), Does.Contain("Lux"));
            roles.SetRoleCommand.Execute(roles.RoleOptions.First(o => Equals(o.Value, Position.Middle)));
            Assert.That((roles.IsAramPicked, roles.Queue, roles.Role), Is.EqualTo((false, InsightsQueue.Rift, (Position?)Position.Middle)));
            // Early game and the lead curves: the games' timelines, fetched in the background after a refresh, then averaged.
            MainWindowViewModel.FetchTimelinesInBackground = true;
            try
            {
                UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
                var rift = Vm.RiotHistory.Matches.Count(MainWindowViewModel.HasLanes);
                WaitFor(() => Vm.LaneReports.Count == rift && Vm.TimelinesPending == 0 && roles.HasEarly);
            }
            finally
            {
                MainWindowViewModel.FetchTimelinesInBackground = false;
            }
            Assert.That(roles.EarlyCoverageText, Does.StartWith("From ").And.Not.Contain("on the way"));
            Assert.That(roles.EarlyTiles.Select(t => t.Label), Is.EqualTo(new[] { "CS at 10", "XP at 10", "Gold at 15", "Ahead at 15", "Level 6 first", "Early deaths", "First blood" }));
            Assert.That(roles.DeathBars, Has.Count.EqualTo(4));
            Assert.That(roles.EarlyPoints, Is.Not.Empty);
            Assert.That(roles.HasLeadCurves, Is.True, roles.LeadText);
            Assert.That(roles.LeadWinPoints.Concat(roles.LeadLossPoints), Is.Not.Empty);
            Assert.That(roles.LeadCoverageText, Does.StartWith("From "));
            Assert.That(roles.Champions.First(c => c.Name == "Ahri").LeadText, Does.EndWith("gold at 15"));
            UiTestHost.Settle(10);
            Vm.Toasts.Clear();
            Capture("88-roles");
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "RolesLeads" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            Capture("88b-roles-leads");
            roles.SetLeadStatCommand.Execute(LeadStat.Cs);
            Assert.That((roles.LeadByCs, roles.LeadTitle), Is.EqualTo((true, "CS lead over your lane opponent")));
            roles.SetLeadStatCommand.Execute(LeadStat.Xp);
            Assert.That(roles.LeadTitle, Is.EqualTo("XP lead over your lane opponent"));
            roles.SetLeadStatCommand.Execute(LeadStat.Gold);
            // Gold on hand over the role's games: deaths and trips holding enough for the next item.
            Assert.That(roles.ShowPurse, Is.True);
            Assert.That(roles.HasPurse, Is.True, roles.PurseText);
            Assert.That(roles.PurseTiles.Select(t => t.Label), Is.EqualTo(new[] { "Died holding an item's worth", "Gold on hand at a death", "Left the shop with an item's worth" }));
            Assert.That(roles.PurseCoverageText, Does.StartWith("From "));
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsPurse" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            Capture("88c-roles-gold-on-hand");
            // Where your gold comes from, CS efficiency by phase, and where you spend your time (mid: a lane's minions).
            Assert.That(roles.ShowGoldSources, Is.True);
            Assert.That(roles.GoldSources, Is.Not.Null, roles.GoldSourcesText);
            Assert.That(roles.GoldSources!.Mine.Select(p => p.Label), Is.EqualTo(new[] { "Minions and camps", "Kills and shutdowns", "Objectives", "Gold over time", "The rest" }));
            Assert.That(roles.GoldSources.HasTheirs, Is.True, "the lane opponents' beside yours");
            Assert.That(roles.GoldSources.Caption, Does.Contain("Riot's figures"));
            Assert.That(roles.HasFarm, Is.True, roles.FarmText);
            Assert.That(roles.FarmText, Does.StartWith("One lane's minions you took:"));
            Assert.That(roles.FarmRows.Count(r => r.Strong), Is.EqualTo(3), "three phases");
            Assert.That(roles.FarmTrend, Is.Not.Empty);
            Assert.That(roles.FarmChampions[0].Label, Is.EqualTo("All champions"));
            Assert.That(roles.MapTime, Is.Not.Null, roles.MapTimeText);
            Assert.That(roles.MapTime!.Heat, Is.Not.Empty);
            Assert.That(roles.MapTime.Zones.Count(z => z.Strong), Is.EqualTo(7), "every zone");
            Assert.That(roles.MapTimeText, Does.StartWith("You spent"));
            roles.SetTimePhaseCommand.Execute("early");
            Assert.That((roles.IsTimeEarly, roles.IsTimeWholeGame), Is.EqualTo((true, false)));
            Assert.That(roles.MapTime, Is.Not.Null, "laning");
            roles.SetTimeGamesCommand.Execute("losses");
            Assert.That(roles.IsTimeLosses, Is.True);
            Assert.That(roles.MapTimeText, Is.Not.Empty);
            roles.SetTimeGamesCommand.Execute("all");
            roles.SetTimePhaseCommand.Execute("all");
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsGoldSources" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(8);
            Capture("88d-roles-gold-sources");
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsFarm" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(8);
            Capture("88e-roles-cs-efficiency");
            var heat = window.GetVisualDescendants().OfType<MapHeat>().First(h => h.Name == "MapHeat" && h.IsEffectivelyVisible);
            heat.BringIntoView();
            UiTestHost.Settle(8);
            var hottest = roles.MapTime.Heat.MaxBy(c => c.Weight)!;
            var cellSize = heat.Bounds.Width / MapTimeTrends.Cells;
            window.MouseMove(heat.TranslatePoint(new Point((hottest.Column + 0.5) * cellSize, (hottest.Row + 0.5) * cellSize), window)!.Value);
            UiTestHost.Settle(2);
            Assert.That(heat.HoverIndex, Is.GreaterThanOrEqualTo(0), "a cell's text");
            Capture("88f-roles-time-on-map");
            window.MouseMove(new Point(2, 2));
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsEarly" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            Capture("74-insights-early-game");
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);

            // Matchups: lane opponents faced twice or more, the ones you beat and lose to, and who you played with.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.MatchupInsights));
            var matchups = Vm.MatchupInsights!;
            Assert.That(matchups.Beats.Select(o => o.Name), Does.Contain("Syndra"), "3W 0L in lane against her");
            var syndra = matchups.LaneOpponents.First(o => o.Name == "Syndra");
            Assert.That((syndra.GamesText, syndra.RecordText), Is.EqualTo(("3 games", "3W 0L")));
            // As bars of the gold lead at 15 on one scale, best first, with a square per game.
            var leads = matchups.LaneOpponents.Select(o => o.GoldLead).Where(double.IsFinite).ToList();
            Assert.That(leads, Is.Ordered.Descending);
            Assert.That(matchups.LaneOpponents.Select(o => o.GoldRange).Distinct().Count(), Is.EqualTo(1));
            Assert.That(syndra.Pips.Count(p => p.Win == true), Is.EqualTo(3));
            Assert.That(syndra.Pips[0].Detail, Does.Contain("Victory"));
            Assert.That(matchups.Teammates[0].WinRate, Is.InRange(0, 1));
            // Played with: the teammate in every third game; clicking lists those games.
            Assert.That(matchups.Teammates[0].RiotId, Is.EqualTo("Teammate1#NA1"));
            Assert.That(matchups.TeammatesText, Does.StartWith("You've played most with Teammate1#NA1"));
            Assert.That(matchups.Teammates[0].StatsText, Does.Contain("KDA"), "their own numbers in your games");
            // Nemesis, duo partners and played against.
            Assert.That(matchups.NemesisText, Is.Not.Empty);
            Assert.That(matchups.Nemeses.Select(n => n.WinRate), Is.All.LessThan(0.5));
            Assert.That(matchups.Nemeses.Select(n => n.WinRate), Is.Ordered);
            Assert.That((matchups.Nemeses[0].Name, matchups.Nemeses[0].RecordText), Is.EqualTo(("Katarina", "0W 2L")));
            Assert.That(matchups.Nemeses[0].DetailText, Does.StartWith("Mostly Middle · killed you"));
            Assert.That(matchups.Nemeses.Select(n => n.DetailText), Has.All.Contain("KDA"));
            Assert.That(matchups.Rivals[0].RiotId, Is.EqualTo("Rival2#NA1"), "the opponent in every fourth game");
            Assert.That(matchups.RivalsText, Does.StartWith("You've met Rival2#NA1 most"));
            Assert.That(matchups.PartnersTitle, Does.StartWith("When you play Mid"));
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("89-matchups");
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsNemesis" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            Capture("89b-matchups-nemesis");
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsPlayedAgainst" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            Capture("89c-matchups-played-against");
            UiTestHost.Run(() => matchups.Teammates[0].OpenCommand.ExecuteAsync(null));
            Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Games));
            Assert.That(Vm.Games!.HasWithPlayer, Is.True);
            Assert.That(Vm.Games.Games.All(g => g.Match.Players.Any(p => p.Puuid == "duo-friend")), Is.True);
            Assert.That(Vm.Games.Games.Count, Is.GreaterThanOrEqualTo(2));
            Vm.Games.ClearWithPlayerCommand.Execute(null);
            // Played against: the games against them.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.MatchupInsights));
            UiTestHost.Run(() => Vm.MatchupInsights!.Rivals[0].OpenCommand.ExecuteAsync(null));
            Assert.That(Vm.Games.WithPlayerText, Is.EqualTo("Against Rival2#NA1"));
            Assert.That(Vm.Games.Games.All(g => g.Match.Players.Any(p => p.Puuid == "repeat-rival" && p.Team == 200)), Is.True);
            Assert.That(Vm.Games.Games.Count, Is.GreaterThanOrEqualTo(2));
            Vm.Games.ClearWithPlayerCommand.Execute(null);
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Insights));

            var devicesDir = Path.Combine(UiTestHost.ScreenshotDirectory, "devices");
            Directory.CreateDirectory(devicesDir);
            CloseWindow(_window);
            _window = null;
            // Rank, Insights, the calendar and notifications on an iPhone, an iPad and Android's phone, rail and drawer.
            foreach (var device in Devices.Where(d => d.Name is "iphone" or "ipad-mini" or "android-phone" or "android-tablet" or "android-tablet-landscape"))
            {
                var android = device.Name.StartsWith("android-", StringComparison.Ordinal);
                DeviceInfo.IsTouch = true;
                DeviceInfo.IsAndroid = android;
                DeviceInfo.IsPhone = device.Phone && !android;
                var deviceView = new MainView { DataContext = Vm };
                var deviceWindow = new Window { Content = deviceView, Width = device.Width, Height = device.Height };
                deviceWindow.Show();
                try
                {
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Rank));
                    UiTestHost.Settle(6);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-rank.png"));
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Insights));
                    UiTestHost.Settle(6);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-insights.png"));
                    deviceWindow.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsWhen").BringIntoView();
                    UiTestHost.Settle(4);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-insights-when.png"));
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.RoleInsights));
                    UiTestHost.Settle(6);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-roles.png"));
                    deviceWindow.GetVisualDescendants().OfType<Border>().First(b => b.Name == "RolesLeads" && b.IsEffectivelyVisible).BringIntoView();
                    UiTestHost.Settle(4);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-roles-leads.png"));
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.MatchupInsights));
                    UiTestHost.Settle(6);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-matchups.png"));
                    UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
                    UiTestHost.Settle(6);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-games-calendar.png"));
                    Vm.ToggleNotificationsCommand.Execute(null);
                    UiTestHost.Settle(4);
                    deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-notifications.png"));
                    if (android)
                    {
                        // Android's back closes the notifications, then goes back from the page.
                        var back = new RoutedEventArgs(TopLevel.BackRequestedEvent);
                        deviceWindow.RaiseEvent(back);
                        UiTestHost.Settle(3);
                        Assert.That((back.Handled, Vm.IsNotificationsOpen), Is.EqualTo((true, false)), device.Name + ": back closes the notifications");
                        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Games));
                        // My history's pages are in the rail and the drawer, named, and in More on a phone.
                        if (Vm.ShowSidebar)
                            Assert.That(new[] { "NavGames", "NavRank", "NavInsights", "NavRoleInsights", "NavMatchupInsights" }.Select(n => deviceView.FindControl<RadioButton>(n)!.IsEffectivelyVisible), Is.All.True, device.Name);
                    }
                    else Vm.CloseNotificationsCommand.Execute(null);
                    Vm.ToggleMoreCommand.Execute(null);
                    UiTestHost.Settle(4);
                    if (device.Phone) deviceWindow.CaptureRenderedFrame()?.Save(Path.Combine(devicesDir, $"{device.Name}-more.png"));
                    Vm.IsMoreOpen = false;
                }
                finally
                {
                    CloseWindow(deviceWindow);
                    DeviceInfo.IsTouch = false;
                    DeviceInfo.IsPhone = false;
                    DeviceInfo.IsAndroid = false;
                }
            }
            window = Window();
        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// A game's key moments under its gold chart (pointing at one lights its mark, and the other way round) and its
    /// objectives; Insights' Objectives card and Week in review; the Monday notification opening the week.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Key_moments_objectives_and_the_week_in_review()
    {
        var window = Window();
        ConnectTestAccount();
        try
        {
            Riot.JungleGames = 4;
            MainWindowViewModel.FetchTimelinesInBackground = true;
            try
            {
                UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
                var rift = Vm.RiotHistory.Matches.Count(MainWindowViewModel.HasLanes);
                WaitFor(() => Vm.LaneReports.Count == rift && Vm.TimelinesPending == 0);
            }
            finally
            {
                MainWindowViewModel.FetchTimelinesInBackground = false;
            }

            // A jungle game: its turning points, in time order, each marked on the gold chart.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            Vm.Games!.ChampionQuery = "lee";
            UiTestHost.Settle(4);
            var game = Vm.Games.Games[0];
            game.IsExpanded = true;
            WaitFor(() => game.HasTimeline);
            var timeline = game.Timeline!;
            Assert.That(timeline.Moments.Items.Select(m => (m.TimeText, m.Text, m.YouText)), Is.EqualTo(new[]
            {
                ("5:00", "First blood for your team", "you were in on it"), ("5:30", "Void Grubs · their team", "you weren't in it"),
                ("11:40", "First dragon · your team", "you were in on it"), ("15:00", "Rift Herald · your team", "you were in on it"),
                ("23:20", "Baron Nashor · their team", "you weren't in it"),
            }));
            Assert.That(timeline.GoldMarkers.Select(m => (m.X, m.Good)), Is.EqualTo(timeline.Moments.Items.Select(m => (m.Moment.T / 60.0, m.Moment.Ours))));
            Assert.That(timeline.GoldMarkers[4].Strong, Is.True, "Baron");
            UiTestHost.Settle(6);
            // The game's chart. A refresh still running in the background can rebuild the list (the game stays expanded):
            // follow the game by its match.
            TrendChart? found = null;
            WaitFor(() => (found = window.GetVisualDescendants().OfType<TrendChart>()
                .FirstOrDefault(c => c.Name == "GoldChart" && c.IsEffectivelyVisible && c.DataContext is GameRowViewModel g && g.Match.Id == game.Match.Id)) is not null);
            Assert.That(found, Is.Not.Null, "the expanded game's gold chart");
            var chart = found!;
            game = (GameRowViewModel)chart.DataContext!;
            timeline = game.Timeline!;
            timeline.Moments.Items[2].Point();
            Assert.That(chart.HighlightedMarker, Is.EqualTo(2), "the line lights its mark");
            timeline.Moments.Items[2].Leave();
            Assert.That(chart.HighlightedMarker, Is.EqualTo(-1));
            chart.HighlightedMarker = 4;
            Assert.That(timeline.Moments.Items.Select(m => m.IsHighlighted), Is.EqualTo(new[] { false, false, false, false, true }), "the mark lights its line");
            // The objectives: each team's count, the first, and your part (no team figures in the made-up games: the timeline's).
            Assert.That(timeline.Objectives.Select(o => (o.Label, o.ScoreText)), Is.EqualTo(new[]
            {
                ("Dragons", "1–0"), ("Void Grubs", "0–3"), ("Rift Herald", "1–0"), ("Baron Nashor", "0–1"),
            }));
            Assert.That(timeline.Objectives[0].DetailText, Is.EqualTo("first: your team, 11:40 · you were in on 1 of your team's 1"));
            // The game on one time axis: a row each for kills, deaths, objectives, items and levels; a mark shows its line.
            Assert.That(timeline.HasEventRows, Is.True);
            Assert.That(timeline.EventRows.Select(r => r.Label), Is.EqualTo(new[] { "Kills", "Deaths", "Objectives", "Items", "Levels" }));
            Assert.That(timeline.EventRows[2].Marks.Where(m => m.Shape == EventShape.Diamond).Select(m => m.Good).Distinct().Count(), Is.EqualTo(2), "monsters both teams took");
            Assert.That(timeline.EventRows[2].Marks.Single(m => m.Big).Detail, Is.EqualTo("23:20 · Baron Nashor · their team"));
            Assert.That(timeline.EventRows[4].Marks.Select(m => m.Detail), Has.Some.EndsWith("Level 6"));
            var events = window.GetVisualDescendants().OfType<EventTimeline>().First(t => t.IsEffectivelyVisible && t.DataContext is GameRowViewModel g && g.Match.Id == game.Match.Id);
            events.BringIntoView();
            UiTestHost.Settle(4);
            // The plot starts after the labels: find the mark by moving along its row.
            for (var x = 0.0; x < events.Bounds.Width && events.HoverText.Length == 0; x += 2)
                window.MouseMove(events.TranslatePoint(new Point(x, 2 * 24 + 12), window)!.Value);
            Assert.That(events.HoverText, Does.Contain(" · "), "a mark's line");
            Capture("83c-games-timeline");
            window.MouseMove(new Point(2, 2));
            // Gold on hand: the line falling at each trip to the shop, the items along the top, kills and deaths on it.
            Assert.That(timeline.HasPurse, Is.True, "a version 5 timeline");
            var purse = timeline.Purse!;
            Assert.That(purse.Stops[0].Detail, Does.Contain("Starting items"));
            Assert.That(purse.Stops.Skip(1).Select(st => st.Detail), Has.All.Contain("Bought"));
            Assert.That(purse.Marks.Any(m => m.Shape == EventShape.Cross), Is.True, "the deaths");
            Assert.That(purse.Marks.Where(m => m.Shape == EventShape.Cross).Select(m => m.Detail), Has.All.Contain("Killed by"));
            Assert.That(purse.Marks.Any(m => m.OnStrip), Is.True, "objectives along the bottom");
            Assert.That(purse.ComparePoints, Is.Not.Empty, "the lane opponent's line");
            Assert.That(purse.Summary, Is.Not.Empty);
            var purseChart = window.GetVisualDescendants().OfType<PurseChart>().First(c => c.IsEffectivelyVisible && c.DataContext is GameRowViewModel g && g.Match.Id == game.Match.Id);
            purseChart.BringIntoView();
            UiTestHost.Settle(6);
            // An item icon along the top shows its trip.
            for (var x = 0.0; x < purseChart.Bounds.Width && !purseChart.HoverText.Contains("Bought"); x += 2)
                window.MouseMove(purseChart.TranslatePoint(new Point(x, 14), window)!.Value);
            Assert.That(purseChart.HoverText, Does.Contain("Bought"));
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "GoldOnHand" && sp.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(6);
            Capture("83d-games-gold-on-hand");
            window.MouseMove(new Point(2, 2));
            // Where your gold came from, CS efficiency by phase, and where you spent your time, beside your lane opponent.
            Assert.That(timeline.HasGoldSources, Is.True);
            Assert.That(timeline.GoldSources!.Mine.Sum(p => p.Value), Is.GreaterThan(0));
            Assert.That(timeline.GoldSources.HasTheirs, Is.True);
            Assert.That(timeline.HasFarm, Is.True);
            Assert.That(timeline.FarmSummary, Is.Not.Empty);
            Assert.That(timeline.HasMapTime, Is.True);
            Assert.That(timeline.MapTime!.Summary, Does.StartWith("You spent"));
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "GameGoldSources" && sp.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(6);
            Capture("83e-games-gold-and-farm");
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "GameMapTime" && sp.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(6);
            Capture("83f-games-time-on-map");
            // The key moments list is folded away: marked on the gold chart, listed on request.
            var momentsList = window.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Name == "MomentsList" && c.DataContext is GameRowViewModel g && g.Match.Id == game.Match.Id);
            var listed = ((GameRowViewModel)momentsList.DataContext!).Timeline!.Moments;
            Assert.That(momentsList.IsVisible, Is.False);
            Assert.That(listed.ListButtonText, Is.EqualTo("Show as a list"));
            listed.ToggleListCommand.Execute(null);
            UiTestHost.WaitUntil(() => momentsList.IsVisible);
            Assert.That(momentsList.IsVisible, Is.True, $"the list is shown (show {listed.ShowList}, same {ReferenceEquals(((GameRowViewModel)momentsList.DataContext!).Timeline!.Moments, listed)})");
            Assert.That(listed.ListButtonText, Is.EqualTo("Hide the list"));
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "KeyMoments" && sp.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("83-games-key-moments");
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "GameObjectives" && sp.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(6);
            Capture("83b-games-objectives");
            chart.HighlightedMarker = -1;
            Vm.Games.ChampionQuery = "";

            // The Roles page: objectives over the role's games (the jungle games take every kind; mid ones only dragons).
            UiTestHost.Run(() => Vm.NavigateAsync(Section.RoleInsights));
            var roles = Vm.RoleInsights!;
            WaitFor(() => roles.HasObjectives);
            Assert.That(roles.ObjectiveRows.Select(t => t.Label), Is.EqualTo(new[] { "Dragons" }), "the mid games");
            roles.SetRoleCommand.Execute(roles.RoleOptions.First(o => Equals(o.Value, Position.Jungle)));
            Assert.That(roles.ObjectiveRows.Select(t => t.Label), Is.SupersetOf(new[] { "Dragons", "Void Grubs", "Rift Herald", "Baron Nashor" }));
            Assert.That(roles.ObjectiveBars, Is.Not.Empty);
            Assert.That(roles.ObjectivesCoverageText, Does.StartWith("From "));
            UiTestHost.Settle(6);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsObjectives" && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("84-insights-objectives");
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);

            // Insights: the week in review at the top.
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Insights));
            var insights = Vm.Insights!;
            Assert.That(insights.HasWeek, Is.True);
            Assert.That(insights.WeekTiles[0].Label, Is.EqualTo("Games"));
            // A column a day, a square a game.
            Assert.That(insights.WeekDays, Has.Count.EqualTo(7));
            Assert.That(insights.WeekDays.Sum(d => d.Pips.Count).ToString(), Is.EqualTo(insights.WeekTiles[0].Value));
            Assert.That(insights.WeekChampions.All(c => !double.IsNaN(c.WinRate)), Is.True);
            Assert.That(insights.WeekText, Does.Contain(" in "));
            var shown = insights.WeekLabel;
            if (insights.CanOlderWeek)
            {
                insights.OlderWeekCommand.Execute(null);
                Assert.That(insights.WeekLabel, Is.Not.EqualTo(shown));
                insights.NewerWeekCommand.Execute(null);
                Assert.That(insights.WeekLabel, Is.EqualTo(shown));
            }
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("85-insights-week");
            // Wide: the days beside the tiles and stats. Games a week is a count, so its bars take the accent colour.
            var body = window.GetVisualDescendants().OfType<SideBySide>().First(p => p.Name == "WeekBody");
            Assert.That(body.Bounds.Width, Is.GreaterThanOrEqualTo(body.WideAt));
            var (days, rest) = (body.Children[0], body.Children[1]);
            Assert.That(rest.Bounds.X, Is.GreaterThanOrEqualTo(days.Bounds.Right), "side by side");
            Assert.That(rest.Bounds.Y, Is.LessThan(days.Bounds.Bottom), "side by side");
            Assert.That(insights.WeekBars.Select(b => b.ColorHex).Distinct(), Is.EqualTo(new[] { Palette.Gold }));
            Assert.That(insights.FilterSummary, Is.EqualTo("Summoner's Rift · All roles"));

            // Monday: the week before, in a notification that opens it. (A newly connected account's week isn't news.)
            var prefs = UiTestHost.Services.GetRequiredService<PreferencesStore>();
            Assert.That(Vm.Notifications.Any(n => n.Stored.Kind == NotificationKind.Weekly), Is.False);
            var lastWeek = WeeklyReview.Monday(DateTime.Now).AddDays(-7);
            var hadGames = WeeklyReview.For(Vm.RiotHistory, Vm.RiotAccount!.Puuid, lastWeek, Vm.LpByMatch()) is not null;
            prefs.Set("riot.weeklyReviewed", new Dictionary<string, string> { [Vm.RiotAccount!.Puuid] = "2020-01-06" });
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            var weekly = Vm.Notifications.Where(n => n.Stored.Kind == NotificationKind.Weekly).ToList();
            Assert.That(weekly, Has.Count.EqualTo(hadGames ? 1 : 0));
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            Assert.That(Vm.Notifications.Count(n => n.Stored.Kind == NotificationKind.Weekly), Is.EqualTo(weekly.Count), "once a week");
            if (hadGames)
            {
                Assert.That(weekly[0].Title, Does.StartWith("Your week: "));
                insights.OlderWeekCommand.Execute(null);
                UiTestHost.Run(() => Vm.OpenNotificationCommand.ExecuteAsync(weekly[0]));
                Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Insights));
                Assert.That(insights.WeekLabel, Is.EqualTo(InsightsViewModel.WeekName(lastWeek)));
            }
        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// Support, jungle and ARAM games: their own figures in the game and a card on the Roles page; Match history looks for new
    /// games when it's opened.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Support_jungle_and_aram_games_get_their_own_views()
    {
        var window = Window();
        ConnectTestAccount();
        try
        {
            // Support: a few older games as Thresh. The game's timeline swaps CS for the support's figures (the quest race,
            // the bottom lane pair, vision), with roams, a death caught out and the wards before the dragon; Insights has a
            // Support card with the ADCs played with.
            Riot.SupportGames = 4;
            Riot.JungleGames = 4;
            MainWindowViewModel.FetchTimelinesInBackground = true;
            try
            {
                UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
                var rift = Vm.RiotHistory.Matches.Count(MainWindowViewModel.HasLanes);
                WaitFor(() => Vm.LaneReports.Count == rift && Vm.TimelinesPending == 0);
            }
            finally
            {
                MainWindowViewModel.FetchTimelinesInBackground = false;
            }
            Assert.That(Vm.LaneReports.Count(r => r.Support is not null), Is.EqualTo(4));
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            Vm.Games!.ChampionQuery = "thresh";
            UiTestHost.Settle(4);
            var supportGame = Vm.Games.Games[0];
            Assert.That(supportGame.Me.ChampionName, Is.EqualTo("Thresh"));
            supportGame.IsExpanded = true;
            WaitFor(() => supportGame.HasTimeline);
            var supportTimeline = supportGame.Timeline!;
            Assert.That(supportTimeline.IsSupport, Is.True);
            Assert.That(supportTimeline.Stats.Select(t => t.Label), Is.EqualTo(new[]
            {
                "Bottom lane gold at 10", "XP at 10", "Bottom lane gold at 15", "XP at 15", "Level 6", "Support quest", "Vision score", "Wards placed",
                "Control wards", "Wards destroyed", "Healing and shielding on allies", "Allies saved",
            }));
            Assert.That(supportTimeline.Stats.Single(t => t.Label == "Support quest").Difference, Is.EqualTo("0:40 sooner"));
            Assert.That(supportTimeline.ChartTitle, Is.EqualTo("Bottom lane gold lead over Caitlyn and Lulu"));
            Assert.That(supportTimeline.CsChartTitle, Is.EqualTo("Wards placed: lead over Lulu"));
            Assert.That(supportTimeline.Roams.Select(r => (r.TimeText, r.Text)), Is.EqualTo(new[] { ("6:00–9:00", "1 takedown") }));
            Assert.That(supportTimeline.CaughtOut.Select(c => (c.TimeText, c.CauseText)), Is.EqualTo(new[] { ("23:20", "Caught out in their jungle") }));
            Assert.That(supportTimeline.Setups.Select(st => (st.Label, st.WardsText)), Is.EqualTo(new[] { ("Dragon", "Your wards: 2 · team 2 · theirs 0") }));
            // An opened game's details are built on the next layout pass (a collapsed row doesn't build them).
            UiTestHost.Settle(2);
            Assert.That(window.GetVisualDescendants().OfType<StackPanel>().Any(sp => sp.Name == "SupportGame" && sp.IsEffectivelyVisible), Is.True);
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("75-games-support");
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "SupportGame").BringIntoView();
            UiTestHost.Settle(6);
            Capture("75-games-support-roams");
            Vm.Games.ChampionQuery = "";
            UiTestHost.Run(() => Vm.NavigateAsync(Section.RoleInsights));
            var supportInsights = Vm.RoleInsights!;
            supportInsights.SetRoleCommand.Execute(supportInsights.RoleOptions.First(o => Equals(o.Value, Position.Support)));
            WaitFor(() => supportInsights.HasSupport);
            Assert.That(supportInsights.SupportCoverageText, Is.EqualTo("From 4 support games, 4 of them with timelines."));
            Assert.That(supportInsights.SupportTiles.Select(t => t.Label), Is.EqualTo(new[]
            {
                "Vision a minute", "Vision score", "Control wards", "Kill participation", "Healing and shielding", "Allies saved", "Quest in time",
                "Support quest", "Bottom lane gold at 15", "Roams", "Caught out", "Dragon setup",
            }));
            Assert.That(supportInsights.SupportPartners.Select(p => p.Name), Is.EqualTo(new[] { "Jinx" }));
            Assert.That(supportInsights.EarlyTiles.Select(t => t.Label), Does.Not.Contain("CS at 10"), "a support's CS says little");
            UiTestHost.Settle(6);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsSupport" && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("76-insights-support");
            supportInsights.SetRoleCommand.Execute(supportInsights.RoleOptions[0]);
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);

            // Jungle: a few older games as Lee Sin. The game's timeline swaps lane CS for jungle CS against their jungler, with
            // the ganks (yours and theirs) and the epic monsters; every game has a map of where you died. Insights has a Jungle
            // card and a death map over the games shown.
            Assert.That(Vm.LaneReports.Count(r => r.Jungle is not null), Is.EqualTo(4));
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            Vm.Games!.ChampionQuery = "lee";
            UiTestHost.Settle(4);
            var jungleGame = Vm.Games.Games[0];
            Assert.That(jungleGame.Me.ChampionName, Is.EqualTo("Lee Sin"));
            jungleGame.IsExpanded = true;
            WaitFor(() => jungleGame.HasTimeline);
            var jungleTimeline = jungleGame.Timeline!;
            Assert.That(jungleTimeline.IsJungle, Is.True);
            Assert.That(jungleTimeline.Stats.Select(t => t.Label), Is.SupersetOf(new[] { "Jungle CS at 4", "Jungle CS at 10", "Ganks before 14:00", "Camps on their side", "Scuttle crabs", "Buffs stolen" }));
            Assert.That(jungleTimeline.Stats.Select(t => t.Label), Does.Not.Contain("CS at 10"));
            Assert.That(jungleTimeline.Stats.Single(t => t.Label == "Jungle CS at 4").Value, Is.EqualTo("24 vs 20"));
            Assert.That(jungleTimeline.CsChartTitle, Is.EqualTo("Jungle CS lead over Vi"));
            Assert.That(jungleTimeline.Ganks.Select(g => (g.TimeText, g.Text)), Is.EqualTo(new[]
            {
                ("5:00", "Top · 1 takedown"), ("6:00", "Mid · nothing came of it"), ("9:20", "Bot · 1 takedown · you died"),
            }));
            Assert.That(jungleTimeline.GankSummary, Is.EqualTo("3 ganks before 14:00, 1 with a takedown and no death."));
            Assert.That(jungleTimeline.TheirGankSummary, Is.EqualTo("Vi: 2 ganks before 14:00 (Top 1, Mid 1)."), "dying at mid to our mid side counts as theirs");
            Assert.That(jungleTimeline.Epics.Select(e => (e.TimeText, e.TeamText, e.WardsText)), Is.EqualTo(new[]
            {
                ("5:30", "Their team", "You weren't there"), ("11:40", "Your team", "You were in on it"), ("15:00", "Your team", "You were in on it"), ("23:20", "Their team", "You weren't there"),
            }));
            Assert.That(jungleTimeline.Epics[0].Label, Does.EndWith("×3"), "the grubs taken together are one");
            var gameMap = jungleTimeline.DeathMap!;
            Assert.That((gameMap.HasMarks, gameMap.Dots.Count, gameMap.MapUrl), Is.EqualTo((true, 2, AssetUrls.Map(Vm.Game.Version, 11))));
            gameMap.ShowTakedownMarksCommand.Execute(null);
            Assert.That(gameMap.Dots.Count, Is.EqualTo(3));
            gameMap.ShowDeathMarksCommand.Execute(null);
            UiTestHost.Settle(2); // the opened game's details are built on the next layout pass
            Assert.That(window.GetVisualDescendants().OfType<StackPanel>().Any(sp => sp.Name == "JungleGame" && sp.IsEffectivelyVisible), Is.True);
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("80-games-jungle");
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "JungleGame").BringIntoView();
            UiTestHost.Settle(6);
            Capture("80-games-jungle-ganks");
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "GameDeathMap" && sp.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            Capture("80-games-death-map");
            Vm.Games.ChampionQuery = "";
            UiTestHost.Run(() => Vm.NavigateAsync(Section.RoleInsights));
            var jungleInsights = Vm.RoleInsights!;
            jungleInsights.SetRoleCommand.Execute(jungleInsights.RoleOptions.First(o => Equals(o.Value, Position.Jungle)));
            WaitFor(() => jungleInsights.HasJungle);
            Assert.That(jungleInsights.JungleCoverageText, Is.EqualTo("From 4 jungle games, 4 of them with timelines."));
            Assert.That(jungleInsights.JungleTiles.Select(t => t.Label), Is.EqualTo(new[]
            {
                "Jungle CS at 4", "Jungle CS at 10", "Ganks", "Enemy jungler's ganks", "Dragons", "Void Grubs", "Rift Herald", "Baron Nashor",
                "Camps on their side", "Scuttle crabs", "Buffs stolen", "On spawn",
            }));
            Assert.That(jungleInsights.JungleTiles[0].Value, Is.EqualTo("+4.0"));
            Assert.That(jungleInsights.GankBars.Select(b => (b.Label, b.Value)), Is.EqualTo(new[] { ("Top", 4.0), ("Mid", 4.0), ("Bot", 4.0) }));
            Assert.That(jungleInsights.ShowDeathMap, Is.True);
            Assert.That(jungleInsights.DeathMapCoverageText, Is.EqualTo("From 4 of 4 games with places (timelines on the device)."));
            Assert.That(jungleInsights.DeathMap!.Dots, Has.Count.EqualTo(8));
            Assert.That(jungleInsights.DeathMap.Legend.Select(l => l.CountText), Is.EqualTo(new[] { "4", "4", "0" }));
            UiTestHost.Settle(6);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsJungle" && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("81-insights-jungle");
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsDeathMap" && b.IsEffectivelyVisible).BringIntoView();
            UiTestHost.Settle(10);
            Capture("82-insights-death-map");
            jungleInsights.SetRoleCommand.Execute(jungleInsights.RoleOptions[0]);
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);

            // ARAM: the ARAM games' timelines came in with the rest. An ARAM game shows your share of your team's damage and
            // what you took, the comps, the teamfights and the towers on the gold chart; Insights → ARAM sums them up.
            Assert.That(Vm.AramReports.Count, Is.EqualTo(Vm.RiotHistory.Matches.Count(AramReport.IsAram)));
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
            Vm.Games!.ChampionQuery = "lux";
            UiTestHost.Settle(4);
            var aramGame = Vm.Games.Games.First(g => g.Match.Map == 12);
            aramGame.IsExpanded = true;
            WaitFor(() => aramGame.HasTimeline);
            var aramTimeline = aramGame.Timeline!;
            Assert.That(aramTimeline.IsAram, Is.True);
            Assert.That(aramTimeline.Stats.Select(t => t.Label).Take(8), Is.EqualTo(new[]
            {
                "Share of team damage", "Share of damage taken", "Share of crowd control", "Towers", "First legendary item", "Second legendary item", "Time dead", "Snowball hits",
            }));
            Assert.That(aramTimeline.Stats[0].Difference, Is.EqualTo("#1 of 10"));
            Assert.That((aramTimeline.Stats[3].Value, aramTimeline.Stats[3].Difference), Is.EqualTo(("2–1", "inhibitors 1–0")));
            Assert.That(aramTimeline.AramFightSummary, Is.EqualTo("Won 2 of 3 fights, in on 3."));
            Assert.That(aramTimeline.AramFights.Select(f => (f.TimeText, f.ScoreText, f.ResultText, f.YouText)), Is.EqualTo(new[]
            {
                ("5:00–5:15", "2–1", "Won", "1 kill · 1 assist"), ("12:00–12:18", "1–2", "Lost", "1 assist · you died"), ("18:20–18:38", "3–1", "Won", "1 kill · 2 assists"),
            }));
            Assert.That(aramTimeline.AramJobText, Does.StartWith("Your job: Carry"));
            Assert.That(aramTimeline.AramTheirCompText, Does.Contain("2 frontline"));
            Assert.That(aramTimeline.GoldMarkers, Has.Count.EqualTo(4));
            UiTestHost.Settle(2); // the opened game's details are built on the next layout pass
            Assert.That(window.GetVisualDescendants().OfType<StackPanel>().Any(sp => sp.Name == "AramGame" && sp.IsEffectivelyVisible), Is.True);
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("77-games-aram");
            window.GetVisualDescendants().OfType<StackPanel>().First(sp => sp.Name == "AramGame").BringIntoView();
            UiTestHost.Settle(6);
            Capture("77-games-aram-fights");
            Vm.Games.ChampionQuery = "";
            UiTestHost.Run(() => Vm.NavigateAsync(Section.RoleInsights));
            var aramInsights = Vm.RoleInsights!;
            aramInsights.SetRoleCommand.Execute(aramInsights.RoleOptions.Last());
            WaitFor(() => aramInsights.HasAram);
            Assert.That(aramInsights.AramCoverageText, Is.EqualTo("From 5 ARAM games, 5 of them with timelines."));
            Assert.That(aramInsights.AramTiles.Select(t => t.Label), Is.EqualTo(new[]
            {
                "Share of team damage", "Share of damage taken", "Deaths", "Teamfights won", "In on fights", "First legendary item", "Snowball hits", "Poro explosions",
            }));
            Assert.That(aramInsights.AramTiles.Single(t => t.Label == "Teamfights won").Value, Is.EqualTo("67%"));
            Assert.That(aramInsights.AramFrontlineBars.Select(b => b.Label), Is.EqualTo(new[] { "None", "1", "2", "3+" }));
            Assert.That(aramInsights.AramDamagePoints, Has.Count.EqualTo(3));
            Assert.That(aramInsights.ShowEarly, Is.False);
            UiTestHost.Settle(6);
            window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "InsightsAram" && b.IsEffectivelyVisible).BringIntoView();
            Vm.Toasts.Clear();
            UiTestHost.Settle(10);
            Capture("78-insights-aram");
            aramInsights.SetRoleCommand.Execute(aramInsights.RoleOptions.First(o => Equals(o.Value, Position.Middle)));
            window.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).ToList().ForEach(v => v.Offset = default);

            // Match history looks for new games when it's opened (not again within two minutes), with a bar over the list
            // while it does.
            MainWindowViewModel.RefreshOnVisit = true;
            MainWindowViewModel.VisitGap = TimeSpan.Zero;
            try
            {
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
                var refreshes = Riot.Refreshes;
                var gate = Riot.HistoryGate = new TaskCompletionSource();
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
                WaitFor(() => Vm.IsRiotBusy && Vm.RiotHistory.Pending == 3);
                Assert.That(Riot.Refreshes, Is.EqualTo(refreshes + 1));
                Assert.That(Vm.RiotFetchText, Is.EqualTo("Fetching 3 new games…"));
                UiTestHost.Settle(6);
                Assert.That(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "GamesFetching").IsEffectivelyVisible, Is.True);
                Vm.Toasts.Clear();
                UiTestHost.Settle(4);
                Capture("79-games-fetching");
                gate.SetResult();
                Riot.HistoryGate = null;
                WaitFor(() => !Vm.IsRiotBusy);
                UiTestHost.Settle(4);
                Assert.That(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "GamesFetching").IsEffectivelyVisible, Is.False);

                MainWindowViewModel.VisitGap = TimeSpan.FromMinutes(2);
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Games));
                UiTestHost.Settle(4);
                Assert.That(Riot.Refreshes, Is.EqualTo(refreshes + 1), "just checked: not again");
            }
            finally
            {
                MainWindowViewModel.RefreshOnVisit = false;
                MainWindowViewModel.VisitGap = TimeSpan.FromMinutes(2);
                Riot.HistoryGate?.TrySetResult();
                Riot.HistoryGate = null;
            }
            Riot.SupportGames = 0;
            Riot.JungleGames = 0;
            UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
            UiTestHost.Settle(4);

        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// Stream overlays: off until turned on, then each overlay's page and live state for OBS: the W/L counter, the badge,
    /// the last game, a streak, a goal, the randomizer and a carousel.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Stream_overlays_show_your_games_in_OBS()
    {
        var window = Window();
        ConnectTestAccount();
        Riot.Solo = Promoted;
        UiTestHost.Run(() => Vm.RefreshRiotCommand.ExecuteAsync(null));
        try
        {
            // Stream overlays: in the sidebar with an account; off (nothing listening) until turned on and saved; then OBS
            // (here a plain HTTP client) gets each overlay's page and its live state. A free port, so a copy of the app running
            // on this PC doesn't get in the way.
            Assert.That(Vm.ShowOverlays, Is.True);
            Assert.That(window.GetVisualDescendants().OfType<RadioButton>().First(b => b.Name == "NavOverlays").IsVisible, Is.True);
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Overlays));
            var overlays = Vm.Overlays!;
            var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            string State(OverlayItemViewModel item) => System.Text.Json.JsonSerializer.Serialize(Vm.OverlayState(item.Item), web);
            System.Text.Json.JsonDocument StateDoc(OverlayItemViewModel item) => System.Text.Json.JsonDocument.Parse(State(item));
            // Opens an "Add" button's menu and clicks a type in it, as a person does; the menu then closes.
            static void PickFromMenu(Window window, string buttonName, string type)
            {
                UiTestHost.Settle(4);
                var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == buttonName && b.IsEffectivelyVisible);
                var flyout = (Flyout)button.Flyout!;
                flyout.ShowAt(button);
                UiTestHost.Settle(4);
                var choice = ((Control)flyout.Content!).GetVisualDescendants().OfType<Button>()
                    .First(b => b.DataContext is OverlayTypeChoice c && c.Type == type);
                choice.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                UiTestHost.Settle(4);
                Assert.That(flyout.IsOpen, Is.False, "the menu closes once a type is picked");
            }
            OverlaySettings Saved() => UiTestHost.Services.GetRequiredService<PreferencesStore>().Get<OverlaySettings?>("overlays", null)!;
            Assert.That((overlays.Enabled, Vm.OverlaysRunning, overlays.HasUnsavedChanges), Is.EqualTo((false, false, false)), "off by default, even with an account");
            Assert.That(overlays.StatusText, Is.EqualTo("Off: turn it on and press Save to use the links in OBS."));
            Assert.That(overlays.StepsOpen, Is.False, "the OBS steps start closed");

            // None to start: what each type shows, to pick one.
            Assert.That((overlays.HasItems, overlays.HasSelection), Is.EqualTo((false, false)));
            Assert.That(overlays.AddChoices.Select(c => c.Type), Is.EqualTo(OverlayTypes.All));
            Assert.That(overlays.AddChoices.All(c => c.Name.Length > 0 && c.Description.Length > 0), Is.True);
            UiTestHost.Settle(4);
            Capture("70-stream-overlays-gallery");

            // Adding one opens it: a name of its own (told apart in the list and in OBS), its own link.
            overlays.AddCommand.Execute(OverlayTypes.Record);
            var record = overlays.Selected!;
            var counter = (RecordPartViewModel)record.Content!;
            Assert.That((overlays.Items.Count, record.Name, record.IsSelected), Is.EqualTo((1, "W/L counter", true)));
            Assert.That(Saved().Items!.Single().Type, Is.EqualTo(OverlayTypes.Record), "saved at once");

            // Allowing the network changes the links to this PC's network address (or its name), not 127.0.0.1; undone, not saved.
            overlays.AllowNetwork = true;
            Assert.That((overlays.HasUnsavedChanges, overlays.SaveServerCommand.CanExecute(null), Vm.OverlaysRunning), Is.EqualTo((true, true, false)));
            if (overlays.HasNetworkHosts)
            {
                Assert.That(record.Url, Does.StartWith($"http://{overlays.NetworkHosts[0]}:"));
                Assert.That(overlays.LinkCaption, Is.EqualTo("Link (works on this PC and from another PC on your network)"));
                overlays.NetworkHost = overlays.NetworkHosts[^1];
                Assert.That(record.Url, Does.StartWith($"http://{overlays.NetworkHosts[^1]}:"), "the PC's name");
                overlays.NetworkHost = overlays.NetworkHosts[0];
            }
            overlays.UndoServerChangesCommand.Execute(null);
            Assert.That((overlays.AllowNetwork, overlays.HasUnsavedChanges), Is.EqualTo((false, false)));
            Assert.That(record.Url, Does.StartWith("http://127.0.0.1:"));
            Assert.That(overlays.LinkCaption, Is.EqualTo("Link (works on this PC)"));
            var freePort = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            freePort.Start();
            var port = ((System.Net.IPEndPoint)freePort.LocalEndpoint).Port;
            freePort.Stop();
            overlays.PortText = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            overlays.PortText = "80";
            Assert.That(overlays.PortError, Is.EqualTo("A number from 1024 to 65535."));
            overlays.PortText = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Assert.That(overlays.PortError, Is.Null);
            overlays.Enabled = true;
            Assert.That(Vm.OverlaysRunning, Is.False, "not until saved");
            Assert.That(Saved().Enabled, Is.False);
            overlays.SaveServerCommand.Execute(null);
            try
            {
                Assert.That(Vm.OverlaysRunning, Is.True, Vm.OverlayError);
                Assert.That(overlays.HasUnsavedChanges, Is.False);
                Assert.That(record.Url, Does.Match($@"^http://127\.0\.0\.1:{port}/k/[0-9a-f]{{24}}/{record.Item.Id}$"));
                Assert.That(record.Item.Id, Does.Match("^[0-9a-f]{8}$"));
                Assert.That(overlays.StatusText, Is.EqualTo("On. No overlay is open yet."));
                UiTestHost.Run(() => overlays.CopyCommand.ExecuteAsync(record.Url));
                UiTestHost.Settle(3);
                Assert.That(Vm.Toasts.Select(t => t.Message), Has.Some.EqualTo("Link copied. Paste it into the Browser Source's URL in OBS."));
                Assert.That(UiTestHost.Run(() => Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(window.Clipboard!)), Is.EqualTo(record.Url));

                // Reset: 0-0 from now. The League client's result counts at once (Riot publishes the game a minute or two
                // later); a remake never counts.
                counter.ResetCommand.Execute(null);
                Assert.That(Vm.OverlayRecordCount(record.Item.Record!), Is.EqualTo((0, 0, 0)));
                League.FinishGame(new ClientGameResult(5555001, RiotQueues.RankedSolo, true, false, DateTimeOffset.UtcNow));
                League.FinishGame(new ClientGameResult(5555002, RiotQueues.RankedSolo, false, true, DateTimeOffset.UtcNow));
                League.FinishGame(new ClientGameResult(5555003, RiotQueues.Aram, false, false, DateTimeOffset.UtcNow));
                UiTestHost.Settle(2);
                Assert.That(Vm.OverlayRecordCount(record.Item.Record!), Is.EqualTo((1, 0, 1)), "the win counts; the remake and the ARAM game (not picked) don't");
                Assert.That(counter.RecordText, Does.StartWith("1W 0L since "));
                Assert.That(counter.RecordNote, Is.EqualTo("The newest game is from the League client until Riot publishes it, a minute or two after it ends."));
                Assert.That(record.Summary, Does.Contain("1W 0L"));
                counter.Label = "Today";
                counter.ShowStreak = true;
                Assert.That(State(record), Does.Match("\"streak\":\"[0-9]+ win streak\",\"streakWin\":true"), "the streak as it stands: the games before the reset too");

                // What OBS gets: the page (no-store, transparent) and the live state over its event stream.
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
                {
                    var overlayPage = Task.Run(() => http.GetStringAsync(record.Url)).GetAwaiter().GetResult();
                    Assert.That(overlayPage, Does.Contain("EventSource"));
                    Assert.That(Task.Run(() => http.GetAsync(record.Url.Replace("/k/", "/k/0"))).GetAwaiter().GetResult().StatusCode,
                        Is.EqualTo(System.Net.HttpStatusCode.NotFound), "a wrong key gets nothing");
                    var first = Task.Run(async () =>
                    {
                        using var response = await http.GetAsync(record.Url + "/events", HttpCompletionOption.ResponseHeadersRead);
                        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
                        while (await reader.ReadLineAsync() is { } line)
                            if (line.StartsWith("data:", StringComparison.Ordinal)) return line[5..];
                        return "";
                    }).GetAwaiter().GetResult();
                    using var state = System.Text.Json.JsonDocument.Parse(first);
                    Assert.That(state.RootElement.GetProperty("kind").GetString(), Is.EqualTo("record"));
                    var data = state.RootElement.GetProperty("record");
                    Assert.That((data.GetProperty("wins").GetInt32(), data.GetProperty("losses").GetInt32(), data.GetProperty("label").GetString()),
                        Is.EqualTo((1, 0, "Today")));
                    var emblem = Task.Run(() => http.GetAsync(record.Url[..record.Url.LastIndexOf('/')] + "/emblem/gold.png")).GetAwaiter().GetResult();
                    Assert.That(emblem.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
                }

                // A second overlay, the badge: the rank, a name of the streamer's choosing, and the season record.
                overlays.AddCommand.Execute(OverlayTypes.Badge);
                var badge = overlays.Selected!;
                var badgePart = (BadgePartViewModel)badge.Content!;
                Assert.That((overlays.Items.Count, record.IsSelected, badge.Item.Id == record.Item.Id), Is.EqualTo((2, false, false)));
                badgePart.NameOverride = "tbiggs_live";
                Assert.That(State(badge), Does.Contain("\"name\":\"tbiggs_live\"").And.Contain("\"rank\":\"Gold I\"").And.Contain("\"emblem\":\"emblem/gold.png\""));
                Assert.That(State(badge), Does.Contain("43W 33L"));
                // Now and then, with transitions: what the page is given to time and animate it, and Show now.
                var timing = badge.Timing;
                Assert.That((timing.Mode.Value, timing.Transitions.Where(t => t.IsSelected).Select(t => t.Value)), Is.EqualTo(("always", new[] { "fade" })));
                Assert.That(timing.Modes.Select(m => m.Value), Is.EqualTo(new[] { "always", "periodic", "change" }));
                timing.Mode = timing.Modes.First(m => m.Value == OverlayTimingModes.Periodic);
                timing.EveryMinutes = 10;
                timing.Transitions.First(t => t.Value == "fade").IsSelected = false;
                Assert.That(timing.NoTransitionPicked, Is.True);
                timing.Transitions.First(t => t.Value == "wipe").IsSelected = true;
                timing.Transitions.First(t => t.Value == "flip").IsSelected = true;
                Assert.That((timing.NoTransitionPicked, timing.SeveralTransitions), Is.EqualTo((false, true)));
                using (var badgeState = StateDoc(badge))
                {
                    var t = badgeState.RootElement.GetProperty("timing");
                    Assert.That((t.GetProperty("mode").GetString(), t.GetProperty("everyMinutes").GetInt32(), t.GetProperty("showSeconds").GetInt32()), Is.EqualTo(("periodic", 10, 20)));
                    Assert.That(t.GetProperty("transitions").EnumerateArray().Select(x => x.GetString()), Is.EqualTo(new[] { "flip", "wipe" }));
                    Assert.That(badgeState.RootElement.GetProperty("showNow").GetInt32(), Is.Zero);
                }
                badge.ShowNowCommand.Execute(null);
                Assert.That(State(badge), Does.Contain("\"showNow\":1"));
                Assert.That(State(record), Does.Contain("\"showNow\":0"), "only that overlay");
                Assert.That(Saved().Items![1].Timing.Mode, Is.EqualTo("periodic"), "saved");

                // The list: copy, move, remove (asks first: its link stops working).
                overlays.DuplicateCommand.Execute(record);
                var copy = overlays.Selected!;
                Assert.That((overlays.Items.IndexOf(copy), copy.Name, copy.Item.Id == record.Item.Id), Is.EqualTo((1, "W/L counter 2", false)));
                Assert.That(((RecordPartViewModel)copy.Content!).Label, Is.EqualTo("Today"));
                overlays.MoveUpCommand.Execute(copy);
                Assert.That((overlays.Items.IndexOf(copy), copy.CanMoveUp, Saved().Items![0].Id), Is.EqualTo((0, false, copy.Item.Id)));
                var removingCopy = overlays.DeleteCommand.ExecuteAsync(copy);
                WaitFor(() => Vm.Dialog is not null);
                Assert.That(Vm.Dialog!.Title, Is.EqualTo("Remove W/L counter 2?"));
                Vm.Dialog.ConfirmCommand.Execute(null);
                UiTestHost.Run(() => removingCopy);
                Assert.That(overlays.Items, Is.EqualTo(new[] { record, badge }));
                Assert.That(Saved().Items!.Select(i => i.Id), Is.EqualTo(new[] { record.Item.Id, badge.Item.Id }));

                // As it opens: the OBS steps and every section closed; the list, and the W/L counter's settings.
                overlays.SelectCommand.Execute(record);
                UiTestHost.Settle(2);
                Assert.That(window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Where(x => x.Classes.Contains("disclosure")).All(x => x.IsChecked != true), Is.True);
                UiTestHost.Settle(6);
                Vm.Toasts.Clear();
                UiTestHost.Settle(2);
                Capture("67-stream-overlays");
                // The badge's On screen and transitions, open.
                overlays.SelectCommand.Execute(badge);
                UiTestHost.Settle(4);
                var timingToggle = window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(x => x.Name == "TimingToggle" && x.IsEffectivelyVisible);
                timingToggle.IsChecked = true;
                UiTestHost.Settle(4);
                timingToggle.BringIntoView();
                UiTestHost.Settle(4);
                Capture("68-stream-overlays-timing");
                timingToggle.IsChecked = false;

                // Your champion in a game: splash art behind the counter, the icon on the badge; from the League client.
                var clientWasOn = Vm.LeagueClientEnabled;
                var jinx = Vm.Game.Champions.First();
                try
                {
                    Vm.LeagueClientEnabled = false;
                    counter.Style.Champion = counter.Style.Champions.First(c => c.Value == OverlayChampionModes.Splash);
                    badgePart.Style.Champion = badgePart.Style.Champions.First(c => c.Value == OverlayChampionModes.Icon);
                    Assert.That(overlays.ChampionNote, Does.StartWith("Needs League client integration"));
                    Assert.That(counter.Style.Summary, Does.EndWith("· Splash art"));
                    Vm.LeagueClientEnabled = true;
                    // The main switch on but "Your champion on the overlays" off: the note names the item.
                    Vm.LeagueClientInGame = false;
                    Assert.That(overlays.ChampionNeedsClient, Is.True);
                    Assert.That(overlays.ChampionNote, Does.StartWith("Needs “Your champion on the overlays”"));
                    Vm.LeagueClientInGame = true;
                    Assert.That(overlays.ChampionNeedsClient, Is.False);
                    Assert.That(overlays.ChampionNote, Does.StartWith("Shows while you're in a game. The preview uses "), "an example outside a game");
                    Assert.That((counter.Art, badgePart.Art), Is.Not.EqualTo(((OverlayChampionArt?)null, (OverlayChampionArt?)null)));
                    Assert.That(State(record), Does.Contain("\"champion\":null"), "not on the stream outside a game");

                    League.SetInGame(new InGameChampion(jinx.Key, 1));
                    UiTestHost.Settle(2);
                    Assert.That(overlays.ChampionNote, Is.EqualTo($"In a game as {jinx.Name}: it's on the overlays now."));
                    using (var recordState = StateDoc(record))
                    {
                        var champion = recordState.RootElement.GetProperty("champion");
                        Assert.That(champion.GetProperty("splash").GetString(), Does.EndWith($"/centered/{jinx.Id}_1.jpg"));
                        Assert.That(champion.GetProperty("splashBase").GetString(), Does.EndWith($"/centered/{jinx.Id}_0.jpg"), "a chroma's art falls back to the base skin");
                        Assert.That(recordState.RootElement.GetProperty("style").GetProperty("champion").GetString(), Is.EqualTo("splash"));
                    }
                    Assert.That(State(badge), Does.Contain(jinx.ImageFile));
                    Assert.That(Saved().Items![0].Style.Champion, Is.EqualTo("splash"), "saved");
                    overlays.SelectCommand.Execute(record);
                    UiTestHost.Settle(2);
                    window.GetVisualDescendants().OfType<Border>().First(x => x.Name == "OverlayPreview" && x.IsEffectivelyVisible).BringIntoView();
                    UiTestHost.Settle(6);
                    Capture("69-stream-overlays-champion");

                    // The game ends: off the stream.
                    League.SetInGame(null);
                    Assert.That(State(badge), Does.Contain("\"champion\":null"));
                }
                finally
                {
                    League.SetInGame(null);
                    counter.Style.Champion = counter.Style.Champions[0];
                    badgePart.Style.Champion = badgePart.Style.Champions[0];
                }

                // The last game: pops up when a game ends, with the champion (and skin) played, from the League client's
                // end-of-game screen until Riot publishes it.
                overlays.AddCommand.Execute(OverlayTypes.LastGame);
                var lastGame = overlays.Selected!;
                Assert.That(lastGame.Timing.Mode.Value, Is.EqualTo(OverlayTimingModes.Change));
                ((LastGamePartViewModel)lastGame.Content!).ShowDuration = true;
                League.FinishGame(new ClientGameResult(5555004, RiotQueues.RankedSolo, true, false, DateTimeOffset.UtcNow, jinx.Key, 9, 2, 11, 212, 1721));
                UiTestHost.Settle(2);
                using (var lastState = StateDoc(lastGame))
                {
                    var game = lastState.RootElement.GetProperty("lastGame");
                    Assert.That((game.GetProperty("gameId").GetInt64(), game.GetProperty("result").GetString(), game.GetProperty("champion").GetString()),
                        Is.EqualTo((5555004L, "Victory", jinx.Name)));
                    Assert.That((game.GetProperty("kda").GetString(), game.GetProperty("cs").GetString(), game.GetProperty("duration").GetString()),
                        Is.EqualTo(("9 / 2 / 11", "212 CS · 7.4/min", "28:41")));
                    Assert.That(game.GetProperty("splash").GetString(), Does.EndWith($"/centered/{jinx.Id}_1.jpg"), "the skin it was played with");
                    Assert.That(lastState.RootElement.GetProperty("empty").GetBoolean(), Is.False);
                }
                Assert.That(lastGame.Summary, Does.Contain("Victory"));
                UiTestHost.Settle(6);
                Capture("72-stream-overlays-last-game");

                // A streak: hidden until 3 in a row (a setting); the goal: the first one not reached yet.
                overlays.AddCommand.Execute(OverlayTypes.Streak);
                var streak = overlays.Selected!;
                var streakPart = (StreakPartViewModel)streak.Content!;
                Assert.That((streakPart.MinGames, streakPart.ShowLosses), Is.EqualTo((3, true)));
                Assert.That(State(streak), Does.Contain("\"empty\":"));
                overlays.AddCommand.Execute(OverlayTypes.Goal);
                var goal = overlays.Selected!;
                Assert.That(((GoalPartViewModel)goal.Content!).Goals[0].Label, Is.EqualTo("The first goal not reached yet"));
                Assert.That(StateDoc(goal).RootElement.GetProperty("kind").GetString(), Is.EqualTo("goal"));

                // The randomizer: hidden until a roll; each roll spins and lands on the overlay.
                overlays.AddCommand.Execute(OverlayTypes.Randomizer);
                var randomizer = overlays.Selected!;
                var rollPart = (RandomizerPartViewModel)randomizer.Content!;
                Assert.That(randomizer.Timing.Mode.Value, Is.EqualTo(OverlayTimingModes.Change));
                rollPart.Label = "Viewers' pick";
                rollPart.TestRollCommand.Execute(null);
                int firstRoll;
                using (var rollState = StateDoc(randomizer))
                {
                    var roll = rollState.RootElement.GetProperty("roll");
                    firstRoll = roll.GetProperty("id").GetInt32();
                    Assert.That((roll.GetProperty("team").GetBoolean(), roll.GetProperty("label").GetString(), roll.GetProperty("spin").GetBoolean()), Is.EqualTo((false, "Viewers' pick", true)));
                    Assert.That(roll.GetProperty("picks").GetArrayLength(), Is.EqualTo(1));
                    Assert.That(roll.GetProperty("reel").GetArrayLength(), Is.GreaterThan(1), "the champions it spins through");
                }
                rollPart.TestRollCommand.Execute(null);
                Assert.That(StateDoc(randomizer).RootElement.GetProperty("roll").GetProperty("id").GetInt32(), Is.Not.EqualTo(firstRoll), "a new roll spins again");
                UiTestHost.Settle(6);
                Capture("73-stream-overlays-randomizer");

                // A carousel: its own slides in turn, each with its own look; no randomizer among them.
                // Added the way a person does: "Add", then the type in its menu (and likewise "Add slide").
                PickFromMenu(window, "AddOverlay", OverlayTypes.Carousel);
                var carousel = overlays.Selected!;
                Assert.That((carousel.IsCarousel, carousel.Slides.Select(s => s.Type)), Is.EqualTo((true, new[] { "record", "badge" })));
                Assert.That(carousel.SlideChoices.Select(c => c.Type), Is.EqualTo(OverlayTypes.Slides));
                PickFromMenu(window, "AddSlide", OverlayTypes.LastGame);
                Assert.That((carousel.Slides.Count, carousel.SelectedSlide?.Type), Is.EqualTo((3, "lastgame")));
                carousel.MoveSlideUpCommand.Execute(carousel.SelectedSlide);
                carousel.Slides[0].Style.Accent = "#60A5FA";
                carousel.SlideSeconds = 6;
                using (var carouselState = StateDoc(carousel))
                {
                    var root = carouselState.RootElement;
                    Assert.That((root.GetProperty("kind").GetString(), root.GetProperty("slideSeconds").GetInt32()), Is.EqualTo(("carousel", 6)));
                    Assert.That(root.GetProperty("slides").EnumerateArray().Select(s => s.GetProperty("kind").GetString()), Is.EqualTo(new[] { "record", "lastgame", "badge" }));
                    Assert.That(root.GetProperty("slides")[0].GetProperty("style").GetProperty("accent").GetString(), Is.EqualTo("#60A5FA"));
                    Assert.That(root.GetProperty("slides")[2].GetProperty("style").GetProperty("accent").GetString(), Is.Not.EqualTo("#60A5FA"), "each slide its own look");
                }
                Assert.That(Saved().Items!.Last().Slides!.Select(s => s.Type), Is.EqualTo(new[] { "record", "lastgame", "badge" }));
                carousel.SelectSlideCommand.Execute(carousel.Slides[1]);
                UiTestHost.Settle(6);
                Capture("71-stream-overlays-carousel");

                // Narrow: the list, then one overlay's settings with a way back.
                Assert.That((overlays.ShowList, overlays.ShowEditor, overlays.ShowBack), Is.EqualTo((true, true, false)));
                overlays.IsNarrow = true;
                Assert.That((overlays.ShowList, overlays.ShowEditor, overlays.ShowBack), Is.EqualTo((false, true, true)));
                overlays.BackToListCommand.Execute(null);
                Assert.That((overlays.ShowList, overlays.ShowEditor), Is.EqualTo((true, false)));
                overlays.IsNarrow = false;

                // Resetting again starts from 0-0 again: the client's games were before it.
                counter.ResetCommand.Execute(null);
                Assert.That(Vm.OverlayRecordCount(record.Item.Record!), Is.EqualTo((0, 0, 0)));
                Vm.LeagueClientEnabled = clientWasOn;
            }
            finally
            {
                overlays.Enabled = false;
                overlays.SaveServerCommand.Execute(null);
            }
            Assert.That(Vm.OverlaysRunning, Is.False);

        }
        finally
        {
            RemoveTestAccount();
        }
    }

    /// <summary>
    /// The live dashboard: a Stream overlays type of its own (no preview, look, timing or Show now), with the pages that take
    /// turns, how long each stays and the queue and period it starts on. Its link serves the dashboard page, and its state
    /// has every game (newest first) as compact rows, the ranks, the LP history, the goals and the page's words. With
    /// ROSTER_DASHBOARD_SHOTS set, a headless Edge (or Chrome) takes each page at 16:9, iPad landscape and iPad portrait.
    /// </summary>
    [AvaloniaTest, Order(54)]
    public void Live_dashboard_puts_your_games_on_another_screen()
    {
        var window = Window();
        ConnectTestAccount();
        // Two more games and the promotion they brought (their LP), every game's timeline (the lane page), and a goal.
        MainWindowViewModel.FetchTimelinesInBackground = true;
        try
        {
            PlayTwoMoreGames();
            var rift = Vm.RiotHistory.Matches.Count(MainWindowViewModel.HasLanes);
            WaitFor(() => Vm.LaneReports.Count == rift && Vm.TimelinesPending == 0);
        }
        finally
        {
            MainWindowViewModel.FetchTimelinesInBackground = false;
        }
        new GoalEditorViewModel(Vm, () => { }).SaveCommand.Execute(null);
        // A rank check after each of the last 12 Solo/Duo games (back from today's rank), so each has its own LP.
        var puuid = Vm.RiotAccount!.Puuid;
        var solo = Vm.RiotHistory.Matches.Where(m => m.Queue == RiotQueues.RankedSolo && !m.Remake && m.Player(puuid) is not null)
            .OrderByDescending(m => m.Start).Take(12).ToList();
        var ladder = RankLadder.Value("GOLD", "I", 12);
        int wins = 43, losses = 33;
        var checks = new List<RankSnapshot>();
        foreach (var m in solo)
        {
            var (tier, division, lp) = RankLadder.FromValue(ladder);
            checks.Add(new RankSnapshot(puuid, "RANKED_SOLO_5x5", tier, division, lp, wins, losses, m.StartedAt.AddSeconds(m.Duration).AddMinutes(1)));
            var won = m.Player(puuid)!.Win;
            ladder -= won ? 22 : -19;
            if (won) wins--; else losses--;
        }
        var (firstTier, firstDivision, firstLp) = RankLadder.FromValue(ladder);
        checks.Add(new RankSnapshot(puuid, "RANKED_SOLO_5x5", firstTier, firstDivision, firstLp, wins, losses, solo[^1].StartedAt.AddMinutes(-5)));
        UiTestHost.Services.GetRequiredService<PreferencesStore>().Set("riot.rankHistory", checks.OrderBy(c => c.At).ToList());
        OverlaySettings Saved() => UiTestHost.Services.GetRequiredService<PreferencesStore>().Get<OverlaySettings?>("overlays", null)!;
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Overlays));
        var overlays = Vm.Overlays!;
        overlays.AddCommand.Execute(OverlayTypes.Dashboard);
        var dash = overlays.Selected!;
        try
        {
            var part = (DashboardPartViewModel)dash.Content!;
            Assert.That((dash.Name, dash.IsDashboard, dash.Item.Timing.Mode), Is.EqualTo(("Live dashboard", true, OverlayTimingModes.Always)));
            Assert.That(part.Pages.Select(p => p.Kind), Is.EqualTo(DashboardPages.All), "one of each to start");
            Assert.That(part.SelectedPage, Is.SameAs(part.Pages[0]));
            UiTestHost.Settle(6);
            bool Shown(string name) => window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);
            Assert.That((Shown("DashboardIntro"), Shown("DashboardPages"), Shown("DashboardSeconds"), Shown("DashboardAllowChanges"), Shown("DashboardPageTitle")),
                Is.EqualTo((true, true, true, true, true)));
            Assert.That((Shown("OverlayPreview"), Shown("TimingToggle"), Shown("LookToggle")), Is.EqualTo((false, false, false)), "a page of its own: no preview, timing or look");

            // Each page has its own settings, saved at once: Rank twice (Solo/Duo, and Flex with its own title and time), Lane for one role.
            part.RemovePageCommand.Execute(part.Pages.Single(p => p.IsGoals));
            part.PageSeconds = 30;
            var rank = part.Pages.Single(p => p.Kind == DashboardPages.Rank);
            Assert.That(rank.Queues.Select(q => q.Value), Is.EqualTo(new[] { DashboardQueues.Solo, DashboardQueues.Flex }), "Rank: a ranked queue");
            part.DuplicatePageCommand.Execute(rank);
            var flex = part.SelectedPage!;
            Assert.That(flex, Is.Not.SameAs(rank));
            flex.Queue = flex.Queues.Single(q => q.Value == DashboardQueues.Flex);
            flex.Period = flex.Periods.Single(p => p.Value == DashboardPeriods.Month);
            flex.Title = "Flex with friends";
            flex.OwnTime = true;
            flex.Seconds = 45;
            part.MovePageUpCommand.Execute(flex);
            var lane = part.Pages.Single(p => p.IsLane);
            lane.Role = lane.Roles.Single(r => r.Value == "middle");
            var champions = part.Pages.Single(p => p.IsChampions);
            champions.Champions = 6;
            champions.ShowRoles = false;
            part.AllowChanges = true;
            var saved = Saved().Items!.Single(i => i.Id == dash.Item.Id).Dashboard!;
            Assert.That(saved.Items!.Select(i => i.Kind), Is.EqualTo(new[] { "session", "form", "champions", "lane", "rank", "rank" }));
            var savedFlex = saved.Items![4];
            Assert.That((savedFlex.Queue, savedFlex.Period, savedFlex.Title, savedFlex.Seconds), Is.EqualTo(("flex", "30d", "Flex with friends", (int?)45)));
            Assert.That((saved.Items[5].Queue, saved.Items[5].Seconds), Is.EqualTo(("solo", (int?)null)));
            Assert.That(saved.Items.Select(i => i.Id).Distinct().Count(), Is.EqualTo(6), "each page its own id");
            Assert.That((saved.PageSeconds, saved.AllowChanges, saved.Items[3].Role, saved.Items[2].Champions, saved.Items[2].ShowRoles), Is.EqualTo((30, true, "middle", 6, false)));
            Assert.That(dash.Summary, Is.EqualTo("Live dashboard · 6 pages"));
            Assert.That(flex.Summary, Is.EqualTo("Flex with friends · Ranked Flex · 30 days"));

            // A Goals page that shows the goal picked.
            part.AddPageCommand.Execute(DashboardPages.Goals);
            var goals = part.SelectedPage!;
            Assert.That((goals.IsGoals, goals.Goals.Count, goals.NoGoalPicked), Is.EqualTo((true, 1, true)));
            goals.Goals[0].IsSelected = true;
            Assert.That(Saved().Items!.Single(i => i.Id == dash.Item.Id).Dashboard!.Items![6].Goals, Is.EqualTo(new[] { goals.Goals[0].Value }));
            part.SelectedPage = flex;
            Vm.Toasts.Clear();
            Capture("72-live-dashboard-editor");
            UiTestHost.Settle(4);
            Named<Control>(window, "DashboardCopyPageLink").BringIntoView();
            UiTestHost.Settle(4);
            Capture("72-live-dashboard-page");

            // What the page gets: every game newest first, short; the ranks; the LP history; the words.
            var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            using (var doc = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(Vm.OverlayState(dash.Item), web)))
            {
                var root = doc.RootElement;
                Assert.That(root.GetProperty("kind").GetString(), Is.EqualTo("dashboard"));
                var settings = root.GetProperty("settings");
                Assert.That((settings.GetProperty("seconds").GetInt32(), settings.GetProperty("allowChanges").GetBoolean()), Is.EqualTo((30, true)));
                var pages = settings.GetProperty("pages").EnumerateArray().ToList();
                Assert.That(pages.Select(p => p.GetProperty("kind").GetString()), Is.EqualTo(new[] { "session", "form", "champions", "lane", "rank", "rank", "goals" }));
                Assert.That((pages[4].GetProperty("queue").GetString(), pages[4].GetProperty("title").GetString(), pages[4].GetProperty("seconds").GetInt32()),
                    Is.EqualTo(("flex", "Flex with friends", 45)));
                Assert.That(root.GetProperty("goals")[0].GetProperty("id").GetString(), Is.EqualTo(pages[6].GetProperty("goals")[0].GetString()));
                var games = root.GetProperty("games").EnumerateArray().ToList();
                Assert.That(games, Has.Count.EqualTo(Math.Min(MainWindowViewModel.DashboardGames, Vm.RiotHistory.Matches.Count(m => !m.Remake))));
                Assert.That(games.Select(g => g.GetProperty("t").GetInt64()), Is.Ordered.Descending, "newest first");
                Assert.That(games.Select(g => g.GetProperty("q").GetString()).Distinct(), Is.SubsetOf(DashboardQueues.Ids));
                Assert.That(games.Any(g => g.GetProperty("lp").ValueKind == System.Text.Json.JsonValueKind.Number), Is.True, "ranked games carry their LP");
                Assert.That(games.Any(g => g.GetProperty("g15").ValueKind == System.Text.Json.JsonValueKind.Number), Is.True, "lane leads from the timelines");
                Assert.That(games.All(g => g.GetProperty("c").GetString()!.Length > 0), Is.True, "each game's champion");
                Assert.That(root.GetProperty("ranks").EnumerateArray().Select(r => r.GetProperty("queue").GetString()), Does.Contain("solo"));
                Assert.That(root.GetProperty("ladder").GetArrayLength(), Is.GreaterThan(20));
                Assert.That(root.GetProperty("text").GetProperty("gold15").GetString(), Is.EqualTo("Gold lead at 15"));
                Assert.That(root.GetProperty("player").GetString(), Is.Not.Empty);
            }

            // Served: the dashboard's own page at its link (the other overlays keep theirs).
            var freePort = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            freePort.Start();
            var port = ((System.Net.IPEndPoint)freePort.LocalEndpoint).Port;
            freePort.Stop();
            overlays.PortText = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            overlays.Enabled = true;
            overlays.SaveServerCommand.Execute(null);
            Assert.That(Vm.OverlaysRunning, Is.True);
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
            {
                var page = Task.Run(() => http.GetStringAsync(dash.Url)).GetAwaiter().GetResult();
                Assert.That(page, Does.Contain("<title>Roster Control dashboard</title>"));
                Assert.That(page, Does.Contain("new EventSource("));
            }
            // The default: the screen only shows (no queue and period buttons on it).
            part.AllowChanges = false;
            if (Environment.GetEnvironmentVariable("ROSTER_DASHBOARD_SHOTS") is { Length: > 0 }) DashboardShots(dash.Url);
        }
        finally
        {
            var removing = overlays.DeleteCommand.ExecuteAsync(dash);
            WaitFor(() => Vm.Dialog is not null);
            Vm.Dialog!.ConfirmCommand.Execute(null);
            UiTestHost.Run(() => removing);
            Assert.That(overlays.Items, Does.Not.Contain(dash), "the dashboard is removed");
            overlays.Enabled = false;
            overlays.SaveServerCommand.Execute(null);
            RemoveTestAccount();
        }
    }

    /// <summary>Each dashboard page in a headless browser at 16:9 (1920×1080), iPad landscape (1180×820) and portrait (820×1180).</summary>
    /// <summary>Screenshots of each page at 16:9 and on an iPad both ways (tools/dashboard-shots.mjs, with Edge or Chrome).</summary>
    private static void DashboardShots(string url)
    {
        var root = UiTestHost.ScreenshotDirectory;
        var repo = root;
        while (repo is not null && !File.Exists(Path.Combine(repo, "tools", "dashboard-shots.mjs"))) repo = Path.GetDirectoryName(repo);
        if (repo is null) return;
        var start = new System.Diagnostics.ProcessStartInfo("node")
        {
            ArgumentList = { Path.Combine(repo, "tools", "dashboard-shots.mjs"), url, Path.Combine(root, "dashboard") },
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
        };
        using var process = System.Diagnostics.Process.Start(start)!;
        if (!process.WaitForExit(180_000)) process.Kill(true);
    }

    [AvaloniaTest, Order(60)]
    public void Share_codes_send_a_roster_or_backup_once()
    {
        var window = Window();
        var server = (FakeShareCodes)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IShareCodeService>();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        UiTestHost.Settle(5);
        var rosters = Vm.Rosters!;

        // Send: Share… → Get a code.
        UiTestHost.Run(() => rosters.ShareRosterCommand.ExecuteAsync(null));
        UiTestHost.Run(() => rosters.ShareDialog!.ShareByCodeCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        var sending = Vm.ShareCode!;
        Assert.That(rosters.ShareDialog, Is.Null, "the code dialog takes over");
        Assert.That((sending.IsSending, sending.ShowCode, sending.HasError), Is.EqualTo((true, true, false)), sending.Error);
        Assert.That(sending.FormattedCode, Does.Match("^[2-9A-HJKMNP-Z]{4}-[2-9A-HJKMNP-Z]{4}$"));
        Assert.That(sending.What, Does.StartWith($"the roster \"{rosters.RosterName}\""));
        Assert.That(sending.RemainingText, Does.Match(@"^Expires in (29:5[0-9]|30:00)$"));
        var qr = window.GetVisualDescendants().OfType<QrCode>().Single(q => q.IsEffectivelyVisible);
        Assert.That((qr.Text, qr.Modules?.GetLength(0) > 21), Is.EqualTo(($"rostercontrol://share/{sending.Code}", true)));
        var stored = server.Shares.Values.Single().Data;
        Assert.That(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(stored)), Does.Not.Contain(rosters.RosterName), "encrypted");
        Assert.That(server.Shares.Keys.Single(), Does.Not.Contain(sending.Code!.ToLowerInvariant()), "only a hash of the code");
        Capture("55-share-code");
        var code = sending.Code!;
        sending.Close();
        Assert.That(Vm.ShareCode, Is.Null);

        // Receive: typed any which way, it opens the add-roster dialog; a second time the code is used up.
        UiTestHost.Run(() => Vm.EnterShareCodeAsync());
        var receiving = Vm.ShareCode!;
        receiving.Input = "abc";
        Assert.That(receiving.CanGet, Is.False);
        receiving.Input = " " + code[..4].ToLowerInvariant() + " " + code[4..] + " ";
        Assert.That(receiving.CanGet, Is.True);
        Capture("56-enter-share-code");
        UiTestHost.Run(() => receiving.GetAsync());
        UiTestHost.Settle(5);
        Assert.That(Vm.ShareCode, Is.Null);
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Rosters));
        Assert.That((rosters.ShareDialog?.IsImport, rosters.ShareDialog?.Title), Is.EqualTo(((bool?)true, $"Add the roster \"{rosters.RosterName}\"")));
        rosters.ShareDialog!.CancelCommand.Execute(null);
        UiTestHost.Run(() => Vm.EnterShareCodeAsync(code));
        UiTestHost.Settle(3);
        Assert.That(Vm.ShareCode!.Error, Does.Contain("expired or was already used"), "single use");
        Vm.ShareCode.Close();

        // Expiry: the countdown ends and offers a new code.
        UiTestHost.Run(() => Vm.ShareByCodeAsync(RosterControl.Core.Rules.ShareCode.RosterKind, "a test", () => Task.FromResult("{}")));
        var expiring = Vm.ShareCode!;
        expiring.Now = () => expiring.ExpiresAt.AddSeconds(1);
        expiring.UpdateRemaining();
        Assert.That((expiring.IsExpired, expiring.ShowCode, expiring.RemainingText), Is.EqualTo((true, false, "This code has expired.")));
        expiring.Close();

        // A backup: sent from Settings, received from a scanned QR code's link, and it asks before replacing everything.
        UiTestHost.Run(() => Vm.Settings!.SendBackupByCodeCommand.ExecuteAsync(null));
        var backupCode = Vm.ShareCode!.Code!;
        Assert.That(Vm.ShareCode.What, Is.EqualTo("everything (a full backup)"));
        Vm.ShareCode.Close();
        var receive = Vm.ReceiveLinkAsync(new Uri("rostercontrol://share/" + backupCode));
        UiTestHost.WaitUntil(() => Vm.Dialog is not null, 5);
        Assert.That(Vm.Dialog?.Title, Is.EqualTo("Replace all data?"));
        Assert.That(Vm.Dialog!.Message, Does.StartWith("The backup from the share code contains"));
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Settings));
        Vm.Dialog.CancelCommand.Execute(null);
        UiTestHost.WaitUntil(() => receive.IsCompleted, 5);
        Assert.That(receive.IsCompletedSuccessfully, Is.True);
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
    }

    /// <summary>
    /// Sync between devices (1.18): off until turned on; on, everything goes up sealed, another device's change comes
    /// down into the open page, Add a device shows a sync code, and stopping everywhere deletes the server's copy.
    /// </summary>
    [AvaloniaTest, Order(62)]
    public void Sync_sends_changes_and_takes_other_devices_changes()
    {
        var window = Window();
        var server = (FakeSyncServer)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.ISyncServer>();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        UiTestHost.Settle(3);
        Assert.That((Vm.IsSyncOn, Vm.SyncStatus), Is.EqualTo((false, "Off. Your data stays on this device.")));
        Named<Control>(window, "SyncCard").BringIntoView();
        UiTestHost.Settle(3);
        Capture("95-sync-off");

        UiTestHost.Run(() => Vm.TurnOnSyncCommand.ExecuteAsync(null));
        UiTestHost.WaitUntil(() => !Vm.IsSyncing && !Vm.IsSyncBusy, 10);
        Assert.That((Vm.IsSyncOn, Vm.SyncProblem, Vm.SyncStatus), Is.EqualTo((true, (string?)null, "Synced just now")));
        var (spaceId, stored) = server.Spaces.Single();
        Assert.That(stored.Data, Does.Not.Contain("group:"), "sealed");
        var secret = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(UiTestHost.Root, "sync.json"))).RootElement.GetProperty("secret").GetString()!;
        var space = new RosterControl.Core.Sync.SyncSpace(secret);
        Assert.That(space.Id, Is.EqualTo(spaceId));

        // Another device renames a group: the next sync brings it into the open Rosters page.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        var group = Vm.Rosters!.Groups[0];
        var state = space.Open(stored.Data);
        var key = state.Items.Keys.Single(k => k.StartsWith("group:") && state.Items[k].Json!.Contains($"\"Name\":{System.Text.Json.JsonSerializer.Serialize(group.Name)}"));
        var json = System.Text.Json.Nodes.JsonNode.Parse(state.Items[key].Json!)!;
        json["Name"] = "Renamed elsewhere";
        state.Items[key] = new RosterControl.Core.Sync.SyncStamp(json.ToJsonString(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        server.Spaces[spaceId] = (stored.Token, stored.Version + 1, space.Seal(state));
        UiTestHost.Run(() => Vm.SyncNowAsync(quiet: false));
        UiTestHost.Settle(3);
        Assert.That(Vm.Rosters!.Groups.Select(g => g.Name), Does.Contain("Renamed elsewhere"));
        Assert.That(Vm.CurrentSection, Is.EqualTo(Section.Rosters), "back on the same page");

        // A change here goes up (a few seconds after it's saved, or now).
        var puts = server.Puts;
        UiTestHost.Run(() => RenameGroupAsync("Renamed elsewhere", "Renamed here"));
        UiTestHost.Run(() => Vm.SyncNowAsync(quiet: false));
        Assert.That(server.Puts, Is.EqualTo(puts + 1), Vm.SyncProblem);
        state = space.Open(server.Spaces[spaceId].Data);
        Assert.That(state.Items[key].Json, Does.Contain("Renamed here"));

        // Add a device: a sync code; opened on this device, it says so.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        UiTestHost.Settle(3);
        Named<Control>(window, "SyncCard").BringIntoView();
        UiTestHost.Settle(3);
        Capture("96-sync-on");
        UiTestHost.Run(() => Vm.AddSyncDeviceCommand.ExecuteAsync(null));
        Assert.That((Vm.ShareCode!.Title, Vm.ShareCode.What), Is.EqualTo(("Add a device", "this device's sync")));
        Capture("97-sync-add-device");
        var code = Vm.ShareCode.Code!;
        Vm.ShareCode.Close();
        UiTestHost.Run(() => Vm.EnterShareCodeAsync(code));
        UiTestHost.Settle(3);
        Assert.That(Vm.Toasts.Select(t => t.Message), Does.Contain("This device already syncs with that one."));
        Vm.ShareCode?.Close();

        // The devices: this one, then an iPhone that joins (told once); rename it, then remove it.
        Assert.That(Vm.SyncDevices.Select(d => (d.Name, d.Detail, d.IsThis)), Is.EqualTo(new[] { ("Windows PC", "This device", true) }));
        var phoneKey = RosterControl.Core.Sync.SyncDeviceKeys.New();
        state = space.Open(server.Spaces[spaceId].Data);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        state.Items["device:0123456789abcdef"] = new RosterControl.Core.Sync.SyncStamp(
            new RosterControl.Core.Sync.SyncDeviceInfo("iPhone", "iPhone", phoneKey.Public, now, now).ToJson(), now);
        server.Spaces[spaceId] = (server.Spaces[spaceId].Token, server.Spaces[spaceId].Version + 1, space.Seal(state));
        UiTestHost.Run(() => Vm.SyncNowAsync(quiet: false));
        UiTestHost.Settle(3);
        Assert.That(Vm.Toasts.Select(t => t.Message), Does.Contain("iPhone joined sync."));
        Assert.That(Vm.SyncDevices.Select(d => (d.Name, d.Icon, d.IsOther)), Is.EqualTo(new[] { ("Windows PC", "monitor", false), ("iPhone", "smartphone", true) }));
        var phone = Vm.SyncDevices[1];
        phone.StartRenameCommand.Execute(null);
        phone.EditName = "Sam's iPhone";
        UiTestHost.Run(() => phone.SaveRenameCommand.ExecuteAsync(null));
        Assert.That(Vm.SyncDevices[1].Name, Is.EqualTo("Sam's iPhone"));
        Assert.That(RosterControl.Core.Sync.SyncDeviceInfo.FromJson(space.Open(server.Spaces[spaceId].Data).Items["device:0123456789abcdef"].Json)!.Name,
            Is.EqualTo("Sam's iPhone"), "renamed for every device");
        Vm.Toasts.Clear();
        UiTestHost.Settle(3);
        Named<Control>(window, "SyncCard").BringIntoView();
        UiTestHost.Settle(3);
        Capture("97b-sync-devices");
        Vm.SyncDevices[1].StartRenameCommand.Execute(null);
        UiTestHost.Settle(3);
        Capture("97c-sync-device-rename");
        Vm.SyncDevices[1].CancelRenameCommand.Execute(null);
        var phoneWindow = Window(402, 874);
        UiTestHost.Settle(5);
        Named<Control>(phoneWindow, "SyncCard").BringIntoView();
        UiTestHost.Settle(5);
        Capture("97d-sync-devices-phone");
        window = Window();
        UiTestHost.Settle(3);

        var removing = Vm.SyncDevices[1].RemoveCommand.ExecuteAsync(null);
        UiTestHost.WaitUntil(() => Vm.Dialog is not null, 5);
        Assert.That(Vm.Dialog!.Title, Is.EqualTo("Remove Sam's iPhone?"));
        Vm.Dialog.ConfirmCommand.Execute(null);
        UiTestHost.WaitUntil(() => removing.IsCompleted, 10);
        Assert.That((Vm.IsSyncOn, Vm.SyncDevices.Count), Is.EqualTo((true, 1)));
        Assert.That(server.Locked, Does.Contain(spaceId), "the old copy is only a locked note now");
        var moved = RosterControl.Core.Sync.SyncMoved.FromJson(space.Open(server.Spaces[spaceId].Data).Live()[RosterControl.Core.Sync.SyncMoved.Key])!;
        Assert.That(moved.Keys.ContainsKey("0123456789abcdef"), Is.False, "nothing for the removed phone");
        var newSecret = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(UiTestHost.Root, "sync.json"))).RootElement.GetProperty("secret").GetString()!;
        Assert.That(newSecret, Is.Not.EqualTo(secret));
        Assert.That(server.Spaces.ContainsKey(new RosterControl.Core.Sync.SyncSpace(newSecret).Id), Is.True);

        // Stop everywhere: asks, then deletes the server's copy.
        var stop = Vm.StopSyncEverywhereCommand.ExecuteAsync(null);
        UiTestHost.WaitUntil(() => Vm.Dialog is not null, 5);
        Assert.That(Vm.Dialog!.Title, Is.EqualTo("Stop syncing on every device?"));
        Vm.Dialog.ConfirmCommand.Execute(null);
        UiTestHost.WaitUntil(() => stop.IsCompleted, 5);
        Assert.That((Vm.IsSyncOn, server.Spaces.Keys.All(server.Locked.Contains), File.Exists(Path.Combine(UiTestHost.Root, "sync.json"))), Is.EqualTo((false, true, false)));
        server.Spaces.Clear();
        server.Locked.Clear();
        var original = group.Name;
        UiTestHost.Run(() => RenameGroupAsync("Renamed here", original));
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));

        static async Task RenameGroupAsync(string from, string to)
        {
            var g = (await Vm.Repository.GetGroupsAsync()).First(x => x.Name == from);
            await Vm.Repository.UpdateGroupAsync(g.Id, to, g.Role, g.Color);
        }
    }

    /// <summary>
    /// Feedback: Settings → Send feedback… files a bug, idea or other report (as a GitHub issue, by the Worker) with the
    /// app version, device and language; the log only when ticked, scrubbed of the user's name; the email separately.
    /// </summary>
    [AvaloniaTest, Order(61)]
    public void Feedback_is_sent_with_diagnostics_and_an_optional_log()
    {
        Window();
        var service = (FakeFeedback)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IFeedbackService>();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        UiTestHost.Settle(3);
        Vm.Settings!.SendFeedbackCommand.Execute(null);
        var form = Vm.Feedback!;
        Assert.That((form.Kind, form.CanSend, form.IsEditing), Is.EqualTo(("bug", false, true)));
        form.ChooseKindCommand.Execute("idea");
        form.Title = "Show champion splash art";
        form.Body = "On the champion page header.";
        Assert.That(form.CanSend, Is.True);
        Assert.That(form.DiagnosticsText, Does.Contain("App version: " + typeof(RosterControl.UI.App).Assembly.GetName().Version!.ToString(3)));
        Capture("57-feedback");

        form.Email = "not an email";
        UiTestHost.Run(() => form.SendAsync());
        Assert.That((form.HasError, service.Sent.Count), Is.EqualTo((true, 0)), "a bad email is caught before sending");
        form.Email = " player@example.com ";
        UiTestHost.Run(() => form.SendAsync());
        Assert.That((form.IsSent, form.HasError), Is.EqualTo((true, false)), form.Error);
        Assert.That(form.SentText, Does.Contain("issue #101"));
        var sent = service.Sent.Single();
        Assert.That((sent.Kind, sent.Title, sent.Email, sent.Log), Is.EqualTo(("idea", "Show champion splash art", (string?)"player@example.com", (string?)null)));
        Assert.That(sent.Diagnostics.Keys, Is.SupersetOf(new[] { "App version", "Device", "OS", "Language" }));
        form.Close();
        Assert.That(Vm.Feedback, Is.Null);

        // A bug with the log: its tail, without the user's name or home folder.
        Vm.OpenFeedback();
        form = Vm.Feedback!;
        form.Title = "Crash";
        form.Body = "It crashed.";
        // The app's log (the test host doesn't write one): 150 lines, some naming the home folder.
        var logs = UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IAppPaths>().LogDirectory;
        Directory.CreateDirectory(logs);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        File.WriteAllLines(Path.Combine(logs, "roster-feedback-test.log"),
            Enumerable.Range(1, 150).Select(i => $"2026-12-06 12:00:{i % 60:00} [INF] Line {i}: opened {Path.Combine(home, "Documents", "x.json")}"));
        form.AttachLog = true;
        Assert.That(form.LogPreview, Does.Contain("Line 150").And.Not.Contain("Line 50:"), "the preview shows what's sent");
        UiTestHost.Run(() => form.SendAsync());
        var log = service.Sent[^1].Log;
        Assert.That(log, Is.Not.Null.And.Not.Empty);
        Assert.That(log!.Split('\n'), Has.Length.LessThanOrEqualTo(FeedbackViewModel.LogLines));
        Assert.That(log, Does.Contain("~" + Path.DirectorySeparatorChar + "Documents"), "the home folder is ~");
        if (Environment.UserName.Length >= 3) Assert.That(log, Does.Not.Contain(Environment.UserName));
        form.Close();
        File.Delete(Path.Combine(logs, "roster-feedback-test.log"));

        // The service's message shows when it can't send.
        service.FailWith = "Feedback isn't set up on the server yet. Try again later.";
        Vm.OpenFeedback();
        form = Vm.Feedback!;
        form.Title = "x";
        form.Body = "y";
        UiTestHost.Run(() => form.SendAsync());
        Assert.That((form.IsSent, form.Error), Is.EqualTo((false, service.FailWith)));
        service.FailWith = null;
        form.Close();

        // Following it: the developer's reply and the release that fixed it show under Your feedback, with a toast once.
        Assert.That(Vm.YourFeedback.Select(f => (f.Issue, f.StatusText)), Is.EqualTo(new[] { (102, "Sent"), (101, "Sent") }));
        Assert.That(Vm.HasYourFeedback, Is.True);
        service.Statuses[101] = new RosterControl.Core.Abstractions.FeedbackStatus(101, "https://github.com/tylersbreton/roster-control/issues/101", false, null, null,
            [new RosterControl.Core.Abstractions.FeedbackComment(5, "Good idea! The header has room for it; I'll try it for the next version.", DateTimeOffset.UtcNow.AddHours(-2))]);
        service.Statuses[102] = new RosterControl.Core.Abstractions.FeedbackStatus(102, "https://github.com/tylersbreton/roster-control/issues/102", true, "completed", "1.18.0", []);
        UiTestHost.Run(() => Vm.CheckFeedbackAsync());
        UiTestHost.Settle(2);
        Assert.That(service.Asked.Single().Select(f => f.Issue), Is.EquivalentTo(new[] { 101, 102 }));
        Assert.That(Vm.Toasts.Select(t => t.Message), Has.Some.EqualTo("2 updates on your feedback."));
        Assert.That(Vm.YourFeedback.Select(f => (f.Issue, f.StatusText, f.IsDone, f.Replies.Count)),
            Is.EqualTo(new[] { (102, "Fixed in 1.18.0", true, 0), (101, "Open", false, 1) }));
        UiTestHost.Run(() => Vm.CheckFeedbackAsync());
        Assert.That(service.Asked, Has.Count.EqualTo(1), "once a day unless asked");
        var toasts = Vm.Toasts.Count;
        UiTestHost.Run(() => Vm.CheckFeedbackNowCommand.ExecuteAsync(null));
        UiTestHost.Settle(2);
        Assert.That((service.Asked.Count, Vm.Toasts.Count), Is.EqualTo((2, toasts)), "nothing new: no toast");
        service.Statuses[101] = service.Statuses[101] with { Comments = [.. service.Statuses[101].Comments, new RosterControl.Core.Abstractions.FeedbackComment(6, "It's in 1.18.0.", DateTimeOffset.UtcNow)] };
        UiTestHost.Run(() => Vm.CheckFeedbackNowCommand.ExecuteAsync(null));
        UiTestHost.Settle(2);
        Assert.That(Vm.Toasts.Select(t => t.Message), Has.Some.EqualTo("The developer replied to your feedback \"Show champion splash art\"."));
        // Each piece of news also lands in the notifications area (one line each), opening Settings.
        Assert.That(Vm.Notifications.First(n => n.Stored.Kind == NotificationKind.Feedback).Text,
            Is.EqualTo("The developer replied to your feedback \"Show champion splash art\"."));
        Assert.That(Vm.Notifications.Count(n => n.Stored.Kind == NotificationKind.Feedback), Is.EqualTo(3), "two from the first check, one now");
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        UiTestHost.Settle(10);
        var window = Window();
        window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "YourFeedback").BringIntoView();
        UiTestHost.Settle(10);
        Capture("57b-your-feedback");
        var phone = Window(402, 874);
        UiTestHost.Settle(10);
        phone.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "YourFeedback").BringIntoView();
        UiTestHost.Settle(10);
        Capture("57c-your-feedback-phone");
        Window();

        // Stop following: gone from the list (the issue stays on GitHub).
        foreach (var row in Vm.YourFeedback.ToList()) row.ForgetCommand.Execute(null);
        Assert.That(Vm.HasYourFeedback, Is.False);
        service.Statuses.Clear();
    }

    /// <summary>
    /// Languages: switching to Korean translates the app's texts at once and reloads the game data in Riot's Korean
    /// (아리 for Ahri, with search still finding "ahri"); switching back to the device's language restores English.
    /// Screenshots of the main pages in each language are written for a look at the layout.
    /// </summary>
    [AvaloniaTest, Order(62)]
    public void Switching_language_translates_the_app_and_the_game_data()
    {
        var window = Window();
        try
        {
            foreach (var code in new[] { "ko-KR", "ja-JP", "zh-CN", "fr-FR" })
            {
                UiTestHost.Run(() => Vm.ChangeLanguageAsync(code), timeoutSeconds: 300);
                UiTestHost.Settle(10);
                Assert.That(Localizer.Instance.Language.Code, Is.EqualTo(code));
                Assert.That(RosterControl.Integrations.GameDataClient.Locale, Is.EqualTo(code.Replace('-', '_')));
                var ahri = Vm.Game.Champion("Ahri")!;
                if (code is "ko-KR" or "ja-JP" or "zh-CN") Assert.That(ahri.Name, Is.Not.EqualTo("Ahri"), $"{code}: Riot's name");
                Assert.That(ahri.Matches("ahri"), Is.True, $"{code}: English names still find it");
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
                UiTestHost.Settle(5);
                if (code != "fr-FR") Assert.That(Vm.PageTitle, Is.Not.EqualTo("Rosters"), $"{code}: the page title is translated");
                if (code != "fr-FR") Assert.That(L.T("Games||page"), Is.Not.EqualTo(L.T("Games")), $"{code}: \"Games||page\" (the page) has its own translation, not the count's");
                Vm.Toasts.Clear(); // the README shows these: no leftover notices
                UiTestHost.Settle(1);
                Capture($"lang-{code}-rosters");
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
                UiTestHost.Settle(5);
                Vm.Toasts.Clear();
                UiTestHost.Settle(1);
                Capture($"lang-{code}-settings");
                Vm.OpenChampion("Ahri");
                UiTestHost.Settle(20);
                Vm.Toasts.Clear();
                UiTestHost.Settle(1);
                Capture($"lang-{code}-champion");
            }
        }
        finally
        {
            UiTestHost.Run(() => Vm.ChangeLanguageAsync(""), timeoutSeconds: 300);
            UiTestHost.Settle(10);
        }
        Assert.That(Localizer.Instance.Language.Code, Is.EqualTo("en-US"));
        Assert.That(L.T("Games||page"), Is.EqualTo("Games"), "English shows a key without its ||use");
        Assert.That(Vm.Game.Champion("Ahri")!.Name, Is.EqualTo("Ahri"));
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        Assert.That(Vm.PageTitle, Is.EqualTo("Rosters"));
    }

    // ── Tips ───────────────────────────────────────────────────────────────────────────────────────

    private static FakeTipJar Tips => (FakeTipJar)UiTestHost.Services.GetRequiredService<RosterControl.UI.Services.ITipJar>();

    /// <summary>
    /// Error reports are opt-in: an error offers "Send report" (nothing is sent before), a sent one offers "Always send";
    /// "Always" sends without asking, "Never" drops them, the same error is offered once, network errors never. Reports
    /// carry no folders, emails or Riot IDs. A crash is saved and offered on the next launch.
    /// </summary>
    [AvaloniaTest, Order(62)]
    public void Error_reports_are_sent_only_when_agreed()
    {
        Window();
        var service = (FakeErrorReports)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IErrorReportService>();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        UiTestHost.Settle(3);
        Assert.That(Vm.ErrorReportMode, Is.EqualTo(ErrorReportMode.Ask), "asks by default");
        Assert.That(Vm.ErrorReportsAsk, Is.True);

        static Exception Thrown(Exception e)
        {
            try { throw e; } catch (Exception caught) { return caught; }
        }
        var report = ErrorReportSink.Build(Thrown(new InvalidOperationException(@"Couldn't read C:\Users\ana\Documents\roster.json for ana@example.com (Ana#EUW)")),
            "RosterControl.UI.ViewModels.DraftViewModel")!;
        Assert.That(report.Type, Is.EqualTo("System.InvalidOperationException"));
        Assert.That(report.Message, Is.EqualTo(@"Couldn't read …\roster.json for <email> (<riot id>)"));
        Assert.That(report.Where, Is.EqualTo("DraftViewModel"));
        Assert.That(report.Stack, Does.Contain("Error_reports_are_sent_only_when_agreed").And.Not.Contain(Environment.UserName.Length >= 3 ? Environment.UserName : "\0"));
        Assert.That(ErrorReportSink.Build(new HttpRequestException("offline"), null), Is.Null, "network errors aren't bugs");
        Assert.That(ErrorReportSink.Build(new Exception("x", new TaskCanceledException()), null), Is.Null);

        // Ask: a toast; nothing leaves before "Send report".
        Vm.Toasts.Clear();
        UiTestHost.Run(() => Vm.OnErrorAsync(report, crashed: false));
        UiTestHost.Settle(2);
        var ask = Vm.Toasts.Single(t => t.ActionText == "Send report");
        Assert.That(service.Sent, Is.Empty);
        UiTestHost.Run(() => Vm.RunToastActionCommand.ExecuteAsync(ask));
        UiTestHost.Settle(2);
        Assert.That(service.Sent.Single(), Is.EqualTo(report));
        var always = Vm.Toasts.Single(t => t.ActionText == "Always send");
        UiTestHost.Run(() => Vm.RunToastActionCommand.ExecuteAsync(always));
        Assert.That((Vm.ErrorReportMode, Vm.ErrorReportsAlways), Is.EqualTo((ErrorReportMode.Always, true)));

        // Always: sent without a toast; the same error only once a session.
        Vm.Toasts.Clear();
        UiTestHost.Run(() => Vm.OnErrorAsync(report, crashed: false));
        var other = report with { Type = "System.ArgumentException" };
        UiTestHost.Run(() => Vm.OnErrorAsync(other, crashed: false));
        UiTestHost.Settle(2);
        Assert.That(service.Sent, Has.Count.EqualTo(2));
        Assert.That(Vm.Toasts, Is.Empty);

        // Never: nothing.
        Vm.ErrorReportsNever = true;
        UiTestHost.Run(() => Vm.OnErrorAsync(report with { Type = "System.FormatException" }, crashed: false));
        Assert.That(service.Sent, Has.Count.EqualTo(2));

        // The log sink: errors are offered, a crash is saved for the next launch.
        var folder = Path.Combine(UiTestHost.Root, "error-sink-test");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        var sink = new ErrorReportSink { PendingFolder = folder };
        using (var logger = new Serilog.LoggerConfiguration().WriteTo.Sink(sink).CreateLogger())
        {
            logger.Warning(Thrown(new InvalidOperationException("only a warning")), "Not reported");
            logger.ForContext("SourceContext", "RosterControl.UI.ViewModels.InsightsViewModel").Error(Thrown(new InvalidOperationException("boom")), "Failed");
            logger.Fatal(Thrown(new NullReferenceException()), "Unhandled exception");
        }
        var captured = new List<RosterControl.Core.Abstractions.ErrorReport>();
        sink.Captured += (_, r) => captured.Add(r);
        Assert.That(captured.Select(r => (r.Message, r.Where)), Is.EqualTo(new[] { ("boom", "InsightsViewModel") }), "errors before anyone listened are kept");
        var crash = ErrorReportSink.TakePending(folder);
        Assert.That(crash?.Type, Is.EqualTo("System.NullReferenceException"));
        Assert.That(ErrorReportSink.TakePending(folder), Is.Null, "offered once");

        Vm.ErrorReportsAsk = true;
        Vm.Toasts.Clear();
    }

    /// <summary>
    /// Support development: Windows links to GitHub Sponsors; where payments must go through the store (iOS), it opens the
    /// tip sheet instead, with the store's tips and prices. A tip thanks the person; cancelling the store's sheet changes
    /// nothing; a tip waiting for a parent's approval says so; failures say so; a failed load can be tried again.
    /// </summary>
    [AvaloniaTest, Order(63)]
    public void Tips_go_through_the_store_where_payments_must()
    {
        var window = Window();
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
        var settings = (SettingsViewModel)Vm.CurrentPage!;
        Assert.That(Vm.TipsInStore, Is.False, "Windows: GitHub Sponsors");
        Assert.That(settings.SupportText, Does.Contain("sponsorship"));

        Tips.IsSupported = true;
        try
        {
            Assert.That(settings.SupportText, Does.Contain("tip"));
            settings.OpenSponsorCommand.Execute(null);
            var sheet = Vm.TipJar!;
            Assert.That(sheet, Is.Not.Null, "the tip sheet, not a link");
            WaitFor(() => !sheet.IsLoading);
            Assert.That(sheet.Options.Select(o => o.Price), Is.EqualTo(new[] { "$2.99", "$4.99", "$9.99" }));
            Assert.That(sheet.ShowOptions, Is.True);
            UiTestHost.Settle(3);
            Assert.That(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "TipJarDialog").IsEffectivelyVisible, Is.True);
            Capture("56-tip-jar");

            Tips.NextOutcome = TipOutcome.Cancelled;
            UiTestHost.Run(() => sheet.TipCommand.ExecuteAsync(sheet.Options[1]));
            Assert.That((sheet.IsThanked, sheet.HasError, sheet.IsPending), Is.EqualTo((false, false, false)), "cancelled: nothing changes");

            Tips.NextOutcome = TipOutcome.Pending;
            UiTestHost.Run(() => sheet.TipCommand.ExecuteAsync(sheet.Options[1]));
            Assert.That(sheet.IsPending, Is.True, "Ask to Buy");

            Tips.NextOutcome = TipOutcome.Failed;
            UiTestHost.Run(() => sheet.TipCommand.ExecuteAsync(sheet.Options[1]));
            Assert.That(sheet.Error, Is.EqualTo("The tip didn't go through."));
            Assert.That(sheet.CanRetry, Is.False, "the tips are there: just tap one again");

            Tips.NextOutcome = TipOutcome.Thanked;
            UiTestHost.Run(() => sheet.TipCommand.ExecuteAsync(sheet.Options[2]));
            Assert.That(sheet.IsThanked, Is.True);
            Assert.That(sheet.ShowOptions, Is.False);
            Assert.That(Tips.Tipped, Is.EqualTo(new[] { ITipJar.ProductIds[2] }));
            UiTestHost.Settle(3);
            Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "TipJarThanks").IsEffectivelyVisible, Is.True);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            UiTestHost.Settle(2);
            Assert.That(Vm.TipJar, Is.Null, "Escape closes it");

            // No connection: an error and Try again.
            Tips.FailLoading = true;
            Vm.SupportDevelopment();
            sheet = Vm.TipJar!;
            WaitFor(() => !sheet.IsLoading);
            Assert.That(sheet.CanRetry, Is.True);
            Tips.FailLoading = false;
            UiTestHost.Run(() => sheet.LoadCommand.ExecuteAsync(null));
            Assert.That((sheet.HasError, sheet.Options.Count), Is.EqualTo((false, 3)));
            sheet.Close();

            // Purchases turned off (Screen Time): said straight away.
            Tips.CanPay = false;
            Vm.SupportDevelopment();
            Assert.That(Vm.TipJar!.Error, Does.Contain("turned off"));
            Assert.That(Vm.TipJar.CanRetry, Is.False);
            Vm.TipJar.Close();
        }
        finally
        {
            Tips.IsSupported = false;
            Tips.CanPay = true;
            Tips.FailLoading = false;
            Tips.NextOutcome = TipOutcome.Thanked;
            Vm.TipJar = null;
        }
    }

    // ── App Store screenshots ───────────────────────────────────────────────────────────────────────

    /// <summary>App language → App Store Connect's locale (the folder under store/ios and artifacts/app-store).</summary>
    private static readonly (string Code, string Store)[] StoreLanguages =
    [
        ("en-US", "en-US"), ("en-GB", "en-GB"), ("es-ES", "es-ES"), ("es-MX", "es-MX"), ("pt-BR", "pt-BR"),
        ("fr-FR", "fr-FR"), ("de-DE", "de-DE"), ("it-IT", "it"), ("pl-PL", "pl"), ("cs-CZ", "cs"), ("hu-HU", "hu"),
        ("ro-RO", "ro"), ("el-GR", "el"), ("ru-RU", "ru"), ("tr-TR", "tr"), ("ko-KR", "ko"), ("zh-CN", "zh-Hans"),
        ("zh-TW", "zh-Hant"), ("ja-JP", "ja"), ("vi-VN", "vi"),
    ];

    /// <summary>
    /// The sizes App Store Connect asks for: the 6.9" iPhone (440×956 pt at 3×: 1320×2868) and the 13" iPad in landscape
    /// (1376×1032 pt at 2×: 2752×2064), each with its status bar and home indicator kept clear like on the device.
    /// </summary>
    private static readonly (string Name, int Width, int Height, int Scale, bool Phone, Thickness Safe)[] StoreDevices =
    [
        ("iphone", 440, 956, 3, true, new Thickness(0, 62, 0, 34)),
        ("ipad", 1376, 1032, 2, false, new Thickness(0, 24, 0, 20)),
    ];

    /// <summary>
    /// The App Store's screenshots, in every language, at the sizes App Store Connect asks for: written to
    /// artifacts/app-store/&lt;locale&gt;/ and uploaded by tools/AppStoreListing.cs. Slow (every language reloads the game
    /// data), so it only runs when asked: ROSTER_APP_STORE_SHOTS=1 (or a list of codes, e.g. ko-KR,ja-JP).
    /// </summary>
    [AvaloniaTest, Order(63)]
    public void Build_gallery_publishes_copies_reports_and_takes_down()
    {
        Window();
        var gallery = (FakeBuildGallery)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IBuildGallery>();
        gallery.Seed(RosterControl.Core.Abstractions.GalleryRules.PatchOf(Vm.Game.Version)!);
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var standard = page.Builds.First(b => b.Name == "Standard");
        Assert.That((standard.IsPublished, standard.PublishMenuText), Is.EqualTo((false, "Publish to the gallery…")));

        // Publish: checked before sending, then the build is linked to its gallery copy.
        UiTestHost.Run(() => page.PublishBuildCommand.ExecuteAsync(standard));
        var publish = Vm.PublishBuild!;
        Assert.That((publish.IsUpdate, publish.TitleText), Is.EqualTo((false, "Publish to the build gallery")));
        publish.Description = "Details at www.example.com";
        UiTestHost.Run(() => publish.PublishCommand.ExecuteAsync(null));
        Assert.That((publish.Error, gallery.Builds.Count), Is.EqualTo(("Links aren't allowed in the gallery.", 3)));
        publish.Description = "Max Q, take Electrocute and roam after the first shove.";
        publish.Nickname = "Tester";
        Assert.That(publish.HasError, Is.False, "editing clears it");
        Capture("92-publish-build");
        UiTestHost.Run(() => publish.PublishCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        Assert.That(Vm.PublishBuild, Is.Null, publish.Error);
        var published = gallery.Builds.Single(b => b.Name == "Standard");
        Assert.That((published.Champion, published.Description, published.Nickname), Is.EqualTo(("Ahri", "Max Q, take Electrocute and roam after the first shove.", "Tester")));
        Assert.That(published.Build.Runes.PrimaryPerks, Is.EqualTo(standard.Model.Runes.PrimaryPerks));
        Assert.That((standard.IsPublished, standard.HasUnpublishedChanges, standard.PublishMenuText), Is.EqualTo((true, false, "Update in the gallery…")));
        var stored = UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Single(b => b.Id == standard.Model.Id);
        Assert.That((stored.GalleryId, stored.GalleryKey is { Length: > 40 }), Is.EqualTo((published.Id, true)));

        // The champion's gallery: most copied first, last patch in, yours marked; a copy lands in your builds.
        page.OpenGalleryCommand.Execute(null);
        WaitFor(() => !page.Gallery.IsLoading && page.Gallery.Builds.Count == 3);
        Assert.That(page.ShowEditor, Is.False);
        Assert.That(page.Gallery.Builds.Select(c => c.Model.Name), Is.EqualTo(new[] { "Electrocute roams", "First Strike poke", "Standard" }));
        Assert.That(page.Gallery.Builds.Select(c => c.ByText), Is.EqualTo(new[] { "Anonymous", "by QuietMid", "Published by you" }));
        Assert.That((page.Gallery.Builds[1].IsOlderPatch, page.Gallery.Builds[0].IsOlderPatch), Is.EqualTo((true, false)));
        Capture("93-build-gallery-champion");
        var top = page.Gallery.Builds[0];
        var count = page.Builds.Count;
        UiTestHost.Run(() => top.CopyCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        Assert.That((top.Copies, top.CopiesText), Is.EqualTo((129, "129 copies")));
        Assert.That(page.Builds, Has.Count.EqualTo(count + 1));
        var copy = UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Single(b => b.Name == "Electrocute roams");
        Assert.That((copy.Notes, copy.GalleryId, copy.SkillOrder), Is.EqualTo((top.Model.Description, (string?)null, top.Model.Build.SkillOrder)));
        Assert.That(Vm.Toasts.Select(t => t.Message), Has.Some.EqualTo("Copied \"Electrocute roams\" to Ahri's builds."));

        // Report: waits for the admin; the card says so.
        var other = page.Gallery.Builds[1];
        UiTestHost.Run(() => other.ReportCommand.ExecuteAsync("Spam"));
        Assert.That((gallery.Reports.Single(), other.IsReported), Is.EqualTo(((other.Model.Id, RosterControl.Core.Abstractions.GalleryReportReason.Spam), true)));

        // Change it after publishing: marked, then updated in place (copies kept, description as published).
        page.SelectBuildCommand.Execute(standard);
        Assert.That((page.IsGalleryOpen, page.ShowEditor), Is.EqualTo((false, true)));
        Thread.Sleep(2100);
        standard.Name = "Standard roams";
        UiTestHost.Settle(5);
        Assert.That(standard.HasUnpublishedChanges, Is.True);
        UiTestHost.Run(() => page.PublishBuildCommand.ExecuteAsync(standard));
        publish = Vm.PublishBuild!;
        Assert.That((publish.IsUpdate, publish.Description, publish.Nickname), Is.EqualTo((true, "Max Q, take Electrocute and roam after the first shove.", "Tester")));
        UiTestHost.Run(() => publish.PublishCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        Assert.That(gallery.Builds.Single(b => b.Id == published.Id).Name, Is.EqualTo("Standard roams"));
        Assert.That((gallery.Builds.Count, standard.HasUnpublishedChanges), Is.EqualTo((4, false)), "updated in place");

        // The page: every champion, then one picked; offline says so.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Gallery));
        var all = Vm.GalleryPage!;
        WaitFor(() => !all.IsLoading && all.Builds.Count == 4);
        Assert.That(all.Builds.Select(c => c.ChampionName).Distinct(), Is.EquivalentTo(new[] { "Ahri", "Zed" }));
        Capture("94-build-gallery");
        all.ChampionQuery = "ze";
        WaitFor(() => all.ChampionResults.Count > 0);
        UiTestHost.Run(() => all.PickFirstChampionCommand.ExecuteAsync(null));
        WaitFor(() => !all.IsLoading && all.Builds.Count == 1);
        Assert.That(all.Builds.Single().Model.Champion, Is.EqualTo("Zed"));
        gallery.Offline = true;
        UiTestHost.Run(() => all.RefreshCommand.ExecuteAsync(null));
        WaitFor(() => all.HasError);
        Assert.That(all.Error, Does.StartWith("Couldn't reach the build gallery"));
        gallery.Offline = false;
        UiTestHost.Run(() => all.ClearChampionCommand.ExecuteAsync(null));

        // Take it down: asked first; the build stays, unlinked.
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(30);
        page = (ChampionDetailViewModel)Vm.CurrentPage!;
        standard = page.Builds.First(b => b.Name == "Standard roams");
        var taking = page.UnpublishBuildCommand.ExecuteAsync(standard);
        WaitFor(() => Vm.Dialog is not null);
        Assert.That(Vm.Dialog!.Title, Is.EqualTo("Take down from the gallery?"));
        Vm.Dialog.ConfirmCommand.Execute(null);
        WaitFor(() => taking.IsCompleted);
        Assert.That((gallery.Builds.Any(b => b.Id == published.Id), standard.IsPublished), Is.EqualTo((false, false)));
        Assert.That(UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Single(b => b.Id == standard.Model.Id).GalleryId, Is.Null);
        standard.Name = "Standard";
        UiTestHost.Settle(5);
        UiTestHost.Run(() => Repo.DeleteBuildAsync(copy.Id));
        gallery.Seed(RosterControl.Core.Abstractions.GalleryRules.PatchOf(Vm.Game.Version)!);
    }

    [AvaloniaTest, Order(63)]
    public void Gallery_copies_follow_their_authors_updates()
    {
        Window();
        var gallery = (FakeBuildGallery)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IBuildGallery>();
        gallery.Seed(RosterControl.Core.Abstractions.GalleryRules.PatchOf(Vm.Game.Version)!);
        Vm.OpenChampion("Ahri", ChampionTab.Builds);
        UiTestHost.Settle(30);
        var page = (ChampionDetailViewModel)Vm.CurrentPage!;
        var before = page.Builds.Select(b => b.Model.Id).ToList();
        page.OpenGalleryCommand.Execute(null);
        WaitFor(() => !page.Gallery.IsLoading && page.Gallery.Builds.Count > 0);
        var card = page.Gallery.Builds.First(c => c.Model.Name == "Electrocute roams");
        UiTestHost.Run(() => card.CopyCommand.ExecuteAsync(null));
        UiTestHost.Settle(5);
        var id = card.Model.Id;
        var copy = page.Builds.Single(b => b.Name == "Electrocute roams");
        Assert.That((copy.Model.CopiedFromId, copy.HasGalleryUpdate), Is.EqualTo((id, false)));
        UiTestHost.Run(() => Vm.CheckGalleryCopiesAsync(force: true));
        Assert.That(copy.HasGalleryUpdate, Is.False, "not changed since it was copied");

        // The author changes it: told once, the card says what changed, and an untouched copy just updates.
        gallery.AuthorUpdate(id, c => c with { SkillOrder = "QEWQQRQEQERWWEEREE", Items = new ItemSetData { Blocks = [.. c.Items.Blocks.Select(b => new ItemBlockData { Name = b.Name, Items = b.Name == "Core Build" ? ["6655", "3020", "3089", "3135"] : [.. b.Items] })] } });
        page.SelectBuildCommand.Execute(page.Builds.First(b => b.Model.Id == before[0]));
        UiTestHost.Run(() => Vm.CheckGalleryCopiesAsync(force: true));
        UiTestHost.Settle(5);
        Assert.That(Vm.Toasts.Select(t => t.Message), Has.Some.EqualTo("\"Electrocute roams\" was updated by its author in the build gallery."));
        Assert.That(copy.HasGalleryUpdate, Is.True);
        Assert.That(copy.GalleryUpdateText, Does.Contain("Items: + ").And.Contain("− ").And.Contain("Skill order"));
        Capture("98-gallery-update");
        Window(402, 874);
        UiTestHost.Settle(20);
        Capture("98b-gallery-update-phone");
        Window();
        UiTestHost.Settle(10);
        var told = Vm.Toasts.Count(t => t.Message.Contains("was updated by its author", StringComparison.Ordinal));
        UiTestHost.Run(() => Vm.CheckGalleryCopiesAsync(force: true));
        Assert.That(Vm.Toasts.Count(t => t.Message.Contains("was updated by its author", StringComparison.Ordinal)), Is.EqualTo(told), "told once per version");
        UiTestHost.Run(() => page.UpdateFromGalleryCommand.ExecuteAsync(copy));
        UiTestHost.Settle(5);
        Assert.That((Vm.Dialog, copy.HasGalleryUpdate, copy.Model.SkillOrder), Is.EqualTo(((ConfirmDialogViewModel?)null, false, "QEWQQRQEQERWWEEREE")));
        Assert.That(copy.Model.Items.Blocks.Single(b => b.Name == "Core Build").Items, Is.EqualTo(new[] { "6655", "3020", "3089", "3135" }));
        var stored = UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Single(b => b.Id == copy.Model.Id);
        Assert.That((stored.SkillOrder, stored.CopiedVersion), Is.EqualTo(("QEWQQRQEQERWWEEREE", gallery.Builds.Single(b => b.Id == id).UpdatedAt)));

        // Changed here and by the author: asked. Adding the update as a new build leaves yours as it is, unlinked.
        copy.Name = "Electrocute roams (mine)";
        copy.Model.SkillOrder = "QWEQQRQWQWRWWEEREE";
        UiTestHost.Run(() => Repo.SaveBuildAsync(copy.Model));
        gallery.AuthorUpdate(id, c => c with { SummonerSpells = ["SummonerFlash", "SummonerTeleport"] });
        UiTestHost.Run(() => Vm.CheckGalleryCopiesAsync(force: true));
        var asking = page.UpdateFromGalleryCommand.ExecuteAsync(copy);
        WaitFor(() => Vm.Dialog is not null);
        Assert.That((Vm.Dialog!.Title, Vm.Dialog.HasAlt, Vm.Dialog.ConfirmText, Vm.Dialog.AltText), Is.EqualTo(("Updated by its author", true, "Replace mine", "Add as a new build")));
        Assert.That(Vm.Dialog.Message, Does.Contain("Summoner spells: Flash + Teleport"));
        Capture("99-gallery-update-choice");
        Window(402, 874);
        UiTestHost.Settle(20);
        Capture("99b-gallery-update-choice-phone");
        Vm.Dialog.AltCommand.Execute(null);
        WaitFor(() => asking.IsCompleted);
        UiTestHost.Settle(5);
        var added = page.Builds.Single(b => b.Name == "Electrocute roams");
        Assert.That((added.Model.CopiedFromId, added.Model.SummonerSpells[1], page.SelectedBuild), Is.EqualTo((id, "SummonerTeleport", added)));
        Assert.That((copy.Model.CopiedFromId, copy.Model.SkillOrder, copy.HasGalleryUpdate), Is.EqualTo(((string?)null, "QWEQQRQWQWRWWEEREE", false)));
        Assert.That(UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Single(b => b.Id == copy.Model.Id).CopiedFromId, Is.Null);

        // Taken down from the gallery: its updates aren't offered.
        gallery.AuthorUpdate(id, c => c with { SkillOrder = "QQQ" });
        gallery.Hide(id);
        UiTestHost.Run(() => Vm.CheckGalleryCopiesAsync(force: true));
        Assert.That(added.HasGalleryUpdate, Is.False);

        foreach (var b in UiTestHost.Run(() => Repo.GetBuildsAsync("Ahri")).Where(b => !before.Contains(b.Id)))
            UiTestHost.Run(() => Repo.DeleteBuildAsync(b.Id));
        gallery.Seed(RosterControl.Core.Abstractions.GalleryRules.PatchOf(Vm.Game.Version)!);
    }

    [AvaloniaTest, Order(63)]
    public void Gallery_picks_for_your_rosters_come_once_a_week()
    {
        Window();
        var gallery = (FakeBuildGallery)UiTestHost.Services.GetRequiredService<RosterControl.Core.Abstractions.IBuildGallery>();
        gallery.Seed(RosterControl.Core.Abstractions.GalleryRules.PatchOf(Vm.Game.Version)!);
        // Zed joins the Middle group (Ahri is there already); First Strike poke is 9 days old, so not this week's.
        var middle = UiTestHost.Run(() => Repo.GetGroupsAsync()).First(g => g.Role == Position.Middle);
        var zed = UiTestHost.Run(() => Repo.AddEntryAsync(middle.Id, "Zed", 3, ChampionPriority.Pocket));
        Vm.Preferences.Set(GalleryPicksState.Key, new GalleryPicksState());
        Vm.GalleryPicksOn = true;
        UiTestHost.Run(() => Vm.CheckGalleryPicksAsync());
        UiTestHost.Settle(5);
        var state = Vm.Preferences.Get(GalleryPicksState.Key, new GalleryPicksState());
        Assert.That(state.Week, Is.EqualTo(GalleryPicks.WeekOf(DateTime.Now)));
        Assert.That(state.Builds.Select(b => b.Name), Does.Contain("Lethality one-shot").And.Not.Contain("First Strike poke"));
        static bool Told(ToastViewModel t) => t.Message.Contains("in the gallery for your rosters this week", StringComparison.Ordinal);
        var told = Vm.Toasts.Count(Told);
        Assert.That(told, Is.GreaterThan(0));
        UiTestHost.Run(() => Vm.CheckGalleryPicksAsync());
        Assert.That(Vm.Toasts.Count(Told), Is.EqualTo(told), "once a week");
        Assert.That(Vm.Notifications.Count(n => n.Stored.Kind == NotificationKind.Gallery), Is.EqualTo(1), "in Notifications too");

        // The gallery page shows them at the top, can hide them for the week, and the Settings switch turns them off.
        UiTestHost.Run(() => Vm.NavigateAsync(Section.Gallery));
        var page = Vm.GalleryPage!;
        WaitFor(() => !page.IsLoading);
        Assert.That((page.HasPicks, page.Picks.Select(c => c.Model.Name)), Is.EqualTo((true, state.Builds.Select(b => b.Name))));
        Assert.That(page.Picks.All(c => c.ShowChampion), Is.True);
        Capture("94c-gallery-picks");
        page.HidePicksCommand.Execute(null);
        Assert.That(page.HasPicks, Is.False);
        Vm.Preferences.Set(GalleryPicksState.Key, state);
        page.RefreshPicks();
        Assert.That(page.HasPicks, Is.True);
        Vm.GalleryPicksOn = false;
        Assert.That((page.HasPicks, Vm.Preferences.Get(MainWindowViewModel.GalleryPicksOnKey, true)), Is.EqualTo((false, false)));
        Vm.GalleryPicksOn = true;
        UiTestHost.Settle(5);
        Assert.That(page.HasPicks, Is.True);

        UiTestHost.Run(() => Repo.DeleteEntryAsync(zed.Id));
        Vm.Preferences.Set(GalleryPicksState.Key, new GalleryPicksState());
    }

    [AvaloniaTest, Order(64)]
    public void App_Store_screenshots()
    {
        var wanted = Environment.GetEnvironmentVariable("ROSTER_APP_STORE_SHOTS");
        if (string.IsNullOrEmpty(wanted)) Assert.Ignore("Set ROSTER_APP_STORE_SHOTS=1 to write the App Store screenshots.");
        var languages = wanted is "1" or "all" ? StoreLanguages : StoreLanguages.Where(l => wanted.Split(',').Contains(l.Code)).ToArray();
        Window();
        CloseWindow(_window);
        _window = null;
        var root = Path.Combine(UiTestHost.ScreenshotDirectory, "..", "app-store");

        // A fresh install names its roster and role groups in its language: the shots show them that way.
        var roster = UiTestHost.Run(() => Repo.GetActiveRosterIdAsync());
        var rosterName = UiTestHost.Run(() => Repo.GetRostersAsync()).Single(r => r.Id == roster).Name;
        var groups = UiTestHost.Run(() => Repo.GetGroupsAsync()).Where(g => g.Role is not null).ToList();
        void NameDefaults(bool english)
        {
            UiTestHost.Run(() => Repo.RenameRosterAsync(roster, english ? rosterName : L.T("My roster")));
            foreach (var g in groups)
                UiTestHost.Run(() => Repo.UpdateGroupAsync(g.Id, english ? g.Name : L.T(g.Role!.Value.ToString()), g.Role, g.Color));
            UiTestHost.Run(() => Vm.Rosters!.ReloadAsync());
        }

        var shots = new (string Name, Action Open)[]
        {
            ("1-rosters", () =>
            {
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
                Vm.Rosters!.ShowPool = false;
                Vm.Review.HideCommand.Execute(null); // the test data's patch-review notice isn't what a new user sees
            }),
            ("2-champion", () => Vm.OpenChampion("Ahri", ChampionTab.Builds)),
            ("3-draft", () =>
            {
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Draft));
                var draft = Vm.Draft!;
                WaitFor(() => draft.HasMeta);
                draft.NewDraftCommand.Execute(null);
                draft.IsBlue = true;
                draft.SeatNumber = 4;
                draft.SelectedGroup = draft.Groups.First(g => g.Role == Position.Middle);
                void Add(string id) => draft.AddChampionCommand.Execute(draft.Picker.Find(id)!);
                Add("Zed");
                draft.SkipBansCommand.Execute(null);
                Add("Jinx");
                Add("LeeSin");
                draft.RedPicks[0].SetRoleCommand.Execute(Position.Jungle);
                Add("Jhin");
                draft.RedPicks[1].SetRoleCommand.Execute(Position.Bottom);
                Add("Garen");
                Add("Draven");
                Add("Katarina");
                Add("Thresh");
                draft.RedPicks[3].SetRoleCommand.Execute(Position.Support);
                Assert.That(draft.IsYourTurn, Is.True);
            }),
            ("4-counters", () =>
            {
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Counters));
                var counters = Vm.Counters!;
                counters.ClearEnemiesCommand.Execute(null);
                counters.AddEnemyCommand.Execute(counters.Picker.Find("Katarina")!);
            }),
            ("5-meta", () =>
            {
                Vm.OpenChampion("Ahri", ChampionTab.Meta);
                var page = (ChampionDetailViewModel)Vm.CurrentPage!;
                WaitFor(() => !page.Meta.IsLoading && page.Meta.ShowContent);
                if (page.Meta.Roles.Count > 0 && !page.Meta.Roles[0].IsSelected) page.Meta.SelectRoleCommand.Execute(page.Meta.Roles[0]);
                var zed = page.Meta.StrongAgainst.Concat(page.Meta.WeakAgainst).FirstOrDefault(r => r.ChampionId == "Zed");
                if (zed is { IsSelected: false }) page.Meta.SelectOpponentCommand.Execute(zed);
            }),
            ("6-random", () =>
            {
                UiTestHost.Run(() => Vm.NavigateAsync(Section.Random));
                var pick = Vm.RandomPick!;
                pick.SpeedScale = 0.05;
                pick.UseSingleCommand.Execute(null);
                pick.UseAllChampionsCommand.Execute(null);
                pick.Random = new Random(3);
                UiTestHost.Run(() => pick.RollCommand.ExecuteAsync(null));
            }),
        };

        try
        {
            foreach (var (code, store) in languages)
            {
                UiTestHost.Run(() => Vm.ChangeLanguageAsync(code), timeoutSeconds: 300);
                UiTestHost.Settle(10);
                Assert.That(Localizer.Instance.Language.Code, Is.EqualTo(code));
                NameDefaults(english: false);
                var dir = Path.Combine(root, store);
                Directory.CreateDirectory(dir);
                foreach (var device in StoreDevices)
                {
                    DeviceInfo.IsTouch = true;
                    DeviceInfo.IsPhone = device.Phone;
                    var view = new MainView { DataContext = Vm };
                    var screen = new Panel { Width = device.Width, Height = device.Height };
                    screen.Children.Add(view);
                    screen.Children.Add(StatusBar(device.Phone, device.Safe.Top));
                    // Laid out at the device's size in points, drawn at its pixel scale (the headless window is 1×).
                    var scaled = new LayoutTransformControl { LayoutTransform = new ScaleTransform(device.Scale, device.Scale), Child = screen };
                    var window = new Window { Content = scaled, Width = device.Width * device.Scale, Height = device.Height * device.Scale };
                    window.Show();
                    view.SafeAreaOverride = device.Safe;
                    try
                    {
                        UiTestHost.Settle(5);
                        foreach (var (name, open) in shots)
                        {
                            open();
                            UiTestHost.Settle(6);
                            WaitForImages(20);
                            Vm.Toasts.Clear();
                            UiTestHost.Settle(2);
                            SaveOpaque(window, Path.Combine(dir, $"{device.Name}-{name}.png"));
                            while (Sheet.DismissTop()) { }
                        }
                        // App Review's screenshot of the tips (one, in English; not a store screenshot: no device prefix).
                        if (code == "en-US" && device.Phone)
                        {
                            Tips.IsSupported = true;
                            try
                            {
                                UiTestHost.Run(() => Vm.NavigateAsync(Section.Settings));
                                Vm.SupportDevelopment();
                                WaitFor(() => Vm.TipJar is { IsLoading: false });
                                UiTestHost.Settle(4);
                                SaveOpaque(window, Path.Combine(root, "review-tips.png"));
                            }
                            finally
                            {
                                Vm.TipJar = null;
                                Tips.IsSupported = false;
                            }
                        }
                    }
                    finally
                    {
                        CloseWindow(window);
                        DeviceInfo.IsTouch = false;
                        DeviceInfo.IsPhone = false;
                    }
                }
                TestContext.Out.WriteLine($"{store}: {Path.GetFullPath(dir)}");
            }
        }
        finally
        {
            UiTestHost.Run(() => Vm.ChangeLanguageAsync(""), timeoutSeconds: 300);
            UiTestHost.Settle(10);
            NameDefaults(english: true);
            UiTestHost.Run(() => Vm.NavigateAsync(Section.Rosters));
        }
    }

    /// <summary>The status bar a device draws over the app's top edge: the time and a full battery.</summary>
    private static Control StatusBar(bool phone, double height)
    {
        var white = Brushes.White;
        var time = new TextBlock
        {
            Text = "9:41", Foreground = white, FontWeight = FontWeight.SemiBold, FontSize = phone ? 17 : 13,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(phone ? 52 : 20, phone ? 6 : 0, 0, 0),
        };
        var battery = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 1,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(0, phone ? 6 : 0, phone ? 34 : 20, 0),
            Children =
            {
                new Border
                {
                    Width = phone ? 27 : 24, Height = phone ? 13 : 11.5, CornerRadius = new CornerRadius(phone ? 4 : 3.5),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), Padding = new Thickness(1.5),
                    Child = new Border { Background = white, CornerRadius = new CornerRadius(phone ? 2.5 : 2) },
                },
                new Border
                {
                    Width = 1.5, Height = 4.5, Background = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
                    CornerRadius = new CornerRadius(0, 1, 1, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                },
            },
        };
        return new Grid
        {
            Height = height, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, IsHitTestVisible = false,
            Children = { time, battery },
        };
    }

    /// <summary>The window's rendered frame, saved without an alpha channel (App Store Connect turns down screenshots with one).</summary>
    private static void SaveOpaque(Window window, string path)
    {
        using var png = new MemoryStream();
        window.CaptureRenderedFrame()!.Save(png);
        png.Position = 0;
        using var source = SkiaSharp.SKBitmap.Decode(png);
        using var opaque = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(source.Width, source.Height, SkiaSharp.SKColorType.Rgb888x, SkiaSharp.SKAlphaType.Opaque));
        using (var canvas = new SkiaSharp.SKCanvas(opaque))
        {
            canvas.Clear(SkiaSharp.SKColors.Black);
            canvas.DrawBitmap(source, 0, 0);
        }
        using var data = opaque.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }
}
