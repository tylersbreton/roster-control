using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Counter plan page: for each role, every champion you could face, and the champions you answer each one with,
/// in order (with a note each). Suggestions from OP.GG fill an empty one. Draft shows the plan for your lane opponent.
/// </summary>
public sealed partial class CounterPlanViewModel : ObservableObject, IPage
{
    private const string RoleKey = "counterplan.role";
    private const string PlannedKey = "counterplan.plannedOnly";
    private readonly IShell _shell;
    private bool _loaded;
    private List<CounterAnswer> _answers = [];
    private List<CounterEnemyViewModel> _all = [];
    private IReadOnlyList<RosterGroup> _groups = [];
    private Position? _builtFor;

    public CounterPlanViewModel(IShell shell)
    {
        _shell = shell;
        var saved = shell.Preferences.Get(RoleKey, (int)Position.Top);
        _role = Enum.IsDefined((Position)saved) ? (Position)saved : Position.Top;
        _plannedOnly = shell.Preferences.Get(PlannedKey, false);
        Roles = [.. PositionInfo.All.Select(p => new CounterRoleViewModel(this, p))];
    }

    public string Title => L.T("Counter plan");
    public IShell Shell => _shell;
    public IReadOnlyList<CounterRoleViewModel> Roles { get; }
    public ObservableCollection<CounterEnemyViewModel> Rows { get; } = [];

    /// <summary>OP.GG's numbers, or null before they load (or when they can't be fetched).</summary>
    internal MetaIndex? Meta { get; private set; }

    [ObservableProperty]
    private Position _role;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private bool _plannedOnly;

    /// <summary>e.g. "12 of 168 champions planned for Top".</summary>
    [ObservableProperty]
    private string _summary = "";

    public bool HasRows => Rows.Count > 0;

    public string EmptyText => PlannedOnly && Search.Trim().Length == 0
        ? L.F("No answers for {0} yet. Open a champion to add the ones you'd play into it.", Role.DisplayName())
        : L.T("No champion matches your search.");

    /// <summary>Where the win rates come from (or why there are none).</summary>
    public string SourceText => Meta is { } meta
        ? L.F("Win rates: {0}. Suggestions need {1}+ games for the pair.", MetaFormat.Source(meta), CounterPlanner.MinGames)
        : L.T("OP.GG's numbers haven't loaded, so there are no win rates or suggestions.");

    public async Task OnNavigatedToAsync()
    {
        // Again on every visit (cheap): a plan changed elsewhere (a restore, another page) shows; open rows stay open.
        await _shell.Saves.FlushAsync();
        var answers = await _shell.Repository.GetCounterAnswersAsync();
        if (!_loaded || !Same(answers, _answers))
        {
            _loaded = true;
            _answers = answers;
            Build();
        }
        _groups = await _shell.Repository.GetGroupsAsync();
        var meta = await _shell.GetMetaIndexAsync();
        if (!ReferenceEquals(meta, Meta))
        {
            Meta = meta;
            OnPropertyChanged(nameof(SourceText));
            foreach (var row in _all) row.Refresh();
        }
        RefreshHistory();
    }

    /// <summary>riot-match-history: your games against each enemy (none here).</summary>
    partial void RefreshHistory();

    /// <summary>Opens the page on one enemy in a role (from Draft): found by name, expanded.</summary>
    public async Task ShowAsync(Position role, string enemyId)
    {
        await OnNavigatedToAsync();
        PlannedOnly = false;
        Role = role;
        // Just that enemy (clearing the search brings the rest back).
        if (_all.FirstOrDefault(r => r.Enemy.Id.Equals(enemyId, StringComparison.OrdinalIgnoreCase)) is { } row)
        {
            row.IsExpanded = true;
            Search = row.Name;
        }
    }

    partial void OnRoleChanged(Position value)
    {
        _shell.Preferences.Set(RoleKey, (int)value);
        foreach (var r in Roles) r.Notify();
        Build();
    }

    partial void OnSearchChanged(string value) => Filter();

    partial void OnPlannedOnlyChanged(bool value)
    {
        _shell.Preferences.Set(PlannedKey, value);
        Filter();
    }

    private static bool Same(List<CounterAnswer> a, List<CounterAnswer> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Id == p.Second.Id && p.First.SortOrder == p.Second.SortOrder && p.First.Note == p.Second.Note);

    /// <summary>The rows for the role: every champion, A–Z.</summary>
    private void Build()
    {
        var open = _builtFor == Role ? _all.Where(r => r.IsExpanded).Select(r => r.Enemy.Id).ToHashSet(StringComparer.OrdinalIgnoreCase) : [];
        _builtFor = Role;
        var game = _shell.Game;
        var names = StringComparer.Create(L.Culture, ignoreCase: true);
        var mine = _answers.Where(a => a.Role == Role).ToLookup(a => a.EnemyId, StringComparer.OrdinalIgnoreCase);
        _all = [.. game.Champions.OrderBy(c => c.Name, names).Select(c => new CounterEnemyViewModel(this, c, mine[c.Id]))];
        foreach (var row in _all)
            if (open.Contains(row.Enemy.Id)) row.IsExpanded = true;
        Filter();
    }

