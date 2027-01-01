using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Champ select: enter the bans and picks as they happen (in draft order) and see which of your champions for your
/// role is the best pick so far, blind or into your lane opponent, plus bans for your pool and the teams' damage mix.
/// On Windows it can follow the League client's champ select instead (<see cref="TrackClient"/>): picks, bans, your
/// team's roles and hovers fill in by themselves, and clicking a teammate shows picks for their role from every champion.
/// </summary>
public sealed partial class DraftViewModel : ObservableObject, IPage, IDropTarget, IPlayerStatsPage
{
    public const string BlueHex = "#4A9DF0";
    private const string SideKey = "draft.side";
    private const string SeatKey = "draft.seat";
    private const string GroupKey = "draft.group";

    private readonly IShell _shell;
    private IReadOnlyList<RosterGroup> _groups = [];
    private IReadOnlyList<Matchup> _matchups = [];
    private MetaIndex? _meta;
    private bool _loading;

    /// <summary>Suggestions from every champion (a teammate, or no roster group for your role): how many.</summary>
    public const int EveryoneCount = 8;

    private Dictionary<int, ChampionInfo>? _byKey;
    /// <summary>Your role as the League client assigned it (while following it).</summary>
    private Position? _clientRole;
    /// <summary>Setting the side, seat and group from the client: recompute once at the end.</summary>
    private bool _applying;

    public DraftViewModel(IShell shell)
    {
        _shell = shell;
        Picker = new ChampionBrowserViewModel(shell.Game);
        _side = shell.Preferences.Get(SideKey, DraftSide.Blue);
        _seat = Math.Clamp(shell.Preferences.Get(SeatKey, 0), 0, 4);
        foreach (var side in new[] { DraftSide.Blue, DraftSide.Red })
            for (var i = 0; i < 5; i++)
                (side == DraftSide.Blue ? BlueBans : RedBans).Add(new DraftSlotViewModel(this, side, isBan: true, i, shell.Game.Version));
        foreach (var side in new[] { DraftSide.Blue, DraftSide.Red })
            for (var i = 0; i < 5; i++)
                (side == DraftSide.Blue ? BluePicks : RedPicks).Add(new DraftSlotViewModel(this, side, isBan: false, i, shell.Game.Version));
        UpdateSeats();
        _currentSlot = Sequence().First();
        _currentSlot.IsCurrent = true;
    }

    public string Title => L.T("Draft");
    public ChampionBrowserViewModel Picker { get; }
    public ObservableCollection<DraftSlotViewModel> BlueBans { get; } = [];
    public ObservableCollection<DraftSlotViewModel> RedBans { get; } = [];
    public ObservableCollection<DraftSlotViewModel> BluePicks { get; } = [];
    public ObservableCollection<DraftSlotViewModel> RedPicks { get; } = [];
    public ObservableCollection<ScopeOption> Groups { get; } = [];
    public ObservableCollection<DraftOptionViewModel> Options { get; } = [];
    public ObservableCollection<DraftOptionViewModel> Outside { get; } = [];
    public ObservableCollection<BanSuggestionViewModel> Bans { get; } = [];
    public IReadOnlyList<int> Seats { get; } = [1, 2, 3, 4, 5];

    public IEnumerable<DraftSlotViewModel> Slots => BlueBans.Concat(RedBans).Concat(BluePicks).Concat(RedPicks);
    private IEnumerable<DraftSlotViewModel> Picks(DraftSide side) => side == DraftSide.Blue ? BluePicks : RedPicks;

