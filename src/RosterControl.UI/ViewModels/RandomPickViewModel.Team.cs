using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Team rolls: one champion per role, all different. Either every role from every champion who usually plays it, or you
/// and up to four friends (their shared roster files): each player is dealt a random role and gets a champion from their
/// group for it, or from every champion for that role when they have none.
/// </summary>
public sealed partial class RandomPickViewModel
{
    public const int MaxFriends = 4;

    /// <summary>One champion (false) or a team (true).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSingleMode), nameof(ShowGroupPicker), nameof(ShowWeighting), nameof(ShowPlayers), nameof(HasResult),
        nameof(ShowPlaceholder), nameof(ShowTeam), nameof(RollText), nameof(PlaceholderText), nameof(ShowHistory))]
    private bool _isTeamMode;

    public bool IsSingleMode => !IsTeamMode;

    /// <summary>Team: you and friends' roster files (true) or every champion by role (false).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TeamFromRoles), nameof(ShowPlayers), nameof(ShowWeighting))]
    private bool _teamFromFriends;

    public bool TeamFromRoles => !TeamFromFriends;

    public ObservableCollection<TeamPlayerOption> Players { get; } = [];
    public ObservableCollection<TeamSeatViewModel> Seats { get; } = [];

    public bool ShowGroupPicker => IsSingleMode && IsGroupMode;
    public bool ShowWeighting => IsSingleMode ? IsGroupMode : TeamFromFriends;
    public bool ShowPlayers => IsTeamMode && TeamFromFriends;
    public bool ShowTeam => IsTeamMode && Seats.Count > 0;
    public bool ShowHistory => IsSingleMode && HasHistory;
    public bool CanAddFriend => Players.Count(p => !p.IsYou) < MaxFriends;
    public bool RolesUnavailable => !_shell.Game.PositionsAvailable;
    public string PlaceholderText => (IsTeamMode ? L.T("Roll a team") : L.T("Roll to pick a champion")) + (Services.DeviceInfo.IsMouse ? L.T(" (or press R).") : ".");

    partial void OnIsTeamModeChanged(bool value)
    {
        Update();
        RollCommand.NotifyCanExecuteChanged();
    }

    partial void OnTeamFromFriendsChanged(bool value) => Update();

    [RelayCommand]
    private void UseSingle() => IsTeamMode = false;

    [RelayCommand]
    private void UseTeam() => IsTeamMode = true;

    [RelayCommand]
    private void UseRoles() => TeamFromFriends = false;

    [RelayCommand]
    private void UseFriends() => TeamFromFriends = true;

    /// <summary>Adds a friend from a shared roster file (.rcroster), without importing it.</summary>
    [RelayCommand]
    private async Task AddFriendAsync()
    {
        if (!CanAddFriend) return;
        var path = await _shell.PickOpenFileAsync(L.T("Add a friend's roster"), SharedRosterFile.Extension, L.T("Roster Control roster"));
        if (path is null) return;
        await AddFriendFromFileAsync(path);
    }

    internal async Task AddFriendFromFileAsync(string path)
    {
        string text;
        try
        {
            if (new FileInfo(path).Length > SharedRosterFile.MaxFileBytes)
            {
                _shell.ShowToast(L.T("That file is too large to be a roster file."), ToastKind.Warning);
                return;
            }
            text = await File.ReadAllTextAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.ShowToast(L.T("Couldn't read that file: ") + ex.Message, ToastKind.Error);
            return;
        }
        if (!SharedRosterFile.TryParse(text, out var file, out var error))
        {
            _shell.ShowToast(error!, ToastKind.Warning);
            return;
        }
        var name = Path.GetFileNameWithoutExtension(path).Trim();
        AddFriend(name.Length == 0 ? file.Name : name.Length > 40 ? name[..40] : name, file.Groups);
        if (!file.Groups.Any(g => g.Role is not null && g.Entries.Count > 0))
            _shell.ShowToast(L.F("{0}'s roster has no role groups, so they'll get any champion for the role they're dealt.", Players[^1].Name), ToastKind.Info);
    }

    private void AddFriend(string name, IReadOnlyList<SharedRosterFile.SharedGroup> groups)
    {
        if (!CanAddFriend) return;
        Players.Add(new TeamPlayerOption(name, groups, isYou: false, this));
        PlayersChanged();
    }

    internal void RemovePlayer(TeamPlayerOption player)
    {
        if (player.IsYou) return;
        Players.Remove(player);
        PlayersChanged();
    }

    internal void PlayersChanged()
    {
        OnPropertyChanged(nameof(CanAddFriend));
        AddFriendCommand.NotifyCanExecuteChanged();
        Update();
    }

    /// <summary>You (the active roster's groups) first, then the friends kept from last time.</summary>
    private void RefreshPlayers(Roster? active, IReadOnlyList<RosterGroup> activeGroups, IReadOnlyList<FriendPrefs>? savedFriends)
    {
        var friends = Players.Count > 0
            ? Players.Where(p => !p.IsYou).ToList()
            : (savedFriends ?? []).Take(MaxFriends).Select(f => new TeamPlayerOption(f.Name, f.Groups ?? [], isYou: false, this)).ToList();
        var you = new TeamPlayerOption(L.T("You"), [], isYou: true, this) { Groups = activeGroups, RosterName = active?.Name ?? "" };
        Players.Clear();
        Players.Add(you);
        foreach (var f in friends) Players.Add(f);
        OnPropertyChanged(nameof(CanAddFriend));
    }

    /// <summary>The seats to roll: every role, or one dealt role per player.</summary>
    private List<(Position Role, TeamPlayer? Player)> DealSeats()
    {
        if (!TeamFromFriends) return PositionInfo.All.Select(r => (r, (TeamPlayer?)null)).ToList();
        var players = Players.Select(p => p.ToPlayer()).ToList();
        var roles = TeamRoller.DealRoles(players.Count, Random);
        return players.Zip(roles, (p, r) => (r, (TeamPlayer?)p)).OrderBy(s => s.r).ToList();
    }

    private async Task RollTeamAsync(int id)
    {
        var champions = _shell.Game.Champions;
        var seats = TeamRoller.Roll(DealSeats(), champions, Weighted && TeamFromFriends, Random);
        Seats.Clear();
        foreach (var seat in seats) Seats.Add(new TeamSeatViewModel(seat, this));
        OnPropertyChanged(nameof(ShowTeam));
        ShowTeamOnOverlays(null);
        await SpinAsync(Seats.ToList(), id);
    }

    /// <summary>The team on the stream's randomizer overlays (<paramref name="rerolled"/>: the one seat rolled again).</summary>
    private void ShowTeamOnOverlays(int? rerolled)
    {
        var picks = Seats.Where(s => s.Seat.Pick is not null).Select(s => new RandomRollPick(s.Seat.Pick!.ChampionId, s.Seat.Role)).ToList();
        if (picks.Count == 0) return;
        var pool = _champions.Keys.OrderBy(_ => Random.Next()).Take(40).ToList();
        _shell.ShowRollOnOverlays(new RandomRoll(true, picks, pool, rerolled));
    }

    /// <summary>Each seat's portrait flicks through champions it could get, slowing down; seats stop one after another.</summary>
    private async Task SpinAsync(IReadOnlyList<TeamSeatViewModel> seats, int id)
    {
        if (_shell.ReduceMotion || SpeedScale <= 0)
        {
            foreach (var s in seats) s.Land();
            return;
        }
        var pools = seats.Select(s => SpinPool(s.Seat)).ToList();
        const int firstStop = 16, stagger = 4;
        var steps = firstStop + stagger * (seats.Count - 1);
        foreach (var s in seats) s.IsSpinning = true;
        for (var step = 0; step < steps; step++)
        {
            for (var i = 0; i < seats.Count; i++)
            {
                if (!seats[i].IsSpinning) continue;
                if (step >= firstStop + stagger * i - 1) seats[i].Land();
                else if (pools[i].Count > 0) seats[i].Flick(pools[i][Random.Next(pools[i].Count)]);
            }
            var t = (double)step / Math.Max(1, steps - 1);
            await Task.Delay(TimeSpan.FromMilliseconds((40 + 160 * Math.Pow(t, 2.2)) * SpeedScale));
            if (id != _rollId) return;
        }
        foreach (var s in seats) s.Land();
    }

    private List<ChampionInfo> SpinPool(TeamSeat seat)
    {
        var ids = seat.Source == SeatSource.Groups && seat.Player is { } p
            ? p.Groups.Where(g => g.Role == seat.Role).SelectMany(g => g.Entries).Select(e => e.ChampionId)
            : seat.Source == SeatSource.RolePool ? TeamRoller.RolePool(_shell.Game.Champions, seat.Role) : _champions.Keys;
        var list = ids.Select(i => _champions.GetValueOrDefault(i)).OfType<ChampionInfo>().DistinctBy(c => c.Id).ToList();
        _ = Controls.AssetImage.Images?.WarmAsync(list.Select(c => AssetUrls.ChampionSquare(_shell.Game.Version, c.ImageFile)), ReelSlot.DecodeWidth, TimeSpan.FromSeconds(20));
        return list;
    }

    /// <summary>Rolls one seat again, keeping the rest of the team.</summary>
    internal async Task RerollSeatAsync(TeamSeatViewModel seat)
    {
        if (IsRolling) return;
        var taken = Seats.Where(s => s != seat && s.Seat.Pick is not null).Select(s => s.Seat.Pick!.ChampionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var next = TeamRoller.RollSeat(seat.Seat.Role, seat.Seat.Player, _shell.Game.Champions, Weighted && TeamFromFriends, taken, Random);
        var id = ++_rollId;
        IsRolling = true;
        RollCommand.NotifyCanExecuteChanged();
        try
        {
            seat.Replace(next);
            // Its place among the seats with a pick: the overlay's list has only those
            ShowTeamOnOverlays(Seats.Where(s => s.Seat.Pick is not null).ToList().IndexOf(seat));
            await SpinAsync([seat], id);
        }
        finally
        {
            if (id == _rollId)
            {
                IsRolling = false;
                RollCommand.NotifyCanExecuteChanged();
                OnPropertyChanged(nameof(RollText));
            }
        }
        Landed?.Invoke(this, EventArgs.Empty);
    }

    internal string ChampionSquare(ChampionInfo c) => AssetUrls.ChampionSquare(_shell.Game.Version, c.ImageFile);
    internal ChampionInfo? ChampionById(string id) => _champions.GetValueOrDefault(id);

    public sealed class FriendPrefs
    {
        public string Name { get; set; } = "";
        public List<SharedRosterFile.SharedGroup>? Groups { get; set; }
    }
}

