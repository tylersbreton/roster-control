using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RosterControl.UI.ViewModels;

/// <summary>A page that can be one of the phone's four tabs or a row of the More sheet.</summary>
/// <param name="Label">In English; translated where it's shown.</param>
/// <param name="Short">The portrait iPad's last tab while the page is open from More (it has less room).</param>
/// <param name="Group">The More sheet's heading over it (in English), if More has groups.</param>
public sealed record NavPage(Section Section, string Icon, string Label, string Short, string? Group = null);

/// <summary>One page on the tab bar (or the capsules, or the portrait iPad's top tabs) or in the More sheet.</summary>
public sealed partial class NavTab(NavPage page) : ObservableObject
{
    public NavPage Page { get; } = page;
    public Section Section => Page.Section;
    public string Icon => Page.Icon;
    public string Label => Page.Label;

    /// <summary>In More: the group's heading over its first page.</summary>
    public string? Heading { get; init; }
    public bool HasHeading => Heading is not null;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Next patch's dot (a new preview) on its own tab or row.</summary>
    [ObservableProperty]
    private bool _showDot;
}

/// <summary>One of the four tabs in Settings: which page it shows. Picking a page another tab has swaps the two.</summary>
public sealed partial class TabSlotViewModel(MainWindowViewModel shell, int index) : ObservableObject
{
    public string Title => L.F("Tab {0}", index + 1);
    public IReadOnlyList<NavPage> Pages => shell.AvailablePages;

    private NavPage? _page;

    public NavPage? Page
    {
        get => _page;
        set
        {
            if (value is null || value == _page) return;
            shell.SetTab(index, value.Section);
        }
    }

    internal void Show(NavPage page)
    {
        _page = page;
        OnPropertyChanged(nameof(Page));
    }
}

