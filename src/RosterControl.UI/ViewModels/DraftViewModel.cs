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
/// </summary>
public sealed partial class DraftViewModel : ObservableObject, IPage, IDropTarget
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

    public string Title => "Draft";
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

    [ObservableProperty]
    private string _allyMixText = "";

    [ObservableProperty]
    private string _enemyMixText = "";

    [ObservableProperty]
    private string _mixWarning = "";

    [ObservableProperty]
    private string _yourPickText = "";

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

    public string YourTeamText => Side == DraftSide.Blue ? "You're on blue side" : "You're on red side";
    public bool HasGroups => Groups.Count > 0;
    public Position? Role => SelectedGroup?.Role;
    public bool IsBanPhase => CurrentSlot?.IsBan == true;
    public bool IsYourTurn => CurrentSlot?.IsYou == true;

    /// <summary>Every slot is filled (or skipped): nothing to put a champion into.</summary>
    public bool IsComplete => CurrentSlot is null;
    public bool CanSkipBans => IsBanPhase;
    public bool HasOptions => Options.Count > 0;
    public bool HasOutside => Outside.Count > 0;
    public bool HasBans => Bans.Count > 0;
    public bool ShowBans => IsBanPhase && HasBans;
    public bool HasMixWarning => MixWarning.Length > 0;
    public bool HasYourPick => YourPickText.Length > 0;
    public string RoleName => Role?.DisplayName() ?? "";
    public string? RoleIconUrl => Role is { } r ? AssetUrls.PositionIcon(r) : null;

    public string StatusText => CurrentSlot switch
    {
        null => "Draft complete",
        { IsBan: true } s => $"Bans · {Slots.Count(x => x.IsBan && x.HasChampion)} of 10 · {Services.DeviceInfo.Click} a champion for {(s.IsAlly ? "your team's" : "the enemy's")} ban {s.Index + 1}",
        { IsYou: true } s => $"Your pick! ({s.Label})",
        { IsAlly: true } s => $"Next: your team's pick {s.Label}",
        var s => $"Next: enemy pick {s.Label}",
    };

    partial void OnSideChanged(DraftSide value)
    {
        _shell.Preferences.Set(SideKey, value);
        UpdateSeats();
        Recompute();
    }

    partial void OnSeatChanged(int value)
    {
        _shell.Preferences.Set(SeatKey, value);
        UpdateSeats();
        Recompute();
    }

    partial void OnSelectedGroupChanged(ScopeOption? value)
    {
        if (value is not null && !_loading) _shell.Preferences.Set(GroupKey, value.GroupId);
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(RoleName));
        OnPropertyChanged(nameof(RoleIconUrl));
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
        OnPropertyChanged(nameof(IsYourTurn));
        OnPropertyChanged(nameof(StatusText));
    }

    public async Task OnNavigatedToAsync()
    {
        _groups = await _shell.Repository.GetGroupsAsync();
        _matchups = await _shell.Repository.GetMatchupsAsync();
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
        slot ??= CurrentSlot;
        if (slot is null)
        {
            _shell.ShowToast("The draft is complete. Clear a slot to change it, or start a new draft.", ToastKind.Warning);
            return;
        }
        var existing = Slots.FirstOrDefault(s => s != slot && string.Equals(s.Champion?.Id, champion.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            _shell.ShowToast($"{champion.Name} is already in this draft ({existing.Describe()}).", ToastKind.Warning);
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
        foreach (var s in Slots)
        {
            s.Champion = null;
            s.ManualRole = null;
        }
        CurrentSlot = Sequence().First();
        Recompute();
    }

    /// <summary>Puts a suggestion into your pick slot.</summary>
    [RelayCommand]
    private void LockIn(DraftOptionViewModel option)
    {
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

    public string? Describe(IDragPayload payload, bool copy) => payload is ChampionDragData d ? $"Add {d.Champion.Name} to the draft" : null;

    public void Drop(IDragPayload payload, object? relativeTo, bool after, bool copy)
    {
        if (payload is ChampionDragData d) Place(d.Champion, relativeTo as DraftSlotViewModel);
    }

    // ── Suggestions ─────────────────────────────────────────────────────────────────────────────────

    internal void Recompute()
    {
        var game = _shell.Game;
        foreach (var t in Picker.All) t.IsSelected = Slots.Any(s => s.Champion?.Id == t.Id);

        // Enemy roles: yours where you set them, otherwise the most likely assignment.
        var enemySlots = Picks(Side.Other()).Where(s => s.HasChampion).ToList();
        var roles = DraftAdvisor.GuessRoles(enemySlots.Select(s => s.Champion!.Id).ToList(), enemySlots.Select(s => s.ManualRole).ToList(),
            (c, p) => DraftAdvisor.RoleLikelihood(_meta, c, game.Champion(c)?.Positions ?? [], p));
        for (var i = 0; i < enemySlots.Count; i++) enemySlots[i].Role = roles[i];
        foreach (var s in Slots.Where(s => s.IsBan || s.IsAlly || !s.HasChampion)) s.Role = null;

        var you = Slots.First(s => s.IsYou);
        var allies = Picks(Side).Where(s => s.HasChampion && !s.IsYou).Select(s => s.Champion!).ToList();
        var team = you.Champion is { } mine ? allies.Append(mine).ToList() : allies;
        var mix = DamageMix.Of(team);
        var enemyMix = DamageMix.Of(enemySlots.Select(s => s.Champion!));
        AllyMixText = team.Count == 0 ? "" : $"Your team: {Mix(mix)}";
        EnemyMixText = enemyMix.Count == 0 ? "" : $"Enemy team: {Mix(enemyMix)}";
        MixWarning = mix.Missing switch
        {
            DamageKind.Magic => $"Your team is all physical damage so far ({mix.Count} picks): a magic damage pick makes you harder to itemize against.",
            DamageKind.Physical => $"Your team is all magic damage so far ({mix.Count} picks): a physical damage pick makes you harder to itemize against.",
            _ => "",
        };
        // The kind of damage your pick could add (only before you've locked in).
        var wanted = you.HasChampion ? null : mix.Missing;

        Options.Clear();
        Outside.Clear();
        Bans.Clear();
        YourPickText = you.Champion is { } locked ? $"Your pick: {locked.Name}" : "";
        if (Role is not { } role || SelectedGroup?.GroupId is not { } groupId)
        {
            LaneText = "";
            NotifyResults();
            return;
        }

        var group = _groups.FirstOrDefault(g => g.Id == groupId);
        var pool = group?.Entries.Select(e => new ScopedEntry(e, role)).ToList() ?? [];
        var bans = Slots.Where(s => s.IsBan && s.HasChampion).Select(s => s.Champion!.Id).ToList();
        var state = new DraftState(role, bans, allies.Select(a => a.Id).ToList(),
            enemySlots.Select(s => new DraftEnemy(s.Champion!.Id, s.Role)).ToList());
        var advice = DraftAdvisor.Advise(state, pool, _matchups, _meta);

        var lane = state.LaneOpponent is { } laneId ? game.Champion(laneId) : null;
        var laneSlot = enemySlots.FirstOrDefault(s => s.Role == role);
        LaneText = lane is not null
            ? $"Lane opponent: {lane.Name}" + (laneSlot?.ManualRole is null ? $" (guessed from the enemy picks; set the roles on the enemy picks if that's wrong)" : "") + "."
            : _meta is null
                ? $"Your {role.DisplayName()} opponent isn't picked yet. Without OP.GG's numbers, only your matchup notes rank your champions."
                : $"Blind pick: your {role.DisplayName()} opponent isn't picked yet, so your champions are ranked against the {advice.LikelyOpponents.Count} champions who could still play {role.DisplayName()}, weighted by how often OP.GG sees them picked.";

        var groupsById = _groups.ToDictionary(g => g.Id);
        var best = advice.Pool.FirstOrDefault();
        foreach (var o in advice.Pool)
            if (game.Champion(o.ChampionId) is { } c)
                Options.Add(new DraftOptionViewModel(game, c, o, advice.Blind, lane, wanted, you.Champion?.Id, null));
        foreach (var o in advice.Outside)
            if (game.Champion(o.ChampionId) is { } c)
                Outside.Add(new DraftOptionViewModel(game, c, o, advice.Blind, lane, wanted, you.Champion?.Id,
                    best is null ? null : (best, game.Champion(best.ChampionId)?.Name ?? best.ChampionId)));

        var taken = Slots.Where(s => s.HasChampion).Select(s => s.Champion!.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var s in BanSuggester.Suggest(_matchups, pool, count: 40, meta: _meta).Where(s => !taken.Contains(s.OpponentId)).Take(5))
            if (game.Champion(s.OpponentId) is { } champ)
                Bans.Add(new BanSuggestionViewModel(game, champ, s, groupsById, alreadyPicked: false));
        NotifyResults();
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
    }

    private static string Mix(DamageMix mix) => $"{mix.Physical} physical · {mix.Magic} magic";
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
        ? $"{(IsAlly ? "Your team's" : "Enemy")} ban {Index + 1}" + (Champion is { } b ? $": {b.Name}" : "") + " · click to select, then click a champion"
        : $"{(IsYou ? "Your pick" : IsAlly ? "Your team's pick" : "Enemy pick")} {Label}, pick {Number} of 10" + (Champion is { } c ? $": {c.Name}" : "");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconUrl), nameof(Name), nameof(HasChampion), nameof(Tooltip), nameof(ShowRole))]
    private ChampionInfo? _champion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Accent), nameof(Tooltip), nameof(ShowRole))]
    private bool _isAlly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tooltip), nameof(Name))]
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

    public string? IconUrl => Champion is { } c ? AssetUrls.ChampionSquare(version, c.ImageFile) : null;
    public string Name => Champion?.Name ?? (IsYou ? "You" : "");
    public bool HasChampion => Champion is not null;
    public IBrush Accent => Palette.Hex(Side == DraftSide.Blue ? DraftViewModel.BlueHex : Palette.Bad);
    public bool ShowRole => !IsBan && !IsAlly && HasChampion;
    public string? RoleIconUrl => Role is { } r ? AssetUrls.PositionIcon(r) : null;
    public string RoleText => Role is not { } r ? "Role unknown · click to set" : ManualRole is null ? $"{r.DisplayName()} (guess) · click to set" : $"{r.DisplayName()} · click to change";
    public string? YourRoleIconUrl => YourRole is { } r ? AssetUrls.PositionIcon(r) : null;
    public bool HasYourRole => YourRole is not null;
    public IReadOnlyList<DraftRoleChoice> RoleChoices { get; } = PositionInfo.All.Select(p => new DraftRoleChoice(p, AssetUrls.PositionIcon(p), p.DisplayName())).ToList();

    public string Describe() => IsBan ? (IsAlly ? "your team's ban" : "an enemy ban") : IsYou ? "your pick" : (IsAlly ? "your team's pick " : "enemy pick ") + Label;

    [RelayCommand]
    private void Select() => owner.Select(this);

    [RelayCommand]
    private void Clear()
    {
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
    public DraftOptionViewModel(GameDataSnapshot game, ChampionInfo champion, DraftOption option, bool blind, ChampionInfo? lane, DamageKind? wanted,
        string? yourPick, (DraftOption Option, string Name)? best)
    {
        Champion = champion;
        Option = option;
        IconUrl = AssetUrls.ChampionSquare(game.Version, champion.ImageFile);
        IsLockedIn = string.Equals(yourPick, champion.Id, StringComparison.OrdinalIgnoreCase);
        DamageText = wanted is { } w && DamageMix.Of(champion) == w ? (w == DamageKind.Magic ? "Adds magic damage" : "Adds physical damage") : "";
        Reasons = option.Reasons
            .Select(r => game.Champion(r.EnemyId) is { } enemy ? new ReasonViewModel(r, enemy, AssetUrls.ChampionSquare(game.Version, enemy.ImageFile)) : null)
            .OfType<ReasonViewModel>()
            .OrderByDescending(r => r.Reason.Favorable).ToList();
        Threats = option.Threats.Take(3)
            .Select(t => game.Champion(t.ChampionId) is { } c ? new DraftThreatViewModel(t, c, AssetUrls.ChampionSquare(game.Version, c.ImageFile)) : null)
            .OfType<DraftThreatViewModel>().ToList();

        WinRateText = option.ExpectedWinRate is { } e ? MetaFormat.Percent(e) : "—";
        WinRateLabel = option.ExpectedWinRate is null ? "no OP.GG numbers"
            : blind ? "expected"
            : option.HeadToHead ? $"vs {lane?.Name}"
            : "overall";
        WinRateTip = option.ExpectedWinRate is null
            ? "OP.GG has no numbers for this champion in this role; only your notes rank it."
            : blind
                ? $"Average win rate against the champions who could still be your lane opponent, weighted by how often each is picked (OP.GG Emerald+; {MetaFormat.Percent(option.Coverage)} of them have head-to-head numbers, the rest count at its overall win rate)."
                : option.HeadToHead
                    ? $"OP.GG Emerald+ win rate against {lane?.Name} in this lane."
                    : $"OP.GG has no numbers for this pair; this is its overall win rate in the role.";
        RiskText = !blind || option.ExpectedWinRate is null ? ""
            : option.Risk <= 0 ? "No common counters left"
            : $"Countered by {MetaFormat.Percent(option.Risk)} of likely opponents";
        if (best is { } b)
        {
            var gain = option.ExpectedWinRate is { } mine && b.Option.ExpectedWinRate is { } theirs ? mine - theirs : (double?)null;
            DeltaText = option.Verdict > b.Option.Verdict ? $"Good here, unlike {b.Name}"
                : gain is > 0 ? $"+{(gain.Value * 100).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)} over {b.Name}"
                : $"Ranks above {b.Name}";
        }
    }

    public ChampionInfo Champion { get; }
    public DraftOption Option { get; }
    public string Name => Champion.Name;
    public string IconUrl { get; }
    public bool IsLockedIn { get; }
    public bool InPool => Option.InPool;
    public string PriorityLabel => Option.Entry?.Priority.ToString().ToUpperInvariant() ?? "NOT IN YOUR POOL";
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
}

public sealed record DraftRoleChoice(Position Role, string IconUrl, string Name);

public sealed class DraftThreatViewModel(DraftThreat threat, ChampionInfo champion, string iconUrl)
{
    public string IconUrl { get; } = iconUrl;
    public string Text => champion.Name + (threat.WinRate is { } w ? " " + MetaFormat.Percent(w) : "");
    public string Tooltip => $"{champion.Name}: {MetaFormat.Percent(threat.Share)} of the likely lane opponents' picks" +
                             (threat.FromNote ? " · your note says you're weak against it" : "") +
                             (threat.WinRate is { } w ? $" · OP.GG: {MetaFormat.Percent(w)} for you" : "");
}