    /// <summary>Bans (blue's then red's), then the picks in draft order: where "next" comes from.</summary>
    private IEnumerable<DraftSlotViewModel> Sequence() =>
        BlueBans.Concat(RedBans).Concat(DraftOrder.Picks.Select(p => Picks(p.Side).ElementAt(p.Index)));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBlue), nameof(IsRed), nameof(YourTeamText))]
    private DraftSide _side;

    /// <summary>Your pick in your team's order (0–4).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SeatNumber))]
    private int _seat;

    [ObservableProperty]
    private ScopeOption? _selectedGroup;

    /// <summary>The slot the next champion you click goes into (null when the draft is complete).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBanPhase), nameof(IsYourTurn), nameof(IsComplete), nameof(StatusText), nameof(CanSkipBans))]
    private DraftSlotViewModel? _currentSlot;

    [ObservableProperty]
    private bool _hasMeta;

    [ObservableProperty]
    private string _laneText = "";

    // ── Your counter plan for the lane opponent ────────────────────────────────────────────────────

    private List<CounterAnswer> _plan = [];
    private (Position Role, string EnemyId)? _planFor;

    /// <summary>Your answers to your lane opponent, first choice first (empty: no plan, or no opponent yet).</summary>
    public ObservableCollection<DraftPlanViewModel> Plan { get; } = [];
    public bool HasPlan => Plan.Count > 0;

    /// <summary>"YOUR PLAN INTO DARIUS", or "" when there's no lane opponent.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlanArea), nameof(ShowNoPlan))]
    private string _planHeader = "";

    public bool ShowPlanArea => PlanHeader.Length > 0;
    public bool ShowNoPlan => ShowPlanArea && !HasPlan;

    [ObservableProperty]
    private string _noPlanText = "";

    /// <summary>Opens the Counter plan on the lane opponent.</summary>
    [RelayCommand]
    private void OpenPlan()
    {
        if (_planFor is { } p) _shell.OpenCounterPlan(p.Role, p.EnemyId);
    }

    /// <summary>"Plan #1" on a suggested pick that's in your plan for the lane opponent.</summary>
    private string PlanLabel(string championId) =>
        Plan.FirstOrDefault(p => p.ChampionId.Equals(championId, StringComparison.OrdinalIgnoreCase)) is { } p ? L.F("Plan #{0}", p.Place) : "";

    private void SetPlan(Position? role, ChampionInfo? lane, IReadOnlyCollection<string> banned, IReadOnlyCollection<string> taken)
    {
        Plan.Clear();
        _planFor = role is { } r && lane is not null ? (r, lane.Id) : null;
        if (_planFor is { } target)
        {
            var game = _shell.Game;
            var place = 0;
            foreach (var a in _plan.Where(a => a.Role == target.Role && a.EnemyId.Equals(target.EnemyId, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.SortOrder).ThenBy(a => a.Id))
                if (game.Champion(a.ChampionId) is { } c)
                    Plan.Add(new DraftPlanViewModel(c, AssetUrls.ChampionSquare(game.Version, c.ImageFile), ++place, a.Note,
                        _meta?.Versus(c.Id, target.Role, target.EnemyId),
                        banned.Contains(c.Id) ? L.T("Banned") : taken.Contains(c.Id) ? L.T("Taken") : ""));
        }
        PlanHeader = lane is null ? "" : L.F("YOUR PLAN INTO {0}", lane.Name.ToUpperDisplay());
        NoPlanText = lane is null ? "" : L.F("No plan into {0} for {1} yet.", lane.Name, role?.DisplayName());
        OnPropertyChanged(nameof(HasPlan));
        OnPropertyChanged(nameof(ShowNoPlan));
    }

    [ObservableProperty]
    private string _allyMixText = "";

    [ObservableProperty]
    private string _enemyMixText = "";

    [ObservableProperty]
    private string _mixWarning = "";

    [ObservableProperty]
    private string _yourPickText = "";

    /// <summary>Following the League client's champ select: the board fills in by itself and can't be edited.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(ShowSuggestions), nameof(OptionTip), nameof(Role), nameof(RoleName), nameof(RoleIconUrl), nameof(CanSkipBans), nameof(StatusText))]
    private bool _isTracking;

    /// <summary>The banner above the board: following the client, or the champ select has ended.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClientText))]
    private string _clientText = "";

    /// <summary>While following the client: the teammate whose picks are suggested (null: you).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFocused))]
    private DraftSlotViewModel? _focusedSlot;

    [ObservableProperty]
    private string _optionsHeader = "";

    [ObservableProperty]
    private string? _optionsRoleIconUrl;

    [ObservableProperty]
    private string _noOptionsText = "";

    /// <summary>The champ select ended or you stopped following it.</summary>
    public event EventHandler? ClientTrackingStopped;

    public bool HasClientText => ClientText.Length > 0;
    public bool CanEdit => !IsTracking;
    public bool IsFocused => FocusedSlot is not null;
    public bool ShowSuggestions => HasGroups || IsTracking;
    public string OptionTip => IsTracking ? L.T("Click to open its builds") : L.T("Click to lock it in as your pick");

    public bool IsBlue
    {
        get => Side == DraftSide.Blue;
        set { if (value) Side = DraftSide.Blue; }
    }

    public bool IsRed
    {
        get => Side == DraftSide.Red;
        set { if (value) Side = DraftSide.Red; }
    }

    /// <summary>Your pick in your team's order, 1–5 (for the picker).</summary>
    public int SeatNumber
    {
        get => Seat + 1;
        set => Seat = Math.Clamp(value - 1, 0, 4);
    }

    public string YourTeamText => Side == DraftSide.Blue ? L.T("You're on blue side") : L.T("You're on red side");
    public bool HasGroups => Groups.Count > 0;

    /// <summary>Your role: the client's while following it, else the chosen roster group's.</summary>
    public Position? Role => IsTracking && _clientRole is { } role ? role : SelectedGroup?.Role;
    public bool IsBanPhase => CurrentSlot?.IsBan == true;
    public bool IsYourTurn => CurrentSlot?.IsYou == true;

    /// <summary>Every slot is filled (or skipped): nothing to put a champion into.</summary>
    public bool IsComplete => CurrentSlot is null;
    public bool CanSkipBans => IsBanPhase && !IsTracking;
    public bool HasOptions => Options.Count > 0;
    public bool HasOutside => Outside.Count > 0;
    public bool HasBans => Bans.Count > 0;
    public bool ShowBans => IsBanPhase && HasBans && !IsFocused;
    public bool HasMixWarning => MixWarning.Length > 0;
    public bool HasYourPick => YourPickText.Length > 0;
    public string RoleName => Role?.DisplayName() ?? "";
    public string? RoleIconUrl => Role is { } r ? AssetUrls.PositionIcon(r) : null;

    public string StatusText => IsTracking ? TrackingStatus : CurrentSlot switch
    {
        null => L.T("Draft complete"),
        { IsBan: true } s => s.IsAlly
            ? L.F("Bans · {0} of 10 · {1} a champion for your team's ban {2}", Slots.Count(x => x.IsBan && x.HasChampion), Services.DeviceInfo.Click, s.Index + 1)
            : L.F("Bans · {0} of 10 · {1} a champion for the enemy's ban {2}", Slots.Count(x => x.IsBan && x.HasChampion), Services.DeviceInfo.Click, s.Index + 1),
        { IsYou: true } s => L.F("Your pick! ({0})", s.Label),
        { IsAlly: true } s => L.F("Next: your team's pick {0}", s.Label),
        var s => L.F("Next: enemy pick {0}", s.Label),
    };

    private string TrackingStatus => CurrentSlot switch
    {
        null => L.T("Picks are in"),
        { IsBan: true } => L.F("Bans · {0} of 10", Slots.Count(x => x.IsBan && x.HasChampion)),
        { IsYou: true } s => L.F("Your pick! ({0})", s.Label),
        { IsAlly: true } s => L.F("Next: your team's pick {0}", s.Label),
        var s => L.F("Next: enemy pick {0}", s.Label),
    };

    partial void OnSideChanged(DraftSide value)
    {
        if (_applying) return;
        _shell.Preferences.Set(SideKey, value);
        UpdateSeats();
        Recompute();
    }

    partial void OnSeatChanged(int value)
    {
        if (_applying) return;
        _shell.Preferences.Set(SeatKey, value);
        UpdateSeats();
        Recompute();
    }

    partial void OnIsTrackingChanged(bool value)
    {
        foreach (var s in Slots) s.IsSynced = value;
        UpdateSeats();
    }

    partial void OnFocusedSlotChanged(DraftSlotViewModel? oldValue, DraftSlotViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsFocused = false;
        if (newValue is not null) newValue.IsFocused = true;
        OnPropertyChanged(nameof(ShowBans));
    }

    partial void OnSelectedGroupChanged(ScopeOption? value)
    {
        if (value is not null && !_loading) _shell.Preferences.Set(GroupKey, value.GroupId);
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(RoleName));
        OnPropertyChanged(nameof(RoleIconUrl));
        if (_applying) return;
        UpdateSeats();
        Recompute();
    }

    partial void OnCurrentSlotChanged(DraftSlotViewModel? oldValue, DraftSlotViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsCurrent = false;
        if (newValue is not null) newValue.IsCurrent = true;
        OnPropertyChanged(nameof(ShowBans));
    }

    private void UpdateSeats()
    {
        foreach (var s in Slots)
        {
            s.IsAlly = s.Side == Side;
            s.IsYou = !s.IsBan && s.Side == Side && s.Index == Seat;
            s.YourRole = s.IsYou ? Role : null;
        }
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsYourTurn));
        OnPropertyChanged(nameof(StatusText));
    }

    public async Task OnNavigatedToAsync()
    {
        _groups = await _shell.Repository.GetGroupsAsync();
        _matchups = await _shell.Repository.GetMatchupsAsync();
        _plan = await _shell.Repository.GetCounterAnswersAsync();
        var previous = SelectedGroup?.GroupId ?? _shell.Preferences.Get<int?>(GroupKey, null);
        _loading = true;
        try
        {
            Groups.Clear();
            foreach (var g in _groups.Where(g => g.Role is not null))
                Groups.Add(new ScopeOption(g.Id, g.Name, g.Color ?? Palette.RoleHex(g.Role), g.Role));
            SelectedGroup = Groups.FirstOrDefault(s => s.GroupId == previous) ?? Groups.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }
        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(ShowSuggestions));
        Recompute();
        await LoadMetaAsync();
    }

    internal async Task LoadMetaAsync()
    {
        var meta = await _shell.GetMetaIndexAsync();
        if (ReferenceEquals(meta, _meta)) return;
        _meta = meta;
        HasMeta = meta is not null;
        Recompute();
    }

    // ── Entering the draft ──────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void AddChampion(ChampionTileViewModel tile) => Place(tile.Champion, null);

    /// <summary>Enter in the search: the best match goes into the current slot.</summary>
    [RelayCommand]
    private void AddFirst()
    {
        if (Picker.FirstTile is not { } tile) return;
        Place(tile.Champion, null);
        Picker.Search = "";
    }

    /// <summary>Puts a champion into a slot (the current one when null) and moves on to the next empty slot.</summary>
    internal void Place(ChampionInfo champion, DraftSlotViewModel? slot)
    {
        if (IsTracking)
        {
            _shell.ShowToast(L.T("This draft follows the League client. Stop following it to change it by hand."), ToastKind.Warning);
            return;
        }
        slot ??= CurrentSlot;
        if (slot is null)
        {
            _shell.ShowToast(L.T("The draft is complete. Clear a slot to change it, or start a new draft."), ToastKind.Warning);
            return;
        }
        var existing = Slots.FirstOrDefault(s => s != slot && string.Equals(s.Champion?.Id, champion.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            _shell.ShowToast(L.F("{0} is already in this draft ({1}).", champion.Name, existing.Describe()), ToastKind.Warning);
            return;
        }
        slot.Champion = champion;
        slot.ManualRole = null;
        if (slot == CurrentSlot) CurrentSlot = NextEmpty(slot);
        Recompute();
        Placed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A slot was tapped or clicked to fill it (phones open the champion picker).</summary>
    public event EventHandler? SlotChosen;

    /// <summary>A champion went into a slot.</summary>
    public event EventHandler? Placed;

    /// <summary>The first empty slot after <paramref name="from"/> in draft order, else the first empty one.</summary>
    private DraftSlotViewModel? NextEmpty(DraftSlotViewModel? from)
    {
        var order = Sequence().ToList();
        var start = from is null ? 0 : order.IndexOf(from) + 1;
        return order.Skip(start).FirstOrDefault(s => !s.HasChampion) ?? order.FirstOrDefault(s => !s.HasChampion);
    }

    internal void Select(DraftSlotViewModel slot)
    {
        if (IsTracking)
        {
            // Following the client: a teammate's slot shows picks for them; yours (or theirs again) goes back to you.
            if (!slot.IsBan && slot.IsAlly)
            {
                FocusedSlot = slot.IsYou || slot == FocusedSlot ? null : slot;
                Recompute();
            }
            return;
        }
        CurrentSlot = slot;
        SlotChosen?.Invoke(this, EventArgs.Empty);
    }

    internal void Cleared(DraftSlotViewModel slot)
    {
        slot.ManualRole = null;
        CurrentSlot = slot;
        Recompute();
    }

    /// <summary>Picks start: the next champion goes into B1 (or the first empty pick).</summary>
    [RelayCommand]
    private void SkipBans() => CurrentSlot = DraftOrder.Picks.Select(p => Picks(p.Side).ElementAt(p.Index)).FirstOrDefault(s => !s.HasChampion);

    [RelayCommand]
    private void NewDraft()
    {
        if (IsTracking) ClientEnded(stopped: true);
        ClientText = "";
        foreach (var s in Slots)
        {
            s.Champion = null;
            s.Hover = null;
            s.ClientRole = null;
            s.ManualRole = null;
        }
        CurrentSlot = Sequence().First();
        Recompute();
    }

    /// <summary>Puts a suggestion into your pick slot.</summary>
    [RelayCommand]
    private void LockIn(DraftOptionViewModel option)
    {
        if (IsTracking)
        {
            OpenOption(option);
            return;
        }
        var you = Slots.First(s => s.IsYou);
        if (you.Champion?.Id == option.Champion.Id) return;
        var wasCurrent = CurrentSlot == you;
        you.Champion = option.Champion;
        if (wasCurrent) CurrentSlot = NextEmpty(you);
        Recompute();
    }

    [RelayCommand]
    private void OpenOption(DraftOptionViewModel option) => _shell.OpenChampion(option.Champion.Id, ChampionTab.Builds);

    [RelayCommand]
    private void OpenBan(BanSuggestionViewModel ban) => Place(ban.Champion, null);

    [RelayCommand]
    private Task GoToRosters() => _shell.NavigateAsync(Section.Rosters);

    public bool CanAccept(IDragPayload payload) => payload is ChampionDragData;

    public string? Describe(IDragPayload payload, bool copy) => payload is ChampionDragData d ? L.F("Add {0} to the draft", d.Champion.Name) : null;

    public void Drop(IDragPayload payload, object? relativeTo, bool after, bool copy)
    {
        if (payload is ChampionDragData d) Place(d.Champion, relativeTo as DraftSlotViewModel);
    }

    // ── Suggestions ─────────────────────────────────────────────────────────────────────────────────

    public void OnPlayerStatsChanged() => Recompute();

    internal void Recompute()
    {
        if (_applying) return;
        var game = _shell.Game;
        foreach (var t in Picker.All) t.IsSelected = Slots.Any(s => s.Champion?.Id == t.Id);

        // Enemy roles: yours where you set them, otherwise the most likely assignment.
        var enemySlots = Picks(Side.Other()).Where(s => s.HasChampion).ToList();
        var roles = DraftAdvisor.GuessRoles(enemySlots.Select(s => s.Champion!.Id).ToList(), enemySlots.Select(s => s.ManualRole).ToList(),
            (c, p) => DraftAdvisor.RoleLikelihood(_meta, c, game.Champion(c)?.Positions ?? [], p));
        for (var i = 0; i < enemySlots.Count; i++) enemySlots[i].Role = roles[i];
        foreach (var s in Slots.Where(s => s.IsBan || s.IsAlly || !s.HasChampion)) s.Role = null;

        // Whose picks are suggested: yours, or the teammate you clicked while following the client. Hovered champions count as picked.
        var you = Slots.First(s => s.IsYou);
        var subject = FocusedSlot ?? you;
        var allies = Picks(Side).Where(s => s != subject && s.Shown is not null).Select(s => s.Shown!).ToList();
        var team = subject.Champion is { } mine ? allies.Append(mine).ToList() : allies;
        var mix = DamageMix.Of(team);
        var enemyMix = DamageMix.Of(enemySlots.Select(s => s.Champion!));
        AllyMixText = team.Count == 0 ? "" : L.F("Your team: {0}", Mix(mix));
        EnemyMixText = enemyMix.Count == 0 ? "" : L.F("Enemy team: {0}", Mix(enemyMix));
        MixWarning = mix.Missing switch
        {
            DamageKind.Magic => L.F("Your team is all physical damage so far ({0} picks): a magic damage pick makes you harder to itemize against.", mix.Count),
            DamageKind.Physical => L.F("Your team is all magic damage so far ({0} picks): a physical damage pick makes you harder to itemize against.", mix.Count),
            _ => "",
        };
        // The kind of damage your pick could add (only before you've locked in).
        var wanted = subject.HasChampion ? null : mix.Missing;

        Options.Clear();
        Outside.Clear();
        Bans.Clear();
        SetPlan(null, null, [], []);
        var focus = FocusedSlot;
        YourPickText = focus is not null
            ? focus.Champion is { } theirs ? L.F("Their pick: {0}", theirs.Name) : ""
            : you.Champion is { } locked ? L.F("Your pick: {0}", locked.Name) : "";
        var subjectRole = focus is not null ? focus.ClientRole : Role;
        OptionsRoleIconUrl = subjectRole is { } shownRole ? AssetUrls.PositionIcon(shownRole) : null;
        if (subjectRole is not { } role)
        {
            OptionsHeader = "";
            NoOptionsText = focus is not null ? L.T("The League client didn't give this player a role, so there's nothing to suggest for them.") : "";
            LaneText = "";
            NotifyResults();
            return;
        }

        // Your roster group for the role; a teammate (or a role you have no group for) gets picks from every champion.
        var group = focus is null && SelectedGroup is { GroupId: { } groupId, Role: var groupRole } && groupRole == role ? _groups.FirstOrDefault(g => g.Id == groupId) : null;
        var everyone = group is null;
        OptionsHeader = focus is not null ? L.F("BEST PICKS FOR {0}", focus.Label)
            : everyone ? L.T("YOUR BEST PICKS FROM EVERY CHAMPION")
            : L.T("YOUR BEST PICKS");
        NoOptionsText = !everyone ? L.T("No champions to suggest: this group is empty, or all of its champions are banned or picked.")
            : _meta is null ? L.T("Picks from every champion need OP.GG's numbers, which haven't loaded.")
            : L.T("No champions to suggest for this role.");
        var pool = group?.Entries.Select(e => new ScopedEntry(e, role)).ToList() ?? [];
        var bans = Slots.Where(s => s.IsBan && s.HasChampion).Select(s => s.Champion!.Id).ToList();
        var state = new DraftState(role, bans, allies.Select(a => a.Id).ToList(),
            enemySlots.Select(s => new DraftEnemy(s.Champion!.Id, s.Role)).ToList());
        var advice = DraftAdvisor.Advise(state, pool, _matchups, _meta, everyone ? EveryoneCount : DraftAdvisor.OutsideCount);

        var lane = state.LaneOpponent is { } laneId ? game.Champion(laneId) : null;
        // Your plan (not a teammate's): before the options are built, so theirs can say "Plan #1".
        var picked = Slots.Where(s => !s.IsBan && s.HasChampion && s != subject).Select(s => s.Champion!.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        SetPlan(focus is null ? role : null, focus is null ? lane : null, bans.ToHashSet(StringComparer.OrdinalIgnoreCase), picked);
        var laneSlot = enemySlots.FirstOrDefault(s => s.Role == role);
        LaneText = lane is not null
            ? L.F("Lane opponent: {0}", lane.Name) + (laneSlot?.ManualRole is null ? L.T(" (guessed from the enemy picks; set the roles on the enemy picks if that's wrong)") : "") + "."
            : focus is not null
                ? _meta is null
                    ? L.F("Their {0} opponent isn't picked yet, and without OP.GG's numbers there's nothing to rank champions by.", role.DisplayName())
                    : L.F("Blind pick: their {0} opponent isn't picked yet, so champions are ranked against the {1} champions who could still play {2}, weighted by how often OP.GG sees them picked.", role.DisplayName(), advice.LikelyOpponents.Count, role.DisplayName())
            : _meta is null
                ? L.F("Your {0} opponent isn't picked yet. Without OP.GG's numbers, only your matchup notes rank your champions.", role.DisplayName())
                : L.F("Blind pick: your {0} opponent isn't picked yet, so your champions are ranked against the {1} champions who could still play {2}, weighted by how often OP.GG sees them picked.", role.DisplayName(), advice.LikelyOpponents.Count, role.DisplayName());

        if (everyone)
        {
            foreach (var o in advice.Outside)
                if (game.Champion(o.ChampionId) is { } c)
                    Options.Add(new DraftOptionViewModel(game, c, o, advice.Blind, lane, wanted, subject.Champion?.Id, null, showPool: false) { PlanText = PlanLabel(c.Id) });
            NotifyResults();
            return;
        }

        var groupsById = _groups.ToDictionary(g => g.Id);
        var best = advice.Pool.FirstOrDefault();
        foreach (var o in advice.Pool)
            if (game.Champion(o.ChampionId) is { } c)
                Options.Add(new DraftOptionViewModel(game, c, o, advice.Blind, lane, wanted, you.Champion?.Id, null)
                    { YourText = PlayerStatsFormat.DraftLine(_shell.PlayerStats, c.Id, role, lane), PlanText = PlanLabel(c.Id) });
        foreach (var o in advice.Outside)
            if (game.Champion(o.ChampionId) is { } c)
                Outside.Add(new DraftOptionViewModel(game, c, o, advice.Blind, lane, wanted, you.Champion?.Id,
                    best is null ? null : (best, game.Champion(best.ChampionId)?.Name ?? best.ChampionId))
                    { YourText = PlayerStatsFormat.DraftLine(_shell.PlayerStats, c.Id, role, lane), PlanText = PlanLabel(c.Id) });

        var taken = Slots.Where(s => s.HasChampion).Select(s => s.Champion!.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var s in BanSuggester.Suggest(_matchups, pool, count: 40, meta: _meta).Where(s => !taken.Contains(s.OpponentId)).Take(5))
            if (game.Champion(s.OpponentId) is { } champ)
                Bans.Add(new BanSuggestionViewModel(game, champ, s, groupsById, alreadyPicked: false));
        NotifyResults();
    }

    // ── Following the League client (Windows) ───────────────────────────────────────────────────────

    /// <summary>Starts following a champ select in the League client: the board is replaced by it.</summary>
    public void TrackClient(ChampSelectState state)
    {
        IsTracking = true;
        FocusedSlot = null;
        ClientText = L.T("Following the champ select in the League client. Click a teammate to see picks for them.");
        ApplyClient(state);
    }

    /// <summary>Shows the client's champ select as it is now.</summary>
    public void ApplyClient(ChampSelectState state)
    {
        var game = _shell.Game;
        _byKey ??= game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        ChampionInfo? Champion(int key) => key != 0 && _byKey.TryGetValue(key, out var c) ? c : null;
        _applying = true;
        try
        {
            Side = state.Side;
            if (state.You is { } you) Seat = you.Slot;
            _clientRole = state.You?.Role;
            // Your role picks the roster group (without changing the one saved for drafts entered by hand).
            if (_clientRole is { } role && SelectedGroup?.Role != role && Groups.FirstOrDefault(g => g.Role == role) is { } group)
            {
                _loading = true;
                try
                {
                    SelectedGroup = group;
                }
                finally
                {
                    _loading = false;
                }
            }
            var (allyBans, enemyBans) = Side == DraftSide.Blue ? (BlueBans, RedBans) : (RedBans, BlueBans);
            for (var i = 0; i < 5; i++)
            {
                allyBans[i].Champion = Champion(state.AllyBans.ElementAtOrDefault(i));
                enemyBans[i].Champion = Champion(state.EnemyBans.ElementAtOrDefault(i));
            }
            foreach (var slot in Picks(Side))
            {
                var ally = state.Allies.FirstOrDefault(a => a.Slot == slot.Index);
                slot.Champion = Champion(ally?.ChampionKey ?? 0);
                slot.Hover = slot.Champion is null ? Champion(ally?.HoverKey ?? 0) : null;
                slot.ClientRole = ally?.Role;
            }
            foreach (var slot in Picks(Side.Other()))
            {
                var champion = Champion(state.EnemyPicks.ElementAtOrDefault(slot.Index));
                if (!string.Equals(champion?.Id, slot.Champion?.Id, StringComparison.OrdinalIgnoreCase))
                {
                    slot.Champion = champion;
                    slot.ManualRole = null; // a role you set was for the champion that was there
                }
                slot.Hover = null;
                slot.ClientRole = null;
            }
            CurrentSlot = state.Turn switch
            {
                { Kind: ChampSelectTurnKind.Ban } t => (t.Side == DraftSide.Blue ? BlueBans : RedBans)[Math.Clamp(t.Index, 0, 4)],
                { Kind: ChampSelectTurnKind.Pick } t => Picks(t.Side).ElementAt(Math.Clamp(t.Index, 0, 4)),
                _ => null,
            };
            if (FocusedSlot is { } focused && (focused.Side != Side || focused.Index == Seat)) FocusedSlot = null;
        }
        finally
        {
            _applying = false;
        }
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(RoleName));
        OnPropertyChanged(nameof(RoleIconUrl));
        UpdateSeats();
        Recompute();
    }

    /// <summary>The champ select ended (the draft stays on the board), or following it was stopped.</summary>
    public void ClientEnded(bool stopped)
    {
        if (!IsTracking) return;
        foreach (var s in Slots) s.Hover = null;
        _clientRole = null;
        FocusedSlot = null;
        IsTracking = false;
        ClientText = stopped ? "" : L.T("The champ select ended. Its draft stays here until you start a new one.");
        ClientTrackingStopped?.Invoke(this, EventArgs.Empty);
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(RoleName));
        OnPropertyChanged(nameof(RoleIconUrl));
        UpdateSeats();
        Recompute();
    }

    [RelayCommand]
    private void StopTracking() => ClientEnded(stopped: true);

    [RelayCommand]
    private void FocusYou()
    {
        FocusedSlot = null;
        Recompute();
    }

    private void NotifyResults()
    {
        OnPropertyChanged(nameof(HasOptions));
        OnPropertyChanged(nameof(HasOutside));
        OnPropertyChanged(nameof(HasBans));
        OnPropertyChanged(nameof(ShowBans));
        OnPropertyChanged(nameof(HasMixWarning));
        OnPropertyChanged(nameof(HasYourPick));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsFocused));
    }

    private static string Mix(DamageMix mix) => L.F("{0} physical · {1} magic", mix.Physical, mix.Magic);
}