    private void Filter()
    {
        var query = Search.Trim();
        Rows.Clear();
        foreach (var row in _all)
            if ((!PlannedOnly || row.HasAnswers || row.IsExpanded) && (query.Length == 0 || row.Enemy.Matches(query))) Rows.Add(row);
        UpdateSummary();
        OnPropertyChanged(nameof(HasRows));
        OnPropertyChanged(nameof(EmptyText));
    }

    internal void UpdateSummary()
    {
        var planned = _all.Count(r => r.HasAnswers);
        Summary = L.F("{0} of {1} champions planned for {2}", planned, _all.Count, Role.DisplayName());
    }

    /// <summary>Your roster's champions for the role (suggestions list them first).</summary>
    internal IReadOnlyCollection<string> RosterFor(Position role) =>
        [.. _groups.Where(g => g.Role == role).SelectMany(g => g.Entries).Select(e => e.ChampionId).Distinct(StringComparer.OrdinalIgnoreCase)];

    internal string Icon(ChampionInfo champion) => AssetUrls.ChampionSquare(_shell.Game.Version, champion.ImageFile);

    // ── Changes (each row calls these) ─────────────────────────────────────────────────────────────

    internal async Task AddAsync(CounterEnemyViewModel row, string championId, string note = "", int? index = null)
    {
        if (_shell.Game.Champion(championId) is null || row.Answers.Any(a => a.Champion.Id.Equals(championId, StringComparison.OrdinalIgnoreCase))) return;
        var answer = await _shell.Repository.AddCounterAnswerAsync(Role, row.Enemy.Id, championId, note, index);
        _answers.Add(answer);
        await ReloadRowAsync(row);
    }

    internal async Task RemoveAsync(CounterEnemyViewModel row, CounterAnswerViewModel answer)
    {
        await _shell.Saves.FlushAsync();
        var index = row.Answers.IndexOf(answer);
        var note = answer.Note;
        var role = Role;
        await _shell.Repository.DeleteCounterAnswerAsync(answer.Id);
        _answers.RemoveAll(a => a.Id == answer.Id);
        await ReloadRowAsync(row);
        _shell.ShowToast(L.F("Removed {0} from your answers to {1}.", answer.Name, row.Name), ToastKind.Info, L.T("Undo"), async () =>
        {
            if (Role != role) Role = role;
            var target = _all.FirstOrDefault(r => r.Enemy.Id == row.Enemy.Id) ?? row;
            await AddAsync(target, answer.Champion.Id, note, index);
        });
    }

    internal async Task MoveAsync(CounterEnemyViewModel row, CounterAnswerViewModel answer, int by)
    {
        var order = row.Answers.ToList();
        var from = order.IndexOf(answer);
        var to = Math.Clamp(from + by, 0, order.Count - 1);
        if (from < 0 || from == to) return;
        order.RemoveAt(from);
        order.Insert(to, answer);
        await _shell.Repository.ReorderCounterAnswersAsync([.. order.Select(a => a.Id)]);
        for (var i = 0; i < order.Count; i++)
            if (_answers.FirstOrDefault(a => a.Id == order[i].Id) is { } stored) stored.SortOrder = i;
        await ReloadRowAsync(row);
    }

    internal void SaveNote(CounterAnswerViewModel answer)
    {
        if (_answers.FirstOrDefault(a => a.Id == answer.Id) is { } stored) stored.Note = answer.Note;
        var (id, note) = (answer.Id, answer.Note);
        _shell.Saves.Schedule(("counter", id), () => _shell.Repository.UpdateCounterNoteAsync(id, note));
    }

    private Task ReloadRowAsync(CounterEnemyViewModel row)
    {
        row.SetAnswers(_answers.Where(a => a.Role == Role && a.EnemyId.Equals(row.Enemy.Id, StringComparison.OrdinalIgnoreCase)));
        UpdateSummary();
        return Task.CompletedTask;
    }

    /// <summary>Opens a champion's page.</summary>
    internal void Open(ChampionInfo champion) => _shell.OpenChampion(champion.Id);

    /// <summary>Opens the Lane matchup page on the pair.</summary>
    internal void OpenMatchup(string mineId, string theirsId) => _shell.OpenMatchup(mineId, theirsId);
}