/// <summary>A player in a team roll with friends.</summary>
public sealed partial class TeamPlayerOption : ObservableObject
{
    private readonly RandomPickViewModel _owner;

    public TeamPlayerOption(string name, IReadOnlyList<SharedRosterFile.SharedGroup> sharedGroups, bool isYou, RandomPickViewModel owner)
    {
        _owner = owner;
        _name = name;
        IsYou = isYou;
        SharedGroups = sharedGroups;
        Groups = TeamPlayer.FromShared(name, sharedGroups).Groups;
    }

    public bool IsYou { get; }
    public bool IsFriend => !IsYou;
    /// <summary>A friend's groups as they came in the file (kept in preferences).</summary>
    public IReadOnlyList<SharedRosterFile.SharedGroup> SharedGroups { get; }
    public IReadOnlyList<RosterGroup> Groups { get; init; }
    public string RosterName { get; init; } = "";

    [ObservableProperty]
    private string _name;

    partial void OnNameChanged(string value) => _owner.PlayersChanged();

    public string Summary
    {
        get
        {
            var roles = Groups.Where(g => g.Role is not null && g.Entries.Count > 0).Select(g => g.Role!.Value).Distinct().Count();
            var champions = Groups.SelectMany(g => g.Entries).Select(e => e.ChampionId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var from = IsYou ? (RosterName.Length > 0 ? RosterName + " · " : "") : "";
            return from + L.P("{0} champion", "{0} champions", champions) + " · " + L.P("{0} role group", "{0} role groups", roles);
        }
    }

    public TeamPlayer ToPlayer() => new(string.IsNullOrWhiteSpace(Name) ? (IsYou ? L.T("You") : L.T("Friend")) : Name.Trim(), Groups, IsYou);

    [RelayCommand]
    private void Remove() => _owner.RemovePlayer(this);
}

/// <summary>One seat of a rolled team.</summary>
public sealed partial class TeamSeatViewModel : ObservableObject
{
    private readonly RandomPickViewModel _owner;

