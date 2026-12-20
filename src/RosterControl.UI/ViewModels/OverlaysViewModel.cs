using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Localization;
using RosterControl.Core.Rules;
using RosterControl.Integrations;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Stream overlays (My history, Windows, with a Riot account): turn the server on, then add overlays (a W/L counter, a
/// rank badge, the last game, a goal, a streak, the randomizer) or carousels of them, each with its own link for an OBS
/// Browser Source (on this PC, or from another PC on the network), its own settings, look and timing.
/// </summary>
public sealed partial class OverlaysViewModel : ObservableObject
{
    private readonly MainWindowViewModel _main;
    private bool _loading;

    public OverlaysViewModel(MainWindowViewModel main)
    {
        _main = main;
        _loading = true;
        var settings = main.OverlaySettings;
        _enabled = settings.Enabled;
        _allowNetwork = settings.AllowNetwork;
        _portText = settings.Port.ToString(L.Culture);
        AddChoices = OverlayTypes.All.Select(t => new OverlayTypeChoice(t)).ToList();
        foreach (var item in settings.Items ?? []) Items.Add(new OverlayItemViewModel(this, item));
        _selected = Items.FirstOrDefault();
        // The OBS steps start closed: open them from their heading.
        _stepsOpen = false;
        _loading = false;
        // This PC's network addresses take a while to list (tens of ms): off the UI thread, filled in when known.
        ApplyNetworkHosts([]);
        OnOverlayDataChanged();
        _ = LoadNetworkHostsAsync();
    }

    private async Task LoadNetworkHostsAsync()
    {
        var hosts = await Task.Run(ReadNetworkHosts);
        ApplyNetworkHosts(hosts);
    }

    internal MainWindowViewModel Main => _main;
    private OverlaySettings Settings => _main.OverlaySettings;

    // ── The server ─────────────────────────────────────────────────────────────────────────────────
    // On/off, the network and the port are a form: nothing listens until the user turns it on and presses Save.

    [ObservableProperty]
    private bool _enabled;

    /// <summary>OBS on another PC on the network (a streaming PC) may load the overlays.</summary>
    [ObservableProperty]
    private bool _allowNetwork;

    [ObservableProperty]
    private string _portText;

    [ObservableProperty]
    private string? _portError;

    /// <summary>The form differs from what's saved (and running).</summary>
    [ObservableProperty]
    private bool _hasUnsavedChanges;

    partial void OnEnabledChanged(bool value) => FormChanged();
    partial void OnAllowNetworkChanged(bool value) => FormChanged();

    partial void OnPortTextChanged(string value)
    {
        PortError = FormPort() is null ? L.F("A number from {0} to {1}.", OverlayServerDefaults.MinPort, OverlayServerDefaults.MaxPort) : null;
        FormChanged();
    }

    private int? FormPort() =>
        int.TryParse(PortText, System.Globalization.NumberStyles.None, L.Culture, out var port) && port is >= OverlayServerDefaults.MinPort and <= OverlayServerDefaults.MaxPort ? port : null;

    private void FormChanged()
    {
        if (_loading) return;
        HasUnsavedChanges = Enabled != Settings.Enabled || AllowNetwork != Settings.AllowNetwork || FormPort() != Settings.Port;
        SaveServerCommand.NotifyCanExecuteChanged();
        RefreshLinks();
    }

    private bool CanSaveServer() => HasUnsavedChanges && PortError is null;

    /// <summary>Saves on/off, the network and the port, and starts, restarts or stops the server to match.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveServer))]
    private void SaveServer()
    {
        if (FormPort() is not { } port) return;
        Settings.Enabled = Enabled;
        Settings.AllowNetwork = AllowNetwork;
        Settings.Port = port;
        _main.SaveOverlaySettings(restartServer: true);
        HasUnsavedChanges = false;
        SaveServerCommand.NotifyCanExecuteChanged();
        Refresh();
    }

    /// <summary>Puts the form back to what's saved.</summary>
    [RelayCommand]
    private void UndoServerChanges()
    {
        _loading = true;
        Enabled = Settings.Enabled;
        AllowNetwork = Settings.AllowNetwork;
        PortText = Settings.Port.ToString(L.Culture);
        PortError = null;
        _loading = false;
        HasUnsavedChanges = false;
        SaveServerCommand.NotifyCanExecuteChanged();
        RefreshLinks();
    }

    /// <summary>"On: 2 overlays connected", "Off", or why it couldn't start.</summary>
    public string StatusText => _main.OverlayError ?? (!_main.OverlaysRunning ? L.T("Off: turn it on and press Save to use the links in OBS.")
        : _main.OverlayConnections switch
        {
            0 => L.T("On. No overlay is open yet."),
            var n => L.P("On. {0} overlay is open (OBS or a browser).", "On. {0} overlays are open (OBS or a browser).", n),
        });

    public bool HasError => _main.OverlayError is not null;

    /// <summary>The header's pill: Live (a page is open), Ready (on, nothing open yet), Off, or Not running (an error).</summary>
    public string StatusBadge => HasError ? L.T("Not running") : !_main.OverlaysRunning ? L.T("Off") : _main.OverlayConnections > 0 ? L.T("Live") : L.T("Ready");
    public bool IsLive => !HasError && _main.OverlaysRunning && _main.OverlayConnections > 0;
    public bool IsReady => !HasError && _main.OverlaysRunning && _main.OverlayConnections == 0;

    /// <summary>
    /// The addresses another PC can reach this one at: its network addresses (the one with a gateway first), then its
    /// name, which stays the same when the router hands out a new address.
    /// </summary>
    public IReadOnlyList<string> NetworkHosts { get; private set; } = [];

    public bool HasNetworkHosts => NetworkHosts.Count > 0;

    /// <summary>The address the links use from another PC (saved; the first of <see cref="NetworkHosts"/> by default).</summary>
    [ObservableProperty]
    private string? _networkHost;

    partial void OnNetworkHostChanged(string? value)
    {
        if (_loading || value is null) return;
        Settings.NetworkHost = value == NetworkHosts.FirstOrDefault() ? "" : value;
        Save();
        RefreshLinks();
    }

    /// <summary>On this PC only: 127.0.0.1. With the network allowed: this PC's network address (or name), so the same link works here and on the streaming PC.</summary>
    private string LinkHost => AllowNetwork && NetworkHost is { Length: > 0 } host ? host : "127.0.0.1";

    /// <summary>An overlay's link: http://{host}:{port}/k/{key}/{id}.</summary>
    internal string Url(string id) => OverlayServer.Address(LinkHost, FormPort() ?? Settings.Port, Settings.Key, id);

    /// <summary>The links use a network address: show which, with the choice of another.</summary>
    public bool ShowNetworkHost => AllowNetwork && HasNetworkHosts;
    public bool NoNetworkAddress => AllowNetwork && !HasNetworkHosts;

    /// <summary>What the links' caption says: where they work.</summary>
    public string LinkCaption => ShowNetworkHost ? L.T("Link (works on this PC and from another PC on your network)") : L.T("Link (works on this PC)");

    private void RefreshLinks()
    {
        foreach (var name in new[] { nameof(ShowNetworkHost), nameof(NoNetworkAddress), nameof(LinkCaption) }) OnPropertyChanged(name);
        foreach (var item in Items) item.RefreshLink();
    }

    [RelayCommand]
    private async Task CopyAsync(string url)
    {
        if (await _main.CopyTextAsync(url)) _main.ShowToast(L.T("Link copied. Paste it into the Browser Source's URL in OBS."), ToastKind.Success);
    }

    /// <summary>Opens an overlay in the browser, to see it (transparent background, so it shows on the browser's own).</summary>
    [RelayCommand]
    private void Open(string url) => _main.Launcher.OpenUrl(url);

    /// <summary>A new random part in the links: the old ones stop working (if one was shared by mistake).</summary>
    [RelayCommand]
    private async Task NewLinksAsync()
    {
        var ok = await _main.ConfirmAsync(L.T("Make new links?"),
            L.T("The overlays get new addresses and the current links stop working. Paste the new ones into OBS afterwards."), L.T("Make new links"));
        if (!ok) return;
        Settings.Key = MainWindowViewModel.NewOverlayKey();
        _main.SaveOverlaySettings();
        _main.RestartOverlayServer();
        Refresh();
    }

    // ── The overlays: a list, and the selected one's settings ────────────────────────────────────────

    public ObservableCollection<OverlayItemViewModel> Items { get; } = [];

    /// <summary>What "Add overlay" offers: every type, with what it shows.</summary>
    public IReadOnlyList<OverlayTypeChoice> AddChoices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowList), nameof(ShowEditor))]
    private OverlayItemViewModel? _selected;

    public bool HasItems => Items.Count > 0;
    public bool HasSelection => Selected is not null;

    partial void OnSelectedChanged(OverlayItemViewModel? oldValue, OverlayItemViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null)
        {
            newValue.IsSelected = true;
            newValue.Refresh();
        }
    }

    /// <summary>Narrow window: the list, or the selected overlay's settings with a way back.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowList), nameof(ShowEditor), nameof(ShowBack))]
    private bool _isNarrow;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowList), nameof(ShowEditor), nameof(ShowBack))]
    private bool _editorOpen;

    public bool ShowList => !IsNarrow || !EditorOpen || Selected is null;
    public bool ShowEditor => Selected is not null && (!IsNarrow || EditorOpen);
    public bool ShowBack => IsNarrow && EditorOpen;

    [RelayCommand]
    private void Select(OverlayItemViewModel item)
    {
        Selected = item;
        EditorOpen = true;
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ShowEditor));
    }

    [RelayCommand]
    private void BackToList() => EditorOpen = false;

    /// <summary>Adds an overlay of a type (a carousel starts with a W/L counter and a rank badge) and opens it.</summary>
    [RelayCommand]
    private void Add(string type)
    {
        var item = OverlayItem.Create(type, UniqueName(MainWindowViewModel.OverlayTypeName(type)));
        (Settings.Items ??= []).Add(item);
        var vm = new OverlayItemViewModel(this, item);
        Items.Add(vm);
        Save();
        OnPropertyChanged(nameof(HasItems));
        Select(vm);
    }

    /// <summary>"W/L counter", then "W/L counter 2"… so each is told apart in the list and in OBS.</summary>
    private string UniqueName(string name)
    {
        var taken = Items.Select(i => i.Item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (var n = 2; ; n++)
            if (!taken.Contains($"{name} {n}")) return $"{name} {n}";
    }

    [RelayCommand]
    private void Duplicate(OverlayItemViewModel item)
    {
        var copy = item.Item.Duplicate(UniqueName(item.Item.Name));
        var index = Items.IndexOf(item) + 1;
        Settings.Items!.Insert(index, copy);
        var vm = new OverlayItemViewModel(this, copy);
        Items.Insert(index, vm);
        Save();
        Select(vm);
    }

    [RelayCommand]
    private async Task DeleteAsync(OverlayItemViewModel item)
    {
        var ok = await _main.ConfirmAsync(L.F("Remove {0}?", item.Item.Name),
            L.T("Its link stops working: remove its Browser Source from OBS too."), L.T("Remove"));
        if (!ok) return;
        var index = Items.IndexOf(item);
        Settings.Items!.Remove(item.Item);
        Items.Remove(item);
        if (Selected == item) Selected = Items.Count == 0 ? null : Items[Math.Clamp(index, 0, Items.Count - 1)];
        EditorOpen = false;
        Save();
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ShowEditor));
    }

    [RelayCommand]
    private void MoveUp(OverlayItemViewModel item) => Move(item, -1);

    [RelayCommand]
    private void MoveDown(OverlayItemViewModel item) => Move(item, 1);

    private void Move(OverlayItemViewModel item, int by)
    {
        var from = Items.IndexOf(item);
        var to = from + by;
        if (from < 0 || to < 0 || to >= Items.Count) return;
        Items.Move(from, to);
        Settings.Items!.RemoveAt(from);
        Settings.Items.Insert(to, item.Item);
        Save();
        foreach (var i in Items) i.RefreshPosition();
    }

    internal bool IsFirst(OverlayItemViewModel item) => Items.Count > 0 && Items[0] == item;
    internal bool IsLast(OverlayItemViewModel item) => Items.Count > 0 && Items[^1] == item;

    // ── Shared by the overlays' previews ─────────────────────────────────────────────────────────────

    /// <summary>The champion the previews show: the one you're playing in a game, else an example.</summary>
    internal OverlayChampionArt? PreviewChampion => _main.InGameChampionArt() ?? _main.ExampleChampionArt();

    /// <summary>Under "Your champion": where it comes from, and whether it can show.</summary>
    public string ChampionNote =>
        !_main.LeagueClientEnabled ? L.T("Needs League client integration: turn it on in Settings. The overlays show your champion while you're in a game.")
        : !_main.LeagueClientInGame ? L.T("Needs “Your champion on the overlays”: turn it on in Settings → League client integration.")
        : _main.InGameChampionArt() is { } playing ? L.F("In a game as {0}: it's on the overlays now.", playing.Name)
        : _main.ExampleChampionArt() is { } example ? L.F("Shows while you're in a game. The preview uses {0} as an example.", example.Name)
        : L.T("Shows while you're in a game.");
    public bool ChampionNeedsClient => !_main.LeagueClientFeatures.HasFlag(Core.Rules.LeagueClientFeatures.InGame);

    private readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap?> _emblems = [];

    internal Avalonia.Media.Imaging.Bitmap? Emblem(string? path)
    {
        if (path is null) return null;
        var tier = path.Replace("emblem/", "").Replace(".png", "");
        if (_emblems.TryGetValue(tier, out var bitmap)) return bitmap;
        try
        {
            bitmap = OverlayServer.Emblem(tier) is { } png ? new Avalonia.Media.Imaging.Bitmap(new MemoryStream(png)) : null;
        }
        catch (Exception)
        {
            bitmap = null; // a preview without its emblem rather than none
        }
        return _emblems[tier] = bitmap;
    }

    /// <summary>The "How to add an overlay to OBS" steps are open.</summary>
    [ObservableProperty]
    private bool _stepsOpen;

    // ──────────────────────────────────────────────────────────────────────────────────────────────

    internal void Save()
    {
        if (_loading) return;
        _main.SaveOverlaySettings();
    }

    /// <summary>New figures (a refresh, a game ended, a setting changed): the list's summaries and the open overlay's preview.</summary>
    internal void OnOverlayDataChanged()
    {
        foreach (var item in Items) item.Refresh(full: item == Selected);
        OnPropertyChanged(nameof(ChampionNote));
        OnPropertyChanged(nameof(ChampionNeedsClient));
        OnServerChanged();
    }

    /// <summary>Everything that depends on the server's settings and this PC's network.</summary>
    internal void Refresh()
    {
        ApplyNetworkHosts(ReadNetworkHosts());
        OnOverlayDataChanged();
    }

    private static IReadOnlyList<string> ReadNetworkHosts()
    {
        var addresses = OverlayServer.NetworkAddresses();
        return addresses.Count > 0 && OverlayServer.MachineName() is { } machine ? [.. addresses, machine] : addresses;
    }

    private void ApplyNetworkHosts(IReadOnlyList<string> hosts)
    {
        NetworkHosts = hosts;
        var wasLoading = _loading;
        _loading = true;
        NetworkHost = NetworkHosts.FirstOrDefault(h => string.Equals(h, Settings.NetworkHost, StringComparison.OrdinalIgnoreCase)) ?? NetworkHosts.FirstOrDefault();
        _loading = wasLoading;
        foreach (var name in new[] { nameof(NetworkHosts), nameof(HasNetworkHosts), nameof(ShowNetworkHost), nameof(NoNetworkAddress), nameof(LinkCaption) })
            OnPropertyChanged(name);
        RefreshLinks();
    }

    /// <summary>The server's state changed (it started, stopped, or a page connected).</summary>
    internal void OnServerChanged()
    {
        foreach (var name in new[] { nameof(StatusText), nameof(HasError), nameof(StatusBadge), nameof(IsLive), nameof(IsReady) }) OnPropertyChanged(name);
    }

    /// <summary>A type's icon (Icons.axaml) and what it shows, for the list and the Add menu.</summary>
    internal static string TypeIcon(string type) => type switch
    {
        OverlayTypes.Record => "trophy",
        OverlayTypes.Badge => "crown",
        OverlayTypes.LastGame => "history",
        OverlayTypes.Goal => "target",
        OverlayTypes.Streak => "flame",
        OverlayTypes.Randomizer => "dices",
        OverlayTypes.Dashboard => "layout-dashboard",
        _ => "layers",
    };

    internal static string TypeDescription(string type) => type switch
    {
        OverlayTypes.Record => L.T("Wins and losses since you reset it, in the queues you pick."),
        OverlayTypes.Badge => L.T("Your rank with its emblem, your name and season stats."),
        OverlayTypes.LastGame => L.T("Your last game's champion, result, KDA, CS and LP. Pops up when a game ends."),
        OverlayTypes.Goal => L.T("How far along one of your goals is, with a bar."),
        OverlayTypes.Streak => L.T("Shows while you've won or lost a few in a row."),
        OverlayTypes.Randomizer => L.T("Your rolls from Random pick: a reel spins and lands on the pick."),
        OverlayTypes.Dashboard => L.T("A full screen of charts about your recent games for another screen: a second monitor, a TV or a tablet's browser."),
        _ => L.T("Takes turns showing several of these, each with its own look."),
    };
}