/// <summary>A ban or pick slot on the draft board.</summary>
public sealed partial class DraftSlotViewModel(DraftViewModel owner, DraftSide side, bool isBan, int index, string version) : ObservableObject
{
    public DraftSide Side { get; } = side;
    public bool IsBan { get; } = isBan;
    public int Index { get; } = index;

    /// <summary>"B1", "R3"… (the pick's place in the draft is in the tooltip).</summary>
    public string Label => IsBan ? "" : (Side == DraftSide.Blue ? "B" : "R") + (Index + 1);
    public int Number => IsBan ? 0 : DraftOrder.Number(Side, Index);
    public string Tooltip => IsBan
        ? (IsAlly ? L.F("Your team's ban {0}", Index + 1) : L.F("Enemy ban {0}", Index + 1)) + (Champion is { } b ? $": {b.Name}" : "") + (IsSynced ? "" : L.T(" · click to select, then click a champion"))
        : (IsYou ? L.F("Your pick {0}, pick {1} of 10", Label, Number) : IsAlly ? L.F("Your team's pick {0}, pick {1} of 10", Label, Number) : L.F("Enemy pick {0}, pick {1} of 10", Label, Number))
          + (Champion is { } c ? L.F(": {0}", c.Name) : Hover is { } h ? L.F(": hovering {0}", h.Name) : "")
          + (IsSynced && IsAlly && !IsYou ? L.T(" · click to see picks for this player") : "");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconUrl), nameof(Name), nameof(HasChampion), nameof(Tooltip), nameof(ShowRole), nameof(HasIcon), nameof(IsHovering), nameof(CanClear))]
    private ChampionInfo? _champion;

    /// <summary>A teammate's champion before they lock in (following the client), shown faded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconUrl), nameof(Name), nameof(Tooltip), nameof(HasIcon), nameof(IsHovering))]
    private ChampionInfo? _hover;

    /// <summary>A teammate's role from the League client.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClientRoleIconUrl), nameof(ClientRoleText), nameof(ShowClientRole))]
    private Position? _clientRole;

    /// <summary>The board follows the League client: slots can't be cleared, and teammates can be clicked for their picks.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClear), nameof(Tooltip), nameof(ShowClientRole))]
    private bool _isSynced;

    /// <summary>The teammate whose picks are shown.</summary>
    [ObservableProperty]
    private bool _isFocused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Accent), nameof(Tooltip), nameof(ShowRole), nameof(ShowClientRole))]
    private bool _isAlly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tooltip), nameof(Name), nameof(ShowClientRole))]
    private bool _isYou;

    [ObservableProperty]
    private bool _isCurrent;

    /// <summary>Your role, on your own slot.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YourRoleIconUrl), nameof(HasYourRole))]
    private Position? _yourRole;

    /// <summary>An enemy pick's role: yours if you set it (<see cref="ManualRole"/>), else the guess.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RoleIconUrl), nameof(RoleText), nameof(ShowRole))]
    private Position? _role;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RoleText))]
    private Position? _manualRole;

    public string? IconUrl => Shown is { } c ? AssetUrls.ChampionSquare(version, c.ImageFile) : null;
    public string Name => Champion?.Name ?? Hover?.Name ?? (IsYou ? L.T("You") : "");
    public bool HasChampion => Champion is not null;

    /// <summary>The champion shown: locked in, else hovered.</summary>
    public ChampionInfo? Shown => Champion ?? Hover;
    public bool HasIcon => Shown is not null;
    public bool IsHovering => Champion is null && Hover is not null;
    public bool CanClear => HasChampion && !IsSynced;
    public bool ShowClientRole => IsSynced && IsAlly && !IsYou && ClientRole is not null;
    public string? ClientRoleIconUrl => ClientRole is { } r ? AssetUrls.PositionIcon(r) : null;
    public string ClientRoleText => ClientRole?.DisplayName() ?? "";
    public IBrush Accent => Palette.Hex(Side == DraftSide.Blue ? DraftViewModel.BlueHex : Palette.Bad);
    public bool ShowRole => !IsBan && !IsAlly && HasChampion;
    public string? RoleIconUrl => Role is { } r ? AssetUrls.PositionIcon(r) : null;
    public string RoleText => Role is not { } r ? L.T("Role unknown · click to set") : ManualRole is null ? L.F("{0} (guess) · click to set", r.DisplayName()) : L.F("{0} · click to change", r.DisplayName());
    public string? YourRoleIconUrl => YourRole is { } r ? AssetUrls.PositionIcon(r) : null;
    public bool HasYourRole => YourRole is not null;
    public IReadOnlyList<DraftRoleChoice> RoleChoices { get; } = PositionInfo.All.Select(p => new DraftRoleChoice(p, AssetUrls.PositionIcon(p), p.DisplayName())).ToList();

    public string Describe() => IsBan ? (IsAlly ? L.T("your team's ban") : L.T("an enemy ban")) : IsYou ? L.T("your pick") : IsAlly ? L.F("your team's pick {0}", Label) : L.F("enemy pick {0}", Label);

    [RelayCommand]
    private void Select() => owner.Select(this);

    [RelayCommand]
    private void Clear()
    {
        if (IsSynced) return;
        Champion = null;
        owner.Cleared(this);
    }

    /// <summary>Sets the enemy pick's role (the others are guessed around it); the same role again goes back to guessing.</summary>
    [RelayCommand]
    private void SetRole(Position role)
    {
        ManualRole = ManualRole == role ? null : role;
        owner.Recompute();
    }
}

