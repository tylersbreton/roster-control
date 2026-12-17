using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>Pick the enemy champions; see which of your champions are good (or bad) into them.</summary>
public sealed partial class CounterPicksViewModel : ObservableObject, IPage, IDropTarget, IPlayerStatsPage
{
    private readonly IShell _shell;
    private IReadOnlyList<RosterGroup> _groups = [];
    private IReadOnlyList<Matchup> _matchups = [];
    private MetaIndex? _meta;

    public CounterPicksViewModel(IShell shell)
    {
        _shell = shell;
        Picker = new ChampionBrowserViewModel(shell.Game);
        _includeOutsideRoster = shell.Preferences.Get("counters.includeOutside", true);
        _showNeutral = shell.Preferences.Get("counters.showNeutral", false);
        _showBans = shell.Preferences.Get("counters.bans.open", true);
        for (var i = 0; i < 5; i++) Enemies.Add(new EnemySlotViewModel(this, i, shell.Game.Version));
    }

    public string Title => L.T("Counter Picks");
    public ChampionBrowserViewModel Picker { get; }
    public ObservableCollection<EnemySlotViewModel> Enemies { get; } = [];
    public ObservableCollection<ScopeOption> Scopes { get; } = [];
    public ObservableCollection<CounterResultViewModel> Strong { get; } = [];
    public ObservableCollection<CounterResultViewModel> Risky { get; } = [];
    public ObservableCollection<CounterResultViewModel> Neutral { get; } = [];

    [ObservableProperty]
    private ScopeOption? _selectedScope;

    [ObservableProperty]
    private bool _includeOutsideRoster = true;

    [ObservableProperty]
    private bool _showNeutral;

    [ObservableProperty]
    private bool _hasEnemies;

