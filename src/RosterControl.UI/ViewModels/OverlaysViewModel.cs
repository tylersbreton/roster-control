using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Localization;
using RosterControl.Core.Rules;
using RosterControl.Integrations;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Stream overlays (My history, Windows, with a Riot account): turn the server on, copy each overlay's link for an OBS
/// Browser Source (on this PC, or from another PC on the network), and set what each shows and how it looks.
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
        _label = settings.Record.Label;
        _recordWinRate = settings.Record.ShowWinRate;
        _recordLpChange = settings.Record.ShowLpChange;
        _nameOverride = settings.Badge.NameOverride;
        _showEmblem = settings.Badge.ShowEmblem;
        _showName = settings.Badge.ShowName;
        _showRank = settings.Badge.ShowRank;
        _showSeasonRecord = settings.Badge.ShowSeasonRecord;
        _showLpToday = settings.Badge.ShowLpChange;
        _showKda = settings.Badge.ShowKda;
        _showCsPerMinute = settings.Badge.ShowCsPerMinute;
        RecordQueues =
        [
            new(RiotQueues.RankedSolo, L.T("Ranked Solo/Duo")),
            new(RiotQueues.RankedFlex, L.T("Ranked Flex")),
            new(RiotQueues.NormalDraft, L.T("Normal draft")),
            new(RiotQueues.Aram, L.T("ARAM")),
            new(OverlayQueues.Other, L.T("Other queues")),
        ];
        foreach (var q in RecordQueues)
        {
            q.IsSelected = settings.Record.Queues.Contains(q.Queue);
            q.PropertyChanged += (_, _) => SaveQueues();
        }
        BadgeQueues = [new("RANKED_SOLO_5x5", L.T("Ranked Solo/Duo")), new("RANKED_FLEX_SR", L.T("Ranked Flex"))];
        _badgeQueue = BadgeQueues.FirstOrDefault(c => c.Value == settings.Badge.Queue) ?? BadgeQueues[0];
        TopChampionChoices = [new(0, L.T("None")), new(1, "1"), new(2, "2"), new(3, "3")];
        _topChampions = TopChampionChoices.FirstOrDefault(c => c.Value == settings.Badge.TopChampions) ?? TopChampionChoices[0];
        RecordStyle = new OverlayStyleViewModel(settings.Record.Style, OverlayStyle.ForRecord, () => Save());
        BadgeStyle = new OverlayStyleViewModel(settings.Badge.Style, OverlayStyle.ForBadge, () => Save());
        RecordTiming = new OverlayTimingViewModel(settings.Record.Timing, () => Save(), () => main.ShowOverlayNow("record"));
        BadgeTiming = new OverlayTimingViewModel(settings.Badge.Timing, () => Save(), () => main.ShowOverlayNow("badge"));
        // The OBS steps start closed: open them from their heading.
        _stepsOpen = false;
        _loading = false;
        Refresh();
    }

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

    public string RecordUrl => OverlayServer.Address(LinkHost, FormPort() ?? Settings.Port, Settings.Key, "record");
    public string BadgeUrl => OverlayServer.Address(LinkHost, FormPort() ?? Settings.Port, Settings.Key, "badge");

    /// <summary>The links use a network address: show which, with the choice of another.</summary>
    public bool ShowNetworkHost => AllowNetwork && HasNetworkHosts;
    public bool NoNetworkAddress => AllowNetwork && !HasNetworkHosts;

    /// <summary>What the links' caption says: where they work.</summary>
    public string LinkCaption => ShowNetworkHost ? L.T("Link (works on this PC and from another PC on your network)") : L.T("Link (works on this PC)");

    private void RefreshLinks()
    {
        foreach (var name in new[] { nameof(RecordUrl), nameof(BadgeUrl), nameof(ShowNetworkHost), nameof(NoNetworkAddress), nameof(LinkCaption) })
            OnPropertyChanged(name);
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

    // ── W/L counter ────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    private string _label;

    [ObservableProperty]
    private bool _recordWinRate;

    [ObservableProperty]
    private bool _recordLpChange;

    public IReadOnlyList<OverlayQueueChoice> RecordQueues { get; }

    partial void OnLabelChanged(string value)
    {
        if (_loading) return;
        Settings.Record.Label = value.Length > 40 ? value[..40] : value;
        Save();
    }

    partial void OnRecordWinRateChanged(bool value) { if (!_loading) { Settings.Record.ShowWinRate = value; Save(); } }
    partial void OnRecordLpChangeChanged(bool value) { if (!_loading) { Settings.Record.ShowLpChange = value; Save(); } }

    private void SaveQueues()
    {
        if (_loading) return;
        Settings.Record.Queues = RecordQueues.Where(q => q.IsSelected).Select(q => q.Queue).ToList();
        Save();
    }

    /// <summary>Starts counting again from now.</summary>
    [RelayCommand]
    private void Reset()
    {
        Settings.Record.ResetAt = DateTimeOffset.UtcNow;
        Save();
    }

    /// <summary>"3W 1L since Dec 9, 3:42 PM"</summary>
    public string RecordText
    {
        get
        {
            var (wins, losses, waiting) = _main.OverlayRecordCount();
            var since = Settings.Record.ResetAt.ToLocalTime();
            return L.F("{0} since {1}", PlayerStatsFormat.Record(wins, losses), L.MonthDay(since.DateTime) + " " + since.ToString("t", L.Culture));
        }
    }

    /// <summary>Said when the count has a game only the League client has reported so far.</summary>
    public string? RecordNote => _main.OverlayRecordCount().Waiting > 0 ? L.T("The newest game is from the League client until Riot publishes it, a minute or two after it ends.") : null;

    public bool NoQueuePicked => RecordQueues.All(q => !q.IsSelected);

    // ── Rank badge ─────────────────────────────────────────────────────────────────────────────────

    public IReadOnlyList<Choice<string>> BadgeQueues { get; }

    [ObservableProperty]
    private Choice<string> _badgeQueue;

    [ObservableProperty]
    private string _nameOverride;

    [ObservableProperty]
    private bool _showEmblem;

    [ObservableProperty]
    private bool _showName;

    [ObservableProperty]
    private bool _showRank;

    [ObservableProperty]
    private bool _showSeasonRecord;

    [ObservableProperty]
    private bool _showLpToday;

    [ObservableProperty]
    private bool _showKda;

    [ObservableProperty]
    private bool _showCsPerMinute;

    public IReadOnlyList<Choice<int>> TopChampionChoices { get; }

    [ObservableProperty]
    private Choice<int> _topChampions;

    /// <summary>The Riot ID's name, shown when no other name is set.</summary>
    public string NamePlaceholder => _main.RiotAccount?.GameName ?? "";

    partial void OnBadgeQueueChanged(Choice<string> value) { if (!_loading && value is not null) { Settings.Badge.Queue = value.Value; Save(); } }
    partial void OnNameOverrideChanged(string value) { if (!_loading) { Settings.Badge.NameOverride = value.Length > 40 ? value[..40] : value; Save(); } }
    partial void OnShowEmblemChanged(bool value) { if (!_loading) { Settings.Badge.ShowEmblem = value; Save(); } }
    partial void OnShowNameChanged(bool value) { if (!_loading) { Settings.Badge.ShowName = value; Save(); } }
    partial void OnShowRankChanged(bool value) { if (!_loading) { Settings.Badge.ShowRank = value; Save(); } }
    partial void OnShowSeasonRecordChanged(bool value) { if (!_loading) { Settings.Badge.ShowSeasonRecord = value; Save(); } }
    partial void OnShowLpTodayChanged(bool value) { if (!_loading) { Settings.Badge.ShowLpChange = value; Save(); } }
    partial void OnShowKdaChanged(bool value) { if (!_loading) { Settings.Badge.ShowKda = value; Save(); } }
    partial void OnShowCsPerMinuteChanged(bool value) { if (!_loading) { Settings.Badge.ShowCsPerMinute = value; Save(); } }
    partial void OnTopChampionsChanged(Choice<int> value) { if (!_loading && value is not null) { Settings.Badge.TopChampions = value.Value; Save(); } }

    /// <summary>The badge's rank now ("Gold II · 64 LP"), or Unranked.</summary>
    public string BadgeRankText => _main.RiotHistory.Ranks.FirstOrDefault(r => r.Queue == Settings.Badge.Queue && r.Tier.Length > 0) is { } rank
        ? MainWindowViewModel.RankText(rank.Tier, rank.Division, rank.Lp)
        : L.T("Unranked");

    // ── Previews: the overlays' own figures, drawn with their looks ───────────────────────────────────

    /// <summary>The champion the previews show: the one you're playing in a game, else an example.</summary>
    private OverlayChampionArt? PreviewChampion => _main.InGameChampionArt() ?? _main.ExampleChampionArt();
    public OverlayChampionArt? RecordChampion => Settings.Record.Style.Champion == OverlayChampionModes.Off ? null : PreviewChampion;
    public OverlayChampionArt? BadgeChampion => Settings.Badge.Style.Champion == OverlayChampionModes.Off ? null : PreviewChampion;

    /// <summary>Under "Your champion": where it comes from, and whether it can show.</summary>
    public string ChampionNote =>
        !_main.LeagueClientEnabled ? L.T("Needs League client integration: turn it on in Settings. The overlays show your champion while you're in a game.")
        : _main.InGameChampionArt() is { } playing ? L.F("In a game as {0}: it's on the overlays now.", playing.Name)
        : _main.ExampleChampionArt() is { } example ? L.F("Shows while you're in a game. The preview uses {0} as an example.", example.Name)
        : L.T("Shows while you're in a game.");
    public bool ChampionNeedsClient => !_main.LeagueClientEnabled;

    public RecordOverlayData? RecordPreview => _main.RecordOverlayData();

    /// <summary>The label as the page shows it (in capitals).</summary>
    public string RecordPreviewLabel => (RecordPreview?.Label ?? "").ToUpper(L.Culture);
    public bool HasRecordPreviewLabel => RecordPreviewLabel.Length > 0;
    public IBrush RecordPreviewLpBrush => RecordPreview?.LpPositive == false ? RecordStyle.LossBrush : RecordStyle.WinBrush;

    /// <summary>The badge's figures, with each stat's color from the badge's look.</summary>
    public BadgePreview? BadgePreview
    {
        get
        {
            if (_main.BadgeOverlayData() is not { } data) return null;
            var stats = data.Stats.Select(x => new OverlayPreviewStat(x.Label, x.Value,
                x.Tone == "win" ? BadgeStyle.WinBrush : x.Tone == "loss" ? BadgeStyle.LossBrush : BadgeStyle.TextBrush)).ToList();
            return new BadgePreview(data, Emblem(data.Emblem), stats);
        }
    }

    private readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap?> _emblems = [];

    private Avalonia.Media.Imaging.Bitmap? Emblem(string? path)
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

    public OverlayStyleViewModel RecordStyle { get; }
    public OverlayStyleViewModel BadgeStyle { get; }
    public OverlayTimingViewModel RecordTiming { get; }
    public OverlayTimingViewModel BadgeTiming { get; }

    /// <summary>The "How to add an overlay to OBS" steps are open.</summary>
    [ObservableProperty]
    private bool _stepsOpen;

    // ──────────────────────────────────────────────────────────────────────────────────────────────

    private void Save()
    {
        if (_loading) return;
        _main.SaveOverlaySettings();
    }

    /// <summary>New figures (a refresh, a game ended, a setting changed): what the page shows about them.</summary>
    internal void OnOverlayDataChanged()
    {
        OnPropertyChanged(nameof(RecordText));
        OnPropertyChanged(nameof(RecordNote));
        OnPropertyChanged(nameof(NoQueuePicked));
        OnPropertyChanged(nameof(BadgeRankText));
        foreach (var name in new[] { nameof(RecordPreview), nameof(RecordPreviewLabel), nameof(HasRecordPreviewLabel), nameof(RecordPreviewLpBrush) }) OnPropertyChanged(name);
        OnPropertyChanged(nameof(BadgePreview));
        foreach (var name in new[] { nameof(RecordChampion), nameof(BadgeChampion), nameof(ChampionNote), nameof(ChampionNeedsClient) }) OnPropertyChanged(name);
        OnServerChanged();
    }

    /// <summary>Everything that depends on the server's settings and this PC's network.</summary>
    internal void Refresh()
    {
        var addresses = OverlayServer.NetworkAddresses();
        NetworkHosts = addresses.Count > 0 && OverlayServer.MachineName() is { } machine ? [.. addresses, machine] : addresses;
        var wasLoading = _loading;
        _loading = true;
        NetworkHost = NetworkHosts.FirstOrDefault(h => string.Equals(h, Settings.NetworkHost, StringComparison.OrdinalIgnoreCase)) ?? NetworkHosts.FirstOrDefault();
        _loading = wasLoading;
        OnPropertyChanged(nameof(NetworkHosts));
        OnPropertyChanged(nameof(HasNetworkHosts));
        OnPropertyChanged(nameof(NamePlaceholder));
        RefreshLinks();
        OnOverlayDataChanged();
    }

    /// <summary>The server's state changed (it started, stopped, or a page connected).</summary>
    internal void OnServerChanged()
    {
        foreach (var name in new[] { nameof(StatusText), nameof(HasError), nameof(StatusBadge), nameof(IsLive), nameof(IsReady) }) OnPropertyChanged(name);
    }
}