/// <summary>A suggested pick: your champion (or one outside your pool) with how it fares in this draft.</summary>
public sealed class DraftOptionViewModel
{
    /// <param name="showPool">False for picks from every champion: no "not in your pool" label.</param>
    public DraftOptionViewModel(GameDataSnapshot game, ChampionInfo champion, DraftOption option, bool blind, ChampionInfo? lane, DamageKind? wanted,
        string? yourPick, (DraftOption Option, string Name)? best, bool showPool = true)
    {
        Champion = champion;
        HasPriority = showPool || option.InPool;
        Option = option;
        IconUrl = AssetUrls.ChampionSquare(game.Version, champion.ImageFile);
        IsLockedIn = string.Equals(yourPick, champion.Id, StringComparison.OrdinalIgnoreCase);
        DamageText = wanted is { } w && DamageMix.Of(champion) == w ? (w == DamageKind.Magic ? L.T("Adds magic damage") : L.T("Adds physical damage")) : "";
        Reasons = option.Reasons
            .Select(r => game.Champion(r.EnemyId) is { } enemy ? new ReasonViewModel(r, enemy, AssetUrls.ChampionSquare(game.Version, enemy.ImageFile)) : null)
            .OfType<ReasonViewModel>()
            .OrderByDescending(r => r.Reason.Favorable).ToList();
        Threats = option.Threats.Take(3)
            .Select(t => game.Champion(t.ChampionId) is { } c ? new DraftThreatViewModel(t, c, AssetUrls.ChampionSquare(game.Version, c.ImageFile)) : null)
            .OfType<DraftThreatViewModel>().ToList();

        WinRateText = option.ExpectedWinRate is { } e ? MetaFormat.Percent(e) : "—";
        WinRateLabel = option.ExpectedWinRate is null ? L.T("no OP.GG numbers")
            : blind ? L.T("expected")
            : option.HeadToHead ? L.F("vs {0}", lane?.Name)
            : L.T("overall");
        WinRateTip = option.ExpectedWinRate is null
            ? L.T("OP.GG has no numbers for this champion in this role; only your notes rank it.")
            : blind
                ? L.F("Average win rate against the champions who could still be your lane opponent, weighted by how often each is picked (OP.GG Emerald+; {0} of them have head-to-head numbers, the rest count at its overall win rate).", MetaFormat.Percent(option.Coverage))
                : option.HeadToHead
                    ? L.F("OP.GG Emerald+ win rate against {0} in this lane.", lane?.Name)
                    : L.T("OP.GG has no numbers for this pair; this is its overall win rate in the role.");
        RiskText = !blind || option.ExpectedWinRate is null ? ""
            : option.Risk <= 0 ? L.T("No common counters left")
            : L.F("Countered by {0} of likely opponents", MetaFormat.Percent(option.Risk));
        if (best is { } b)
        {
            var gain = option.ExpectedWinRate is { } mine && b.Option.ExpectedWinRate is { } theirs ? mine - theirs : (double?)null;
            DeltaText = option.Verdict > b.Option.Verdict ? L.F("Good here, unlike {0}", b.Name)
                : gain is > 0 ? L.F("+{0} over {1}", (gain.Value * 100).ToString("0.0", L.Culture), b.Name)
                : L.F("Ranks above {0}", b.Name);
        }
    }