    [ObservableProperty]
    private string _resultSummary = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoDataTip))]
    private bool _hasMatchupData;

    /// <summary>OP.GG's win rates are in use (they fill the pairs you have no note for).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoDataTip))]
    private bool _hasMeta;

    /// <summary>e.g. "No note? OP.GG's Emerald+ win rate decides: 52%+ good, 48% or less weak (patch 16.23)."</summary>
    [ObservableProperty]
    private string _metaText = "";

    public bool ShowNoDataTip => !HasMatchupData && !HasMeta;

    /// <summary>At most this many bars: the best and the worst half each when there are more options.</summary>
    internal const int MaxChartBars = 12;

    /// <summary>The options' OP.GG win rates against the enemies entered, best first (each bar's details: per enemy).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChart))]
    private IReadOnlyList<Controls.WinRateBarItem> _chartBars = [];

    public bool HasChart => ChartBars.Count > 0;

    /// <summary>What the chart shows, and that it's the best and worst when there are more.</summary>
    [ObservableProperty]
    private string _chartCaption = "";

    public bool HasStrong => Strong.Count > 0;
    public bool HasRisky => Risky.Count > 0;
    public bool HasNeutral => Neutral.Count > 0;

    partial void OnSelectedScopeChanged(ScopeOption? value)
    {
        if (value is not null) _shell.Preferences.Set("counters.scope", value.GroupId);
        Recompute();
    }

    partial void OnIncludeOutsideRosterChanged(bool value)
    {
        _shell.Preferences.Set("counters.includeOutside", value);
        Recompute();
    }

    partial void OnShowNeutralChanged(bool value) => _shell.Preferences.Set("counters.showNeutral", value);

    /// <summary>The Suggested bans card is open (folded away, remembered, to leave room on small screens).</summary>
    [ObservableProperty]
    private bool _showBans = true;

    partial void OnShowBansChanged(bool value) => _shell.Preferences.Set("counters.bans.open", value);

    [RelayCommand]
    private void ToggleBans() => ShowBans = !ShowBans;

    /// <summary>Enter in the enemy search: add the best match to the enemy team.</summary>
    [RelayCommand]
    private void AddFirstEnemy()
    {
        if (Picker.FirstTile is not { } tile) return;
        SetEnemy(tile.Champion, null);
        Picker.Search = "";
    }

    [RelayCommand]
    private Task GoToChampions() => _shell.NavigateAsync(Section.Champions);

    private ChampionSequence ResultSequence() =>
        new(Strong.Concat(Risky).Concat(Neutral).Select(r => r.Champion.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), L.T("Counter picks"));

    public async Task OnNavigatedToAsync()
    {
        _groups = await _shell.Repository.GetGroupsAsync();
        _matchups = await _shell.Repository.GetMatchupsAsync();
        HasMatchupData = _matchups.Count > 0;
        var previous = SelectedScope?.GroupId ?? _shell.Preferences.Get<int?>("counters.scope", null);
        Scopes.Clear();
        Scopes.Add(new ScopeOption(null, L.T("All my groups"), Palette.Gold, null));
        foreach (var g in _groups) Scopes.Add(new ScopeOption(g.Id, g.Name, g.Color ?? Palette.RoleHex(g.Role), g.Role));
        SelectedScope = Scopes.FirstOrDefault(s => s.GroupId == previous) ?? Scopes[0];
        Recompute();
        await LoadMetaAsync();
    }

    /// <summary>Loads OP.GG's numbers (downloading them the first time can take a moment) and ranks again with them.</summary>
    internal async Task LoadMetaAsync()
    {
        var meta = await _shell.GetMetaIndexAsync();
        if (ReferenceEquals(meta, _meta)) return;
        _meta = meta;
        HasMeta = meta is not null;
        MetaText = meta is null ? "" :
            L.F("Pairs without a note of yours use OP.GG's Emerald+ win rate: {0} or more is good, {1} or less is weak", Percent(MetaIndex.Good), Percent(MetaIndex.Weak)) +
            (meta.Day.Patch is { } patch ? L.F(" (patch {0}).", patch) : ".");
        Recompute();
    }

    internal static string Percent(double value) => value.ToString("0%", L.Culture);

    public void OnPlayerStatsChanged() => Recompute();

    [RelayCommand]
    private void AddEnemy(ChampionTileViewModel tile) => SetEnemy(tile.Champion, null);

    [RelayCommand]
    private void ClearEnemies()
    {
        foreach (var e in Enemies) e.Champion = null;
        Recompute();
    }

    [RelayCommand]
    private void OpenChampion(CounterResultViewModel result) => _shell.OpenChampion(result.Champion.Id, ChampionTab.Matchups, ResultSequence());

    internal void SetEnemy(ChampionInfo champion, EnemySlotViewModel? slot)
    {
        var existing = Enemies.FirstOrDefault(e => e.Champion?.Id == champion.Id);
        if (existing is not null && slot is null) return;
        if (existing is not null) existing.Champion = null;
        slot ??= Enemies.FirstOrDefault(e => e.Champion is null);
        if (slot is null)
        {
            _shell.ShowToast(L.T("All five enemy slots are filled — remove one first."), ToastKind.Warning);
            return;
        }
        slot.Champion = champion;
        Recompute();
    }

    /// <summary>Roster placements in the selected scope, each with its group's role (role-specific matchups apply).</summary>
    private List<ScopedEntry> ScopedEntries()
    {
        var scopeGroups = SelectedScope?.GroupId is { } gid ? _groups.Where(g => g.Id == gid) : _groups;
        return scopeGroups.SelectMany(g => g.Entries.Select(e => new ScopedEntry(e, g.Role))).ToList();
    }

    internal void Recompute()
    {
        var enemyIds = Enemies.Where(e => e.Champion is not null).Select(e => e.Champion!.Id).ToList();
        HasEnemies = enemyIds.Count > 0;
        foreach (var t in Picker.All) t.IsSelected = enemyIds.Contains(t.Id);
        Strong.Clear();
        Risky.Clear();
        Neutral.Clear();
        var entries = ScopedEntries();
        var groups = _groups.ToDictionary(g => g.Id);
        if (enemyIds.Count > 0)
        {
            var scopeRole = SelectedScope?.GroupId is { } gid && groups.TryGetValue(gid, out var sg) ? sg.Role : null;
            var ranked = CounterPickScorer.Rank(enemyIds, _matchups, entries, IncludeOutsideRoster, scopeRole, _meta);
            var enemies = enemyIds.Select(id => _shell.Game.Champion(id)).OfType<ChampionInfo>().ToList();
            foreach (var c in ranked)
            {
                if (_shell.Game.Champion(c.ChampionId) is not { } champ) continue;
                var group = c.Entry is { } e && groups.TryGetValue(e.GroupId, out var g) ? g : null;
                var (yours, yoursTip) = PlayerStatsFormat.VersusLine(_shell.PlayerStats, champ.Id, enemies, c.Role);
                var vm = new CounterResultViewModel(_shell.Game, champ, c, group?.Name) { YourText = yours, YourTip = yoursTip };
                if (c.Score > 0) Strong.Add(vm);
                else if (c.Score < 0 || c.Unfavorable > 0) Risky.Add(vm);
                else if (c.InRoster) Neutral.Add(vm);
            }
        }
        UpdateChart(enemyIds);
        ResultSummary = !HasEnemies ? "" :
            L.P("{0} strong pick", "{0} strong picks", Strong.Count) + " · " + L.F("{0} risky", Risky.Count) + " · " +
            (_meta is null ? L.F("{0} without matchup notes", Neutral.Count) : L.F("{0} even or unknown", Neutral.Count));
        OnPropertyChanged(nameof(HasStrong));
        OnPropertyChanged(nameof(HasRisky));
        OnPropertyChanged(nameof(HasNeutral));

        // Ban suggestions don't depend on the enemy picks (bans come first), only on the scope.
        Bans.Clear();
        foreach (var s in BanSuggester.Suggest(_matchups, entries, meta: _meta))
            if (_shell.Game.Champion(s.OpponentId) is { } champ)
                Bans.Add(new BanSuggestionViewModel(_shell.Game, champ, s, groups, enemyIds.Contains(champ.Id, StringComparer.OrdinalIgnoreCase)));
        OnPropertyChanged(nameof(HasBans));
    }

    /// <summary>One bar per option OP.GG has numbers for against these enemies, with its rate against each of them.</summary>
    private void UpdateChart(IReadOnlyList<string> enemyIds)
    {
        var options = Strong.Concat(Risky).Concat(Neutral).Where(r => r.Candidate.MetaWinRate is not null)
            .OrderByDescending(r => r.Candidate.MetaWinRate).ToList();
        var shown = options.Count <= MaxChartBars ? options : [.. options.Take(MaxChartBars / 2), .. options.TakeLast(MaxChartBars / 2)];
        ChartBars = shown.Select(r =>
        {
            var role = _meta?.RoleFor(r.Champion.Id, r.Candidate.Role);
            var details = enemyIds.Select(id =>
            {
                var enemy = _shell.Game.Champion(id);
                var versus = role is { } p ? _meta?.Versus(r.Champion.Id, p, id) : null;
                return versus is null ? null : L.F("vs {0}: {1} ({2:N0} games)", enemy?.Name ?? id, MetaFormat.Percent(versus.WinRate), versus.Games);
            }).OfType<string>().ToList();
            if (!r.InRoster) details.Add(L.T("Not in your roster"));
            return new Controls.WinRateBarItem(r.Name, r.Candidate.MetaWinRate!.Value, details, Muted: !r.InRoster);
        }).ToList();
        ChartCaption = options.Count > MaxChartBars
            ? L.F("OP.GG Emerald+ win rate against these enemies: your {0} best and {0} worst options of {1}.", MaxChartBars / 2, options.Count)
            : L.T("OP.GG Emerald+ win rate against these enemies, averaged over the ones it has numbers for.");
    }

    public ObservableCollection<BanSuggestionViewModel> Bans { get; } = [];
    public bool HasBans => Bans.Count > 0;

    [RelayCommand]
    private void OpenBan(BanSuggestionViewModel ban) => _shell.OpenChampion(ban.Champion.Id, ChampionTab.Matchups);

    public bool CanAccept(IDragPayload payload) => payload is ChampionDragData;
    public string? Describe(IDragPayload payload, bool copy) => payload is ChampionDragData d ? L.F("Add {0} to enemy team", d.Champion.Name) : null;

    public void Drop(IDragPayload payload, object? relativeTo, bool after, bool copy)
    {
        if (payload is ChampionDragData d) SetEnemy(d.Champion, relativeTo as EnemySlotViewModel);
    }
}