/// <summary>A queue the W/L counter can count, ticked or not.</summary>
public sealed partial class OverlayQueueChoice(int queue, string label) : ObservableObject
{
    public int Queue { get; } = queue;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>An overlay's look: a preset, then layout, alignment, font, size, colors, background, corners and effects.</summary>
public sealed partial class OverlayStyleViewModel : ObservableObject
{
    private readonly OverlayStyle _style;
    private readonly Func<OverlayStyle> _defaults;
    private readonly Action _changed;
    private bool _loading;

    public OverlayStyleViewModel(OverlayStyle style, Func<OverlayStyle> defaults, Action changed)
    {
        _style = style;
        _defaults = defaults;
        _changed = changed;
        Presets = [new(OverlayPresets.Bar, L.T("Bar")), new(OverlayPresets.Card, L.T("Card")), new(OverlayPresets.Large, L.T("Large"))];
        Layouts = [new("horizontal", L.T("Side by side")), new("vertical", L.T("Stacked"))];
        Aligns = [new("left", L.T("Left")), new("center", L.T("Center")), new("right", L.T("Right"))];
        Champions = [new(OverlayChampionModes.Off, L.T("Don't show")), new(OverlayChampionModes.Icon, L.T("Icon")), new(OverlayChampionModes.Splash, L.T("Splash art"))];
        Load();
    }