/// <summary>A type "Add overlay" (or "Add slide") offers.</summary>
public sealed class OverlayTypeChoice(string type)
{
    public string Type { get; } = type;
    public string Name { get; } = MainWindowViewModel.OverlayTypeName(type);
    public string Description { get; } = OverlaysViewModel.TypeDescription(type);
    public string Icon { get; } = OverlaysViewModel.TypeIcon(type);
}

/// <summary>An overlay (or carousel) in the list: its name, link, what it shows, its timing; a carousel's slides.</summary>
public sealed partial class OverlayItemViewModel : ObservableObject
{
    private readonly OverlaysViewModel _owner;
    private readonly bool _loading;

    public OverlayItemViewModel(OverlaysViewModel owner, OverlayItem item)
    {
        _owner = owner;
        Item = item;
        _loading = true;
        _name = item.Name;
        _slideSeconds = item.SlideSeconds;
        Content = item.IsCarousel ? null : OverlayPartViewModel.Create(owner, item);
        Timing = new OverlayTimingViewModel(item.Timing, owner.Save, () => owner.Main.ShowOverlayNow(item.Id), item.IsCarousel);
        SlideChoices = OverlayTypes.Slides.Select(t => new OverlayTypeChoice(t)).ToList();
        foreach (var slide in item.Slides ?? []) Slides.Add(OverlayPartViewModel.Create(owner, slide));
        _selectedSlide = Slides.FirstOrDefault();
        _loading = false;
    }