    public ChampionInfo Champion { get; }
    public DraftOption Option { get; }
    public string Name => Champion.Name;
    public string IconUrl { get; }
    public bool IsLockedIn { get; }
    public bool InPool => Option.InPool;
    public string PriorityLabel => Option.Entry?.Priority.Label().ToUpperDisplay() ?? L.T("NOT IN YOUR POOL");
    public bool HasPriority { get; }
    public IBrush PriorityBrush => Option.Entry is { } e ? Palette.Hex(Palette.PriorityHex(e.Priority)) : Palette.Hex(Palette.Muted);
    public int Proficiency => Option.Entry?.Proficiency ?? 0;
    public string WinRateText { get; }
    public string WinRateLabel { get; }
    public string WinRateTip { get; }
    public IBrush WinRateBrush => Option.ExpectedWinRate is { } e ? MetaFormat.Brush(e) : Palette.Hex(Palette.Muted);
    public string RiskText { get; }
    public bool HasRisk => RiskText.Length > 0;
    public IBrush RiskBrush => Palette.Hex(Option.Risk >= 0.15 ? Palette.Bad : Option.Risk > 0 ? "#E5C35C" : Palette.Good);
    public IReadOnlyList<DraftThreatViewModel> Threats { get; }
    public bool HasThreats => Threats.Count > 0;
    public IReadOnlyList<ReasonViewModel> Reasons { get; }
    public bool HasReasons => Reasons.Count > 0;
    public string DamageText { get; }
    public bool HasDamage => DamageText.Length > 0;
    public string DeltaText { get; } = "";
    public bool HasDelta => DeltaText.Length > 0;