    public IReadOnlyList<Choice<string>> Presets { get; }
    public IReadOnlyList<Choice<string>> Layouts { get; }
    public IReadOnlyList<Choice<string>> Aligns { get; }
    public IReadOnlyList<Choice<string>> Champions { get; }

    /// <summary>Fonts every Windows PC has; any other installed font's name can be typed.</summary>
    public IReadOnlyList<string> Fonts { get; } = ["Segoe UI", "Bahnschrift", "Arial", "Arial Black", "Impact", "Trebuchet MS", "Verdana", "Georgia", "Consolas", "Segoe UI Black"];

    [ObservableProperty] private Choice<string>? _preset;
    [ObservableProperty] private Choice<string>? _layout;
    [ObservableProperty] private Choice<string>? _align;
    [ObservableProperty] private Choice<string>? _champion;
    [ObservableProperty] private string _font = "";
    [ObservableProperty] private double _size;
    [ObservableProperty] private string _text = "";
    [ObservableProperty] private string _muted = "";
    [ObservableProperty] private string _accent = "";
    [ObservableProperty] private string _win = "";
    [ObservableProperty] private string _loss = "";
    [ObservableProperty] private string _background = "";
    [ObservableProperty] private double _backgroundOpacity;
    [ObservableProperty] private double _radius;
    [ObservableProperty] private bool _shadow;
    [ObservableProperty] private bool _border;
    [ObservableProperty] private bool _animate;