/// <summary>
/// The phone's tabs: four pages on the tab bar (the Duo's capsules, the portrait iPad's top tabs), the rest in More. The
/// four are chosen in Settings; until then they're the default ones (with a Riot account: Match history and Insights
/// instead of Items and Runes).
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The chosen tabs as section names ("Rosters,Champions,Items,Runes"); empty: the default ones.</summary>
    public const string TabsKey = "ui.tabs";

    private const string PrepareGroup = "PREPARE";
    private const string HistoryGroup = "MY HISTORY";
    private const string LibraryGroup = "LIBRARY";

    /// <summary>Every page a tab can show, in the More sheet's order, under the sidebar's headings.</summary>
    public static readonly IReadOnlyList<NavPage> TabPages =
    [
        new(Section.Rosters, "layout-grid", L.N("Rosters"), L.N("Rosters"), PrepareGroup),
        new(Section.Counters, "swords", L.N("Counter Picks"), L.N("Counter Picks"), PrepareGroup),
        new(Section.CounterPlan, "clipboard-list", L.N("Counter plan"), L.N("Counter plan"), PrepareGroup),
        new(Section.Matchup, "target", L.N("Lane matchup"), L.N("Lane matchup"), PrepareGroup),
        new(Section.Draft, "list-ordered", L.N("Draft"), L.N("Draft"), PrepareGroup),
        new(Section.Random, "dices", L.N("Random pick"), L.N("Random"), PrepareGroup),
        new(Section.TierLists, "rows-3", L.N("Tier lists"), L.N("Tier lists"), PrepareGroup),
        new(Section.Gallery, "globe", L.N("Build gallery"), L.N("Build gallery"), PrepareGroup),
        new(Section.Games, "history", L.N("Match history"), L.N("Match history"), HistoryGroup),
        new(Section.Rank, "trending-up", L.N("Rank"), L.N("Rank"), HistoryGroup),
        new(Section.Insights, "chart-line", L.N("Insights"), L.N("Insights"), HistoryGroup),
        new(Section.RoleInsights, "layers", L.N("Roles"), L.N("Roles"), HistoryGroup),
        new(Section.MatchupInsights, "crosshair", L.N("Matchups"), L.N("Matchups"), HistoryGroup),
        new(Section.Discord, "send", L.N("Discord integration"), L.N("Discord"), HistoryGroup),
        new(Section.Champions, "library-big", L.N("Champions"), L.N("Champions"), LibraryGroup),
        new(Section.Items, "shopping-bag", L.N("Items"), L.N("Items"), LibraryGroup),
        new(Section.Runes, "sparkles", L.N("Runes"), L.N("Runes"), LibraryGroup),
        new(Section.Stats, "table", L.N("Champion stats"), L.N("Stats"), LibraryGroup),
        new(Section.NextPatch, "flask-conical", L.N("Next patch"), L.N("Next patch"), LibraryGroup),
    ];

    public static readonly IReadOnlyList<Section> DefaultTabs = [Section.Rosters, Section.Champions, Section.Items, Section.Runes];

    /// <summary>The pages this app has now.</summary>
    public IReadOnlyList<NavPage> AvailablePages => [.. TabPages.Where(IsAvailable)];

    /// <summary>The history pages need a Riot account.</summary>
    private bool IsAvailable(NavPage page) => page.Group != HistoryGroup || HasRiotAccount;

    /// <summary>With a Riot account the history is a tab away: Match history and Insights take Items' and Runes' places.</summary>
    public static readonly IReadOnlyList<Section> HistoryTabs = [Section.Rosters, Section.Champions, Section.Games, Section.Insights];

    // Linking or unlinking an account changes the pages, and the automatic tabs.
    partial void OnRiotAccountChanged(RosterControl.Core.GameData.RiotAccount? value) => BuildTabs();

    [ObservableProperty]
    private NavTab _tab1 = new(TabPages[0]);

    [ObservableProperty]
    private NavTab _tab2 = new(TabPages[1]);

    [ObservableProperty]
    private NavTab _tab3 = new(TabPages[2]);

    [ObservableProperty]
    private NavTab _tab4 = new(TabPages[3]);

    /// <summary>The More sheet's pages: every one that isn't a tab (Settings follows them).</summary>
    public ObservableCollection<NavTab> MoreRows { get; } = [];

    /// <summary>Settings' four tab pickers.</summary>
    public IReadOnlyList<TabSlotViewModel> TabSlots => _tabSlots ??= [.. Enumerable.Range(0, 4).Select(i => new TabSlotViewModel(this, i))];
    private IReadOnlyList<TabSlotViewModel>? _tabSlots;

    /// <summary>Whether the tabs are chosen ones (Settings offers to go back to the default).</summary>
    public bool HasChosenTabs => ChosenTabs() is not null;

    /// <summary>Settings shows the tab pickers where there's a tab bar: phones, the Duo, a portrait iPad.</summary>
    public bool ShowTabSettings => ShowBottomBar || HasCapsules || IsTabs;

    private IReadOnlyList<NavTab> Tabs => [Tab1, Tab2, Tab3, Tab4];

    /// <summary>The saved four, or null (none saved, or not four different pages this app has now).</summary>
    private List<Section>? ChosenTabs()
    {
        var saved = _preferences.Get(TabsKey, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(name => Enum.TryParse<Section>(name, out var s) && AvailablePages.Any(p => p.Section == s) ? s : (Section?)null).ToList();
        return saved.Count == 4 && saved.All(s => s is not null) && saved.Distinct().Count() == 4 ? [.. saved.Select(s => s!.Value)] : null;
    }

    /// <summary>The tabs when none are chosen: the history's two most used pages once there's a Riot account.</summary>
    private IReadOnlyList<Section> AutomaticTabs() => HasRiotAccount ? HistoryTabs : DefaultTabs;

    /// <summary>Rebuilds the tab bar and More from the chosen (or default) tabs.</summary>
    private void BuildTabs()
    {
        var sections = (IReadOnlyList<Section>?)ChosenTabs() ?? AutomaticTabs();
        NavTab Tab(Section s) => new(TabPages.First(p => p.Section == s));
        Tab1 = Tab(sections[0]);
        Tab2 = Tab(sections[1]);
        Tab3 = Tab(sections[2]);
        Tab4 = Tab(sections[3]);
        MoreRows.Clear();
        string? group = null;
        foreach (var page in AvailablePages.Where(p => !sections.Contains(p.Section)))
        {
            MoreRows.Add(new NavTab(page) { Heading = page.Group != group ? page.Group : null });
            group = page.Group;
        }
        for (var i = 0; i < 4; i++) TabSlots[i].Show(Tabs[i].Page);
        SyncTabs();
        OnPropertyChanged(nameof(HasChosenTabs));
    }

    /// <summary>Highlights the open page's tab or row, and Next patch's dot.</summary>
    private void SyncTabs()
    {
        foreach (var tab in Tabs.Concat(MoreRows))
        {
            tab.IsSelected = tab.Section == CurrentSection;
            tab.ShowDot = tab.Section == Section.NextPatch && HasUnseenNextPatch;
        }
        OnPropertyChanged(nameof(IsMoreSection));
        OnPropertyChanged(nameof(MoreTabText));
        OnPropertyChanged(nameof(HasUnseenInMore));
    }

    /// <summary>More's dot: Next patch has news and it's in More.</summary>
    public bool HasUnseenInMore => HasUnseenNextPatch && MoreRows.Any(r => r.Section == Section.NextPatch);

    partial void OnHasUnseenNextPatchChanged(bool value) => SyncTabs();

    /// <summary>Puts a page on tab <paramref name="index"/>; if another tab had it, that tab takes this one's page.</summary>
    public void SetTab(int index, Section section)
    {
        var sections = Tabs.Select(t => t.Section).ToList();
        var other = sections.IndexOf(section);
        if (other == index) return;
        if (other >= 0) sections[other] = sections[index];
        sections[index] = section;
        _preferences.Set(TabsKey, string.Join(",", sections));
        BuildTabs();
    }

    /// <summary>Back to the default tabs.</summary>
    [RelayCommand]
    private void ResetTabs()
    {
        _preferences.Set(TabsKey, "");
        BuildTabs();
    }
}