    /// <summary>Your own games with it (Settings → Riot account): "You: 8W 4L in Middle · 3W 1L vs Zed".</summary>
    public string YourText { get; init; } = "";
    public bool HasYourText => YourText.Length > 0;
    /// <summary>"Plan #1" when it's one of your answers to the lane opponent.</summary>
    public string PlanText { get; init; } = "";
    public bool HasPlan => PlanText.Length > 0;
}

public sealed record DraftRoleChoice(Position Role, string IconUrl, string Name);

/// <summary>One of your answers to the lane opponent in Draft's plan strip.</summary>
/// <param name="Unavailable">"Banned" or "Taken", or "" when it can still be picked.</param>
public sealed class DraftPlanViewModel(ChampionInfo champion, string iconUrl, int place, string note, MetaVersus? versus, string unavailable)
{
    public string ChampionId => champion.Id;
    public string Name => champion.Name;
    public string IconUrl { get; } = iconUrl;
    public int Place { get; } = place;
    public string PlaceText => Place.ToString(L.Culture);
    public string Note { get; } = note;
    public bool HasNote => Note.Length > 0;
    public string WinRateText => versus is { } v ? MetaFormat.Percent(v.WinRate) : "";
    public bool HasWinRate => versus is not null;
    public IBrush WinRateBrush => versus is { } v ? MetaFormat.Brush(v.WinRate) : Palette.Hex(Palette.Muted);
    public string Unavailable { get; } = unavailable;
    public bool IsUnavailable => Unavailable.Length > 0;
    public double Opacity => IsUnavailable ? 0.5 : 1;
}

public sealed class DraftThreatViewModel(DraftThreat threat, ChampionInfo champion, string iconUrl)
{
    public string IconUrl { get; } = iconUrl;
    public string Text => champion.Name + (threat.WinRate is { } w ? " " + MetaFormat.Percent(w) : "");
    public string Tooltip => L.F("{0}: {1} of the likely lane opponents' picks", champion.Name, MetaFormat.Percent(threat.Share)) +
                             (threat.FromNote ? L.T(" · your note says you're weak against it") : "") +
                             (threat.WinRate is { } w ? L.F(" · OP.GG: {0} for you", MetaFormat.Percent(w)) : "");
}