    public IBrush TextBrush => Swatch(Text);
    public IBrush MutedBrush => Swatch(Muted);
    public IBrush AccentBrush => Swatch(Accent);
    public IBrush WinBrush => Swatch(Win);
    public IBrush LossBrush => Swatch(Loss);
    public IBrush BackgroundBrush => Swatch(Background);

    public string SizeText => L.F("{0}%", (int)Size);
    public string OpacityText => L.F("{0}%", (int)BackgroundOpacity);
    public string RadiusText => L.F("{0} px", (int)Radius);

    private static IBrush Swatch(string hex) => OverlayColors.Normalize(hex, "") is { Length: 7 } color ? Palette.Hex(color) : Brushes.Transparent;

    // ── The preview: the page's sizes (CSS px at 100%), scaled down to fit the overlays page ─────────

    public bool IsBar => _style.Preset == OverlayPresets.Bar;
    public bool IsCard => _style.Preset == OverlayPresets.Card;
    public bool IsLarge => _style.Preset == OverlayPresets.Large;
    public bool IsVertical => _style.Layout == "vertical";
    public Avalonia.Layout.Orientation PanelOrientation => IsVertical ? Avalonia.Layout.Orientation.Vertical : Avalonia.Layout.Orientation.Horizontal;
    /// <summary>The badge's name, rank, stats and champions: one line in the bar look, stacked otherwise.</summary>
    public Avalonia.Layout.Orientation LineOrientation => IsBar ? Avalonia.Layout.Orientation.Horizontal : Avalonia.Layout.Orientation.Vertical;
    public double LineSpacing => IsBar ? 14 : 3;