public sealed partial class EnemySlotViewModel(CounterPicksViewModel owner, int index, string version) : ObservableObject
{
    public int Index { get; } = index;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconUrl), nameof(Name), nameof(HasChampion))]
    private ChampionInfo? _champion;

    public string? IconUrl => Champion is { } c ? AssetUrls.ChampionSquare(version, c.ImageFile) : null;
    public string Name => Champion?.Name ?? L.F("Enemy {0}", Index + 1);
    public bool HasChampion => Champion is not null;

    [RelayCommand]
    private void Clear()
    {
        Champion = null;
        owner.Recompute();
    }
}

public sealed record ScopeOption(int? GroupId, string Label, string ColorHex, Position? Role)
{
    public IBrush Accent => Palette.Hex(ColorHex);
    public string? RoleIconUrl => Role is { } r ? AssetUrls.PositionIcon(r) : null;
    public bool HasRoleIcon => Role is not null;
    public override string ToString() => Label;
}

public sealed class CounterResultViewModel
{
    public CounterResultViewModel(GameDataSnapshot game, ChampionInfo champion, CounterCandidate candidate, string? groupName)
    {
        Champion = champion;
        Candidate = candidate;
        IconUrl = AssetUrls.ChampionSquare(game.Version, champion.ImageFile);
        GroupName = groupName;
        Reasons = candidate.Reasons
            .Select(r => game.Champion(r.EnemyId) is { } enemy ? new ReasonViewModel(r, enemy, AssetUrls.ChampionSquare(game.Version, enemy.ImageFile)) : null)
            .Where(r => r is not null).Cast<ReasonViewModel>()
            .OrderByDescending(r => r.Reason.Favorable).ToList();
    }