/// <summary>One role button at the top of the Counter plan page.</summary>
public sealed partial class CounterRoleViewModel(CounterPlanViewModel owner, Position role) : ObservableObject
{
    public Position Role { get; } = role;
    public string Name => Role.DisplayName();
    public string IconUrl { get; } = AssetUrls.PositionIcon(role);

    public bool IsSelected
    {
        get => owner.Role == Role;
        set
        {
            if (value && owner.Role != Role) owner.Role = Role;
        }
    }

    internal void Notify() => OnPropertyChanged(nameof(IsSelected));
}

/// <summary>An enemy champion in the Counter plan: your answers to it, and (opened) suggestions and a search to add one.</summary>
public sealed partial class CounterEnemyViewModel : ObservableObject
{
    private const int MaxResults = 8;
    private readonly CounterPlanViewModel _owner;

    public CounterEnemyViewModel(CounterPlanViewModel owner, ChampionInfo enemy, IEnumerable<CounterAnswer> answers)
    {
        _owner = owner;
        Enemy = enemy;
        IconUrl = owner.Icon(enemy);
        SetAnswers(answers);
    }

    public ChampionInfo Enemy { get; }
    public string Name => Enemy.Name;
    public string IconUrl { get; }
    public ObservableCollection<CounterAnswerViewModel> Answers { get; } = [];
    public bool HasAnswers => Answers.Count > 0;
    public bool ShowNoAnswers => !HasAnswers && !IsExpanded;

    /// <summary>Folded: the answers' names in order ("Malphite, Ornn").</summary>
    public string AnswersText => string.Join(", ", Answers.Select(a => a.Name));