    /// <summary>The champion you're playing: its icon at the start of the overlay, or its splash art behind it.</summary>
    public bool ShowsChampion => _style.Champion != OverlayChampionModes.Off;
    public bool ShowsIcon => _style.Champion == OverlayChampionModes.Icon;
    public bool ShowsSplash => _style.Champion == OverlayChampionModes.Splash;
    /// <summary>The icon's size (overlay.html: PORTRAIT).</summary>
    public double PortraitPx => BasePx * (IsBar ? 1.5 : IsCard ? 3 : 4.4);

    /// <summary>Where the splash art goes: away from the text (right; left when right-aligned; top when stacked). overlay.html: art-*.</summary>
    private string ArtSide => IsVertical ? "top" : _style.Align == "right" ? "left" : "right";

    private static Avalonia.RelativePoint At(double x, double y) => new(x, y, Avalonia.RelativeUnit.Relative);

    /// <summary>From the text's side toward the art's.</summary>
    private (Avalonia.RelativePoint Start, Avalonia.RelativePoint End) ArtDirection => ArtSide switch
    {
        "top" => (At(0.5, 1), At(0.5, 0)),
        "left" => (At(1, 0.5), At(0, 0.5)),
        _ => (At(0, 0.5), At(1, 0.5)),
    };

    /// <summary>Over everything: the background color, solid behind the text, fading out over the champion.</summary>
    public IBrush SplashShade
    {
        get
        {
            if (!Avalonia.Media.Color.TryParse(_style.Background, out var c)) c = Colors.Black;
            var solid = Avalonia.Media.Color.FromArgb((byte)Math.Round(Math.Max(70, _style.BackgroundOpacity) * 2.55), c.R, c.G, c.B);
            var (start, end) = ArtDirection;
            return new LinearGradientBrush
            {
                StartPoint = start, EndPoint = end,
                GradientStops = { new GradientStop(solid, 0), new GradientStop(solid, 0.3), new GradientStop(Avalonia.Media.Color.FromArgb(0, c.R, c.G, c.B), 0.85) },
            };
        }
    }