    public ChampionInfo Champion { get; }
    public CounterCandidate Candidate { get; }
    public string Name => Champion.Name;
    public string IconUrl { get; }
    public string? GroupName { get; }
    public bool InRoster => Candidate.InRoster;
    public string ScoreText => Candidate.Score > 0 ? $"+{Candidate.Score}" : Candidate.Score.ToString();
    public IBrush ScoreBrush => Palette.Hex(Candidate.Score > 0 ? Palette.Good : Candidate.Score < 0 ? Palette.Bad : Palette.Muted);
    public IBrush ScoreSoft => Palette.Soft(Candidate.Score > 0 ? Palette.Good : Candidate.Score < 0 ? Palette.Bad : Palette.Muted, 0x24);
    public int Proficiency => Candidate.Entry?.Proficiency ?? 0;
    public bool HasEntry => Candidate.Entry is not null;
    public string PriorityLabel => Candidate.Entry?.Priority.Label().ToUpperInvariant() ?? L.T("NOT IN ROSTER");
    public IBrush PriorityBrush => Candidate.Entry is { } e ? Palette.Hex(Palette.PriorityHex(e.Priority)) : Palette.Hex(Palette.Muted);
    public string PlacementText => GroupName ?? (Candidate.Reasons.Count > 0 && Candidate.Reasons.All(r => r.FromMeta) ? L.T("Not in your roster · OP.GG") : L.T("Not in your roster"));

    /// <summary>e.g. "53.1% avg vs these" (OP.GG's win rate against the enemies it has numbers for).</summary>
    public string MetaText => Candidate.MetaWinRate is { } w ? MetaFormat.Percent(w) + L.T(" avg vs these") : "";
    public bool HasMetaText => MetaText.Length > 0;
    public string? RoleIconUrl => Candidate.Role is { } r ? AssetUrls.PositionIcon(r) : null;
    public bool HasRole => Candidate.Role is not null;
    public IReadOnlyList<ReasonViewModel> Reasons { get; }
    public bool HasReasons => Reasons.Count > 0;

    /// <summary>Your own record with it against the selected enemies (Settings → Riot account), and per enemy for the tooltip.</summary>
    public string YourText { get; init; } = "";
    public string YourTip { get; init; } = "";
    public bool HasYourText => YourText.Length > 0;
}