    public TeamSeatViewModel(TeamSeat seat, RandomPickViewModel owner)
    {
        _owner = owner;
        _seat = seat;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RoleName), nameof(RoleIconUrl), nameof(PlayerName), nameof(HasPlayer), nameof(SourceText), nameof(Champion),
        nameof(ChampionName), nameof(CenteredUrl), nameof(SplashUrl), nameof(HasChampion), nameof(Accent))]
    private TeamSeat _seat;

    public string RoleName => Seat.Role.DisplayName();
    public string RoleIconUrl => AssetUrls.PositionIcon(Seat.Role);
    public string PlayerName => Seat.Player?.Name ?? "";
    public bool HasPlayer => Seat.Player is not null;
    public ChampionInfo? Champion => Seat.Pick is { } p ? _owner.ChampionById(p.ChampionId) : null;
    public bool HasChampion => Champion is not null;
    public string ChampionName => Champion?.Name ?? L.T("No champion");
    public string CenteredUrl => Champion is { } c ? AssetUrls.ChampionCentered(c.Id) : "";
    public string SplashUrl => Champion is { } c ? AssetUrls.ChampionSplash(c.Id) : "";
    public IBrush Accent => Palette.Hex(Palette.RoleHex(Seat.Role));

    public string SourceText => Seat.Source switch
    {
        SeatSource.Groups => Seat.Pick?.Placements.FirstOrDefault() is { } p
            ? Seat.Player?.IsYou == true ? L.F("From your {0} group", p.Group.Name) : L.F("From {0}'s {1} group", PlayerName, p.Group.Name)
            : "",
        SeatSource.RolePool when Seat.Player is { } player && player.Groups.Any(g => g.Role == Seat.Role && g.Entries.Count > 0)
            => player.IsYou ? L.F("Any {0} champion (yours were taken)", RoleName) : L.F("Any {0} champion (theirs were taken)", RoleName),
        SeatSource.RolePool when Seat.Player is not null => L.F("No {0} group: any {1} champion", RoleName, RoleName),
        SeatSource.RolePool => L.F("Any {0} champion", RoleName),
        _ => L.T("Any champion (no role data)"),
    };

    /// <summary>Flicking through portraits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLanded))]
    private bool _isSpinning;

    public bool IsLanded => !IsSpinning;

    [ObservableProperty]
    private string? _spinIconUrl;

    [ObservableProperty]
    private string _spinName = "";

    internal void Flick(ChampionInfo champion)
    {
        SpinIconUrl = _owner.ChampionSquare(champion);
        SpinName = champion.Name;
    }

    internal void Land()
    {
        if (Champion is { } c) Flick(c);
        IsSpinning = false;
    }

    internal void Replace(TeamSeat seat) => Seat = seat;

    [RelayCommand]
    private void Open()
    {
        if (Champion is { } c) _owner.Open(c.Id, Seat.Role);
    }

    [RelayCommand]
    private void QuickLook()
    {
        if (Champion is { } c) _owner.QuickLook(c.Id, Seat.Role);
    }

    [RelayCommand]
    private Task RerollAsync() => _owner.RerollSeatAsync(this);
}