    /// <summary>The art's own edge on the text's side fades out.</summary>
    public IBrush SplashMask
    {
        get
        {
            var (start, end) = ArtDirection;
            return new LinearGradientBrush { StartPoint = start, EndPoint = end, GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 0.35) } };
        }
    }

    // The art's area in a 4×4 grid over the panel: three quarters on its side; in the bar look a block at the end.
    public int SplashColumn => ArtSide == "right" ? 1 : 0;
    public int SplashColumnSpan => ArtSide == "top" ? 4 : 3;
    public int SplashRowSpan => ArtSide == "top" ? 3 : 4;
    public double SplashWidth => IsBar && ArtSide != "top" ? BasePx * 7.5 : double.NaN;
    public Avalonia.Layout.HorizontalAlignment SplashAlign => !IsBar ? Avalonia.Layout.HorizontalAlignment.Stretch
        : ArtSide == "left" ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right;

    /// <summary>The page's base font size for the preset (overlay.html: BASE).</summary>
    public double BasePx => IsCard ? 24 : 26;
    public double SmallPx => BasePx * 0.72;
    public double LabelPx => BasePx * 0.7;
    public double NotePx => BasePx * 0.6;
    public double BigPx => BasePx * (IsBar ? 1 : IsCard ? 1.9 : 3.2);
    public double EmblemPx => BasePx * (IsBar ? 2.2 : IsCard ? 4.6 : 7);
    public double ChampPx => SmallPx * 1.9;
    public Avalonia.Thickness PanelPadding
    {
        get
        {
            // With splash art: room for it on its side (overlay.html: .panel.art-*).
            double x = BasePx * 0.85, y = BasePx * 0.55, room = BasePx * (IsBar ? 6 : 5.5);
            return !ShowsSplash ? new(x, y)
                : ArtSide == "top" ? new(x, BasePx * 5, x, y)
                : ArtSide == "left" ? new(room, y, x, y)
                : new(x, y, room, y);
        }
    }
    public Avalonia.CornerRadius PanelRadius => new(_style.Radius);
    public IBrush PanelBorderBrush => _style.Border ? AccentBrush : Brushes.Transparent;
    public FontFamily PreviewFont => new(_style.Font + ", Segoe UI, Inter");
    /// <summary>Stacked: centered, as the page centers a vertical layout.</summary>
    public Avalonia.Layout.HorizontalAlignment ContentAlign => IsVertical ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Left;

    /// <summary>The section's one-line summary: "Card · Segoe UI · 100%".</summary>
    public string Summary => ShowsChampion
        ? L.F("{0} · {1}", L.F("{0} · {1} · {2}", Preset?.Label ?? "", _style.Font, SizeText), Champion?.Label ?? "")
        : L.F("{0} · {1} · {2}", Preset?.Label ?? "", _style.Font, SizeText);

    public Avalonia.Layout.HorizontalAlignment PreviewAlign => _style.Align switch
    {
        "center" => Avalonia.Layout.HorizontalAlignment.Center,
        "right" => Avalonia.Layout.HorizontalAlignment.Right,
        _ => Avalonia.Layout.HorizontalAlignment.Left,
    };

    /// <summary>The background color at its opacity.</summary>
    public IBrush PanelBrush
    {
        get
        {
            if (!Avalonia.Media.Color.TryParse(_style.Background, out var c)) c = Colors.Black;
            return new SolidColorBrush(Avalonia.Media.Color.FromArgb((byte)Math.Round(_style.BackgroundOpacity * 2.55), c.R, c.G, c.B));
        }
    }

    /// <summary>The overlay's size, at 80% so a card sits in the preview as it would in a corner of the stream.</summary>
    public ITransform PreviewTransform => new ScaleTransform(_style.Size / 100.0 * 0.8, _style.Size / 100.0 * 0.8);

    public IEffect? PreviewShadow => _style.Shadow ? new DropShadowEffect { BlurRadius = 5, OffsetX = 0, OffsetY = 2, Color = Colors.Black, Opacity = 0.85 } : null;

    private static readonly string[] PreviewProperties =
    [
        nameof(IsBar), nameof(IsCard), nameof(IsLarge), nameof(IsVertical), nameof(PanelOrientation), nameof(LineOrientation), nameof(LineSpacing), nameof(ShowsChampion), nameof(ShowsIcon), nameof(ShowsSplash), nameof(PortraitPx), nameof(SplashShade), nameof(SplashMask), nameof(SplashColumn), nameof(SplashColumnSpan), nameof(SplashRowSpan), nameof(SplashWidth), nameof(SplashAlign), nameof(BasePx), nameof(SmallPx), nameof(LabelPx),
        nameof(NotePx), nameof(BigPx), nameof(EmblemPx), nameof(ChampPx), nameof(PanelPadding), nameof(PanelRadius), nameof(PanelBorderBrush),
        nameof(PreviewFont), nameof(PreviewAlign), nameof(PanelBrush), nameof(PreviewTransform), nameof(PreviewShadow), nameof(ContentAlign), nameof(Summary),
    ];

    private void NotifyPreview()
    {
        foreach (var name in PreviewProperties) OnPropertyChanged(name);
    }

    private void Load()
    {
        _loading = true;
        Preset = Presets.FirstOrDefault(p => p.Value == _style.Preset) ?? Presets[1];
        Layout = Layouts.FirstOrDefault(p => p.Value == _style.Layout) ?? Layouts[0];
        Align = Aligns.FirstOrDefault(p => p.Value == _style.Align) ?? Aligns[0];
        Champion = Champions.FirstOrDefault(p => p.Value == _style.Champion) ?? Champions[0];
        Font = _style.Font;
        Size = _style.Size;
        Text = _style.Text;
        Muted = _style.Muted;
        Accent = _style.Accent;
        Win = _style.Win;
        Loss = _style.Loss;
        Background = _style.Background;
        BackgroundOpacity = _style.BackgroundOpacity;
        Radius = _style.Radius;
        Shadow = _style.Shadow;
        Border = _style.Border;
        Animate = _style.Animate;
        _loading = false;
    }

    /// <summary>Back to the overlay's original look.</summary>
    [RelayCommand]
    private void ResetLook()
    {
        var d = _defaults();
        _style.Preset = d.Preset; _style.Layout = d.Layout; _style.Align = d.Align; _style.Font = d.Font; _style.Size = d.Size;
        _style.Text = d.Text; _style.Muted = d.Muted; _style.Accent = d.Accent; _style.Win = d.Win; _style.Loss = d.Loss;
        _style.Background = d.Background; _style.BackgroundOpacity = d.BackgroundOpacity; _style.Radius = d.Radius;
        _style.Shadow = d.Shadow; _style.Border = d.Border; _style.Animate = d.Animate; _style.Champion = d.Champion;
        Load();
        foreach (var name in new[] { nameof(TextBrush), nameof(MutedBrush), nameof(AccentBrush), nameof(WinBrush), nameof(LossBrush), nameof(BackgroundBrush) }) OnPropertyChanged(name);
        NotifyPreview();
        _changed();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading) return;
        switch (e.PropertyName)
        {
            case nameof(Preset) when Preset is not null: _style.Preset = Preset.Value; break;
            case nameof(Layout) when Layout is not null: _style.Layout = Layout.Value; break;
            case nameof(Align) when Align is not null: _style.Align = Align.Value; break;
            case nameof(Champion) when Champion is not null: _style.Champion = Champion.Value; break;
            case nameof(Font): _style.Font = Font; break;
            case nameof(Size): _style.Size = (int)Math.Round(Size); OnPropertyChanged(nameof(SizeText)); break;
            case nameof(Text): _style.Text = Color(Text, _style.Text); OnPropertyChanged(nameof(TextBrush)); break;
            case nameof(Muted): _style.Muted = Color(Muted, _style.Muted); OnPropertyChanged(nameof(MutedBrush)); break;
            case nameof(Accent): _style.Accent = Color(Accent, _style.Accent); OnPropertyChanged(nameof(AccentBrush)); break;
            case nameof(Win): _style.Win = Color(Win, _style.Win); OnPropertyChanged(nameof(WinBrush)); break;
            case nameof(Loss): _style.Loss = Color(Loss, _style.Loss); OnPropertyChanged(nameof(LossBrush)); break;
            case nameof(Background): _style.Background = Color(Background, _style.Background); OnPropertyChanged(nameof(BackgroundBrush)); break;
            case nameof(BackgroundOpacity): _style.BackgroundOpacity = (int)Math.Round(BackgroundOpacity); OnPropertyChanged(nameof(OpacityText)); break;
            case nameof(Radius): _style.Radius = (int)Math.Round(Radius); OnPropertyChanged(nameof(RadiusText)); break;
            case nameof(Shadow): _style.Shadow = Shadow; break;
            case nameof(Border): _style.Border = Border; break;
            case nameof(Animate): _style.Animate = Animate; break;
            default: return;
        }
        _style.Normalize();
        NotifyPreview();
        _changed();
    }

    /// <summary>A typed color once it's a whole one ("#2a9", "#22AA99"); until then the last good one stays.</summary>
    private static string Color(string typed, string current) => OverlayColors.Normalize(typed, current);
}