public sealed class ReasonViewModel(CounterReason reason, ChampionInfo enemy, string enemyIconUrl)
{
    public CounterReason Reason { get; } = reason;
    public string EnemyIconUrl { get; } = enemyIconUrl;
    public string Text => (Reason.Favorable ? L.T("Good vs ") : L.T("Weak vs ")) + enemy.Name + (Reason.FromMeta && Reason.WinRate is { } w ? " · " + MetaFormat.Percent(w) : "");
    public string Note => Reason.Note;
    public bool HasNote => Reason.Note.Length > 0;
    public bool FromMeta => Reason.FromMeta;
    public string Tooltip => Reason.FromMeta
        ? L.F("OP.GG Emerald+: {0} over {1:N0} {2} games against {3}. You have no note for this matchup.", MetaFormat.Percent(Reason.WinRate ?? 0), Reason.Games, Reason.Role?.DisplayName(), enemy.Name)
        : Text + (Reason.Role is { } r ? L.F(" — {0} matchup", r.DisplayName()) : "")
          + (Reason.Inferred ? L.T(" (from that champion's matchup notes)") : "") + (HasNote ? "\n" + Note : "")
          + (Reason.WinRate is { } rate ? L.F("\nOP.GG: {0} over {1:N0} games", MetaFormat.Percent(rate), Reason.Games) : "");
    public IBrush Accent => Palette.Hex(Reason.Favorable ? Palette.Good : Palette.Bad);
    public IBrush AccentSoft => Palette.Soft(Reason.Favorable ? Palette.Good : Palette.Bad, 0x22);
    public bool Inferred => Reason.Inferred;
}

/// <summary>An opponent worth banning: it counters several of your (important) champions.</summary>
public sealed class BanSuggestionViewModel
{
    public BanSuggestionViewModel(GameDataSnapshot game, ChampionInfo champion, BanSuggestion suggestion, IReadOnlyDictionary<int, RosterGroup> groups, bool alreadyPicked)
    {
        Champion = champion;
        Suggestion = suggestion;
        IconUrl = AssetUrls.ChampionSquare(game.Version, champion.ImageFile);
        AlreadyPicked = alreadyPicked;
        Threats = suggestion.Threatened.Select(t =>
        {
            var c = game.Champion(t.Scoped.Entry.ChampionId);
            var group = groups.TryGetValue(t.Scoped.Entry.GroupId, out var g) ? g.Name : "";
            return new BanThreatViewModel(c?.Name ?? t.Scoped.Entry.ChampionId, c is null ? null : AssetUrls.ChampionSquare(game.Version, c.ImageFile),
                group, t.Scoped.Entry.Priority, t.Note, t.Inferred, t.WinRate, t.FromMeta);
        }).ToList();
    }

    public ChampionInfo Champion { get; }
    public BanSuggestion Suggestion { get; }
    public string Name => Champion.Name;
    public string IconUrl { get; }
    public bool AlreadyPicked { get; }
    public IReadOnlyList<BanThreatViewModel> Threats { get; }
    public IReadOnlyList<BanThreatViewModel> TopThreats => Threats.Take(4).ToList();
    public string CountText => L.P("Counters {0} of yours", "Counters {0} of yours", Threats.Count);
    public string AnswersText => Suggestion.Answers switch
    {
        0 => L.T("None of your champions beats it"),
        var n => L.P("{0} of your champions beats it", "{0} of your champions beat it", n),
    };
}

public sealed record BanThreatViewModel(string Name, string? IconUrl, string GroupName, ChampionPriority Priority, string Note, bool Inferred,
    double? WinRate = null, bool FromMeta = false)
{
    public string Line => L.F("{0} ({1}, {2})", Name, GroupName, Priority) + (FromMeta && WinRate is { } w ? L.F(": OP.GG {0}", MetaFormat.Percent(w)) : "")
                          + (Note.Length > 0 ? L.F(": {0}", Note) : "") + (Inferred ? L.T(" — from its matchup notes") : "");
    public IBrush PriorityBrush => Palette.Hex(Palette.PriorityHex(Priority));
}