    public OverlayItem Item { get; }
    public string Type => Item.Type;
    public string TypeName => MainWindowViewModel.OverlayTypeName(Item.Type);
    public string Icon => OverlaysViewModel.TypeIcon(Item.Type);
    public bool IsCarousel => Item.IsCarousel;
    public bool IsDashboard => Item.IsDashboard;
    public string Url => _owner.Url(Item.Id);

    /// <summary>What it shows (null for a carousel: see <see cref="Slides"/>).</summary>
    public OverlayPartViewModel? Content { get; }

    public OverlayTimingViewModel Timing { get; }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private string _name;

    partial void OnNameChanged(string value)
    {
        if (_loading) return;
        var name = value.Trim();
        Item.Name = name.Length == 0 ? TypeName : name.Length > OverlayItem.MaxNameLength ? name[..OverlayItem.MaxNameLength] : name;
        OnPropertyChanged(nameof(DisplayName));
        _owner.Save();
    }

    /// <summary>The list's name: as typed, or the type's while the box is empty.</summary>
    public string DisplayName => Item.Name;

    /// <summary>The list's second line: "W/L counter · 3W 1L", "Carousel · 3 slides", "Streak · hidden now".</summary>
    public string Summary
    {
        get
        {
            if (IsCarousel) return L.F("{0} · {1}", TypeName, L.P("{0} slide", "{0} slides", Slides.Count));
            return Content?.Summary is { Length: > 0 } s ? L.F("{0} · {1}", TypeName, s) : TypeName;
        }
    }