/// <summary>A transition an overlay can come and go with, picked or not.</summary>
public sealed partial class OverlayTransitionChoice(string value, string label) : ObservableObject
{
    public string Value { get; } = value;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>When an overlay is on screen (always, or now and then) and the transitions it comes and goes with.</summary>
public sealed partial class OverlayTimingViewModel : ObservableObject
{
    private readonly OverlayTiming _timing;
    private readonly Action _changed;
    private readonly Action _showNow;
    private readonly bool _loading;

    public OverlayTimingViewModel(OverlayTiming timing, Action changed, Action showNow)
    {
        _timing = timing;
        _changed = changed;
        _showNow = showNow;
        _loading = true;
        Modes = [new(false, L.T("Always")), new(true, L.T("Now and then"))];
        _mode = Modes[timing.Periodic ? 1 : 0];
        _showSeconds = timing.ShowSeconds;
        _everyMinutes = timing.EveryMinutes;
        _showOnChange = timing.ShowOnChange;
        _transitionMs = timing.TransitionMs;
        Transitions =
        [
            new(OverlayTransitions.Fade, L.T("Fade")),
            new(OverlayTransitions.SlideLeft, L.T("Slide from the left")),
            new(OverlayTransitions.SlideRight, L.T("Slide from the right")),
            new(OverlayTransitions.SlideUp, L.T("Slide up")),
            new(OverlayTransitions.SlideDown, L.T("Slide down")),
            new(OverlayTransitions.Zoom, L.T("Zoom")),
            new(OverlayTransitions.Pop, L.T("Pop")),
            new(OverlayTransitions.Flip, L.T("Flip")),
            new(OverlayTransitions.Blur, L.T("Blur")),
            new(OverlayTransitions.Wipe, L.T("Wipe")),
        ];
        foreach (var t in Transitions)
        {
            t.IsSelected = timing.Transitions.Contains(t.Value);
            t.PropertyChanged += (_, _) => SaveTransitions();
        }
        _loading = false;
    }