    public string Tip => L.F("When they play {0} in {1}", Name, _owner.Role.DisplayName());

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoAnswers), nameof(Details), nameof(ChevronKind))]
    private bool _isExpanded;

    /// <summary>The opened part (null while folded, so folded rows stay light).</summary>
    public CounterEnemyViewModel? Details => IsExpanded ? this : null;

    public string ChevronKind => IsExpanded ? "chevron-up" : "chevron-down";

    partial void OnIsExpandedChanged(bool value)
    {
        if (value) LoadSuggestions();
        else Query = "";
    }

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    [RelayCommand]
    private void OpenEnemy() => _owner.Open(Enemy);

    internal void SetAnswers(IEnumerable<CounterAnswer> answers)
    {
        var game = _owner.Shell.Game;
        Answers.Clear();
        var list = answers.OrderBy(a => a.SortOrder).ThenBy(a => a.Id).ToList();
        foreach (var a in list)
            if (game.Champion(a.ChampionId) is { } c)
                Answers.Add(new CounterAnswerViewModel(_owner, this, a, c));
        for (var i = 0; i < Answers.Count; i++) Answers[i].SetPlace(i, Answers.Count);
        OnPropertyChanged(nameof(HasAnswers));
        OnPropertyChanged(nameof(ShowNoAnswers));
        OnPropertyChanged(nameof(AnswersText));
        if (IsExpanded) LoadSuggestions();
    }

    /// <summary>OP.GG's numbers arrived (or changed): win rates and suggestions again.</summary>
    internal void Refresh()
    {
        foreach (var a in Answers) a.Refresh();
        if (IsExpanded) LoadSuggestions();
    }

    // ── Suggestions ────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestions))]
    private IReadOnlyList<CounterSuggestionViewModel> _suggestions = [];

    public bool HasSuggestions => Suggestions.Count > 0;

    public string SuggestionsEmptyText => _owner.Meta is null
        ? L.T("OP.GG's numbers haven't loaded, so there's nothing to suggest.")
        : L.F("OP.GG has no champion with {0}+ games that wins more than it loses against {1} in {2}.", CounterPlanner.MinGames, Name, _owner.Role.DisplayName());

    private void LoadSuggestions()
    {
        var game = _owner.Shell.Game;
        Suggestions = _owner.Meta is not { } meta ? [] :
            [.. CounterPlanner.Suggest(meta, _owner.Role, Enemy.Id, _owner.RosterFor(_owner.Role), [.. Answers.Select(a => a.Champion.Id)])
                .Select(s => game.Champion(s.ChampionId) is { } c ? new CounterSuggestionViewModel(this, s, c, _owner.Icon(c)) : null)
                .OfType<CounterSuggestionViewModel>()];
        OnPropertyChanged(nameof(SuggestionsEmptyText));
        LoadGameSuggestions();
    }

    /// <summary>riot-match-history: suggestions from your own games against them (none here).</summary>
    partial void LoadGameSuggestions();

    internal Task AddAsync(string championId) => _owner.AddAsync(this, championId);

    // ── Adding by name ─────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    private string _query = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults))]
    private IReadOnlyList<QuickLookResult> _results = [];

    public bool HasResults => Results.Count > 0;

    partial void OnQueryChanged(string value)
    {
        var query = value.Trim();
        if (query.Length == 0)
        {
            Results = [];
            return;
        }
        var taken = Answers.Select(a => a.Champion.Id).Append(Enemy.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var normalized = ChampionInfo.Normalize(query);
        Results = [.. _owner.Shell.Game.Champions.Where(c => c.Matches(query) && !taken.Contains(c.Id))
            .OrderBy(c => ChampionInfo.Normalize(c.Name).StartsWith(normalized, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxResults)
            .Select(c => new QuickLookResult(c.Id, c.Name, _owner.Icon(c)))];
    }

    [RelayCommand]
    private Task PickFirstAsync() => Results.Count > 0 ? PickAsync(Results[0]) : Task.CompletedTask;

    [RelayCommand]
    private async Task PickAsync(QuickLookResult result)
    {
        Query = "";
        await AddAsync(result.Id);
    }
}

/// <summary>One of your answers to an enemy: its place, OP.GG's win rate for the pair, and your note.</summary>
public sealed partial class CounterAnswerViewModel : ObservableObject
{
    private readonly CounterPlanViewModel _owner;
    private readonly CounterEnemyViewModel _row;
    private bool _loading = true;

    public CounterAnswerViewModel(CounterPlanViewModel owner, CounterEnemyViewModel row, CounterAnswer answer, ChampionInfo champion)
    {
        _owner = owner;
        _row = row;
        Id = answer.Id;
        Champion = champion;
        IconUrl = owner.Icon(champion);
        _note = answer.Note;
        _loading = false;
        Refresh();
    }

    public int Id { get; }
    public ChampionInfo Champion { get; }
    public string Name => Champion.Name;
    public string IconUrl { get; }

    [ObservableProperty]
    private string _note;

    partial void OnNoteChanged(string value)
    {
        if (!_loading) _owner.SaveNote(this);
    }

    public string NotePlaceholder => L.F("How to play {0} into {1}…", Name, _row.Name);

    [ObservableProperty] private string _placeText = "";
    [ObservableProperty] private bool _canMoveUp;
    [ObservableProperty] private bool _canMoveDown;

    internal void SetPlace(int index, int count)
    {
        PlaceText = (index + 1).ToString(L.Culture);
        CanMoveUp = index > 0;
        CanMoveDown = index < count - 1;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWinRate))]
    private string _winRateText = "";

    [ObservableProperty] private IBrush _winRateBrush = Palette.Hex(Palette.Muted);
    [ObservableProperty] private string _winRateTip = "";

    public bool HasWinRate => WinRateText.Length > 0;

    internal void Refresh()
    {
        if (_owner.Meta?.Versus(Champion.Id, _owner.Role, _row.Enemy.Id) is { } v)
        {
            WinRateText = MetaFormat.Percent(v.WinRate);
            WinRateBrush = MetaFormat.Brush(v.WinRate);
            WinRateTip = L.F("OP.GG Emerald+: {0} wins {1} against {2} in {3} ({4} games).", Name, MetaFormat.Percent(v.WinRate), _row.Name,
                _owner.Role.DisplayName(), v.Games.ToString("N0", L.Culture));
        }
        else
        {
            WinRateText = "";
            WinRateTip = "";
        }
        RefreshRecord();
    }

    /// <summary>riot-match-history: your record with this pair (none here).</summary>
    partial void RefreshRecord();

    [RelayCommand]
    private Task MoveUpAsync() => _owner.MoveAsync(_row, this, -1);

    [RelayCommand]
    private Task MoveDownAsync() => _owner.MoveAsync(_row, this, 1);

    [RelayCommand]
    private Task RemoveAsync() => _owner.RemoveAsync(_row, this);

    [RelayCommand]
    private void Open() => _owner.Open(Champion);

    [RelayCommand]
    private void OpenMatchup() => _owner.OpenMatchup(Champion.Id, _row.Enemy.Id);
}

/// <summary>A champion OP.GG sees beating the enemy, to add with one tap.</summary>
public sealed partial class CounterSuggestionViewModel(CounterEnemyViewModel row, CounterSuggestion suggestion, ChampionInfo champion, string iconUrl)
{
    public string Name => champion.Name;
    public string IconUrl { get; } = iconUrl;
    public string WinRateText => MetaFormat.Percent(suggestion.WinRate);
    public IBrush WinRateBrush => MetaFormat.Brush(suggestion.WinRate);
    public bool InRoster => suggestion.InRoster;
    public string Tip => L.F("Add {0}: OP.GG Emerald+ win rate {1} against {2} ({3} games).", Name, WinRateText, row.Name, suggestion.Games.ToString("N0", L.Culture))
                         + (InRoster ? L.T(" In your roster for this role.") : "");

    [RelayCommand]
    private Task AddAsync() => row.AddAsync(champion.Id);
}