    public bool CanMoveUp => !_owner.IsFirst(this);
    public bool CanMoveDown => !_owner.IsLast(this);

    internal void RefreshPosition()
    {
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
    }

    internal void RefreshLink() => OnPropertyChanged(nameof(Url));

    // ── A carousel ─────────────────────────────────────────────────────────────────────────────────

    public ObservableCollection<OverlayPartViewModel> Slides { get; } = [];

    /// <summary>What "Add slide" offers: every type but the randomizer and carousels.</summary>
    public IReadOnlyList<OverlayTypeChoice> SlideChoices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(HasSlideSelected))]
    private OverlayPartViewModel? _selectedSlide;

    public bool HasSlideSelected => SelectedSlide is not null;
    public bool NoSlides => IsCarousel && Slides.Count == 0;

    partial void OnSelectedSlideChanged(OverlayPartViewModel? oldValue, OverlayPartViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null)
        {
            newValue.IsSelected = true;
            newValue.Refresh();
        }
    }

    [ObservableProperty]
    private double _slideSeconds;

    public string SlideSecondsText => L.F("{0} s", (int)SlideSeconds);

    partial void OnSlideSecondsChanged(double value)
    {
        OnPropertyChanged(nameof(SlideSecondsText));
        if (_loading) return;
        Item.SlideSeconds = Math.Clamp((int)Math.Round(value), OverlayItem.MinSlideSeconds, OverlayItem.MaxSlideSeconds);
        _owner.Save();
    }

    [RelayCommand]
    private void AddSlide(string type)
    {
        var slide = OverlaySlide.Create(type);
        (Item.Slides ??= []).Add(slide);
        var vm = OverlayPartViewModel.Create(_owner, slide);
        Slides.Add(vm);
        SelectedSlide = vm;
        SlidesChanged();
    }

    [RelayCommand]
    private void SelectSlide(OverlayPartViewModel slide) => SelectedSlide = slide;

    [RelayCommand]
    private void RemoveSlide(OverlayPartViewModel slide)
    {
        var index = Slides.IndexOf(slide);
        Item.Slides!.Remove((OverlaySlide)slide.Content);
        Slides.Remove(slide);
        if (SelectedSlide == slide) SelectedSlide = Slides.Count == 0 ? null : Slides[Math.Clamp(index, 0, Slides.Count - 1)];
        SlidesChanged();
    }

    [RelayCommand]
    private void DuplicateSlide(OverlayPartViewModel slide)
    {
        var copy = ((OverlaySlide)slide.Content).Copy();
        var index = Slides.IndexOf(slide) + 1;
        Item.Slides!.Insert(index, copy);
        var vm = OverlayPartViewModel.Create(_owner, copy);
        Slides.Insert(index, vm);
        SelectedSlide = vm;
        SlidesChanged();
    }

    [RelayCommand]
    private void MoveSlideUp(OverlayPartViewModel slide) => MoveSlide(slide, -1);

    [RelayCommand]
    private void MoveSlideDown(OverlayPartViewModel slide) => MoveSlide(slide, 1);

    private void MoveSlide(OverlayPartViewModel slide, int by)
    {
        var from = Slides.IndexOf(slide);
        var to = from + by;
        if (from < 0 || to < 0 || to >= Slides.Count) return;
        Slides.Move(from, to);
        var model = Item.Slides![from];
        Item.Slides.RemoveAt(from);
        Item.Slides.Insert(to, model);
        SlidesChanged();
    }

    private void SlidesChanged()
    {
        for (var i = 0; i < Slides.Count; i++) Slides[i].SetPosition(i, Slides.Count);
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(NoSlides));
        _owner.Save();
    }

    /// <summary>What the preview shows: the overlay, or a carousel's selected slide.</summary>
    public OverlayPartViewModel? Preview => IsCarousel ? SelectedSlide : Content;

    [RelayCommand]
    private void ShowNow() => _owner.Main.ShowOverlayNow(Item.Id);

    /// <summary>New figures: the summary always; the settings and preview when it's the one open (<paramref name="full"/>).</summary>
    internal void Refresh(bool full = true)
    {
        if (full)
        {
            Content?.Refresh();
            for (var i = 0; i < Slides.Count; i++)
            {
                Slides[i].SetPosition(i, Slides.Count);
                Slides[i].Refresh();
            }
        }
        else Content?.RefreshSummary();
        OnPropertyChanged(nameof(Summary));
        RefreshPosition();
    }
}