    public IReadOnlyList<Choice<bool>> Modes { get; }
    public IReadOnlyList<OverlayTransitionChoice> Transitions { get; }

    [ObservableProperty] private Choice<bool> _mode;
    [ObservableProperty] private double _showSeconds;
    [ObservableProperty] private double _everyMinutes;
    [ObservableProperty] private bool _showOnChange;
    [ObservableProperty] private double _transitionMs;

    public bool IsPeriodic => Mode.Value;

    /// <summary>The section's one-line summary: "Always on screen · Fade" or "20 s every 5 min · 3 transitions".</summary>
    public string Summary
    {
        get
        {
            var when = IsPeriodic ? L.F("{0} s every {1} min", (int)ShowSeconds, (int)EveryMinutes) : L.T("Always on screen");
            var picked = Transitions.Where(t => t.IsSelected).ToList();
            var how = picked.Count switch
            {
                0 => L.T("Fade"),
                1 => picked[0].Label,
                var n => L.P("{0} transition", "{0} transitions", n),
            };
            return when + " · " + how;
        }
    }
    public string ShowSecondsText => L.F("{0} s", (int)ShowSeconds);
    public string EveryMinutesText => L.F("{0} min", (int)EveryMinutes);
    public string TransitionText => L.F("{0} s", (TransitionMs / 1000).ToString("0.0", L.Culture));

    /// <summary>None picked: the page fades (and says so here).</summary>
    public bool NoTransitionPicked => Transitions.All(t => !t.IsSelected);

    /// <summary>More than one picked: one of them at random each time.</summary>
    public bool SeveralTransitions => Transitions.Count(t => t.IsSelected) > 1;

    /// <summary>Brings the overlay up on the stream now (or plays its entrance again when it's always shown).</summary>
    [RelayCommand]
    private void ShowNow() => _showNow();

    private void SaveTransitions()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(NoTransitionPicked));
        OnPropertyChanged(nameof(SeveralTransitions));
        if (_loading) return;
        _timing.Transitions = Transitions.Where(t => t.IsSelected).Select(t => t.Value).ToList();
        if (_timing.Transitions.Count == 0) _timing.Transitions = [OverlayTransitions.Fade];
        _changed();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading) return;
        switch (e.PropertyName)
        {
            case nameof(Mode) when Mode is not null: _timing.Periodic = Mode.Value; OnPropertyChanged(nameof(IsPeriodic)); break;
            case nameof(ShowSeconds): _timing.ShowSeconds = (int)Math.Round(ShowSeconds); OnPropertyChanged(nameof(ShowSecondsText)); break;
            case nameof(EveryMinutes): _timing.EveryMinutes = (int)Math.Round(EveryMinutes); OnPropertyChanged(nameof(EveryMinutesText)); break;
            case nameof(ShowOnChange): _timing.ShowOnChange = ShowOnChange; break;
            case nameof(TransitionMs): _timing.TransitionMs = (int)Math.Round(TransitionMs); OnPropertyChanged(nameof(TransitionText)); break;
            default: return;
        }
        _timing.Normalize();
        OnPropertyChanged(nameof(Summary));
        _changed();
    }
}

/// <summary>A badge stat in the preview, colored as the page colors it.</summary>
public sealed record OverlayPreviewStat(string Label, string Value, IBrush Brush);

/// <summary>The rank badge's figures for the preview, with the emblem as an image.</summary>
public sealed record BadgePreview(BadgeOverlayData Data, Avalonia.Media.Imaging.Bitmap? Emblem, IReadOnlyList<OverlayPreviewStat> Stats)
{
    public bool HasEmblem => Emblem is not null;
    public bool HasName => Data.Name is not null;
    public bool HasRank => Data.Rank is not null;
    public bool HasStats => Stats.Count > 0;
    public bool HasChampions => Data.Champions.Count > 0;
    public bool HasNote => Data.Note is not null;
}
