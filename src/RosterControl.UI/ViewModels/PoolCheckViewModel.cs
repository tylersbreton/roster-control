using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The pool check for one role group: the enemies commonly played in the role that none of your champions there beat
/// (by your matchup notes, else OP.GG's win rates), most picked first, with your closest answer and who beats them.
/// </summary>
public sealed partial class PoolCheckViewModel : ObservableObject
{
    private readonly RostersViewModel _owner;
    private readonly RosterGroupViewModel _group;
    private readonly MetaIndex _meta;
    private readonly IReadOnlyList<Matchup> _matchups;
    private readonly bool _hasPicks;

    public PoolCheckViewModel(RostersViewModel owner, RosterGroupViewModel group, Position role, MetaIndex meta, IReadOnlyList<Matchup> matchups)
    {
        _owner = owner;
        _group = group;
        Role = role;
        _meta = meta;
        _matchups = matchups;
        _hasPicks = group.Entries.Any(e => PoolCheck.CountsByDefault(e.Priority));
        // A group of only Pocket/Learning champions: count them all rather than show nothing.
        _includeAll = !_hasPicks;
        Update();
    }

    public Position Role { get; }
    public string Title => L.F("Pool check · {0}", _group.Name);
    public string SourceText => MetaFormat.Source(_meta) + $" · {Role.DisplayName()}";

    /// <summary>Count Pocket and Learning champions too (by default only Mains and Secondaries).</summary>
    [ObservableProperty]
    private bool _includeAll;

    public bool CanChooseScope => _hasPicks;

    partial void OnIncludeAllChanged(bool value) => Update();

    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private IReadOnlyList<PoolCheckRowViewModel> _gaps = [];
    [ObservableProperty] private IReadOnlyList<PoolCheckRowViewModel> _covered = [];
    public bool HasGaps => Gaps.Count > 0;
    public bool HasCovered => Covered.Count > 0;
    public string CoveredTitle => L.F("BEATEN BY YOUR POOL  {0}", Covered.Count);
    public string GapsTitle => L.F("NO ANSWER  {0}", Gaps.Count);

    partial void OnGapsChanged(IReadOnlyList<PoolCheckRowViewModel> value)
    {
        OnPropertyChanged(nameof(HasGaps));
        OnPropertyChanged(nameof(GapsTitle));
    }

    partial void OnCoveredChanged(IReadOnlyList<PoolCheckRowViewModel> value)
    {
        OnPropertyChanged(nameof(HasCovered));
        OnPropertyChanged(nameof(CoveredTitle));
    }

    private void Update()
    {
        var game = _owner.Game;
        var entries = _group.Entries
            .Where(e => IncludeAll || PoolCheck.CountsByDefault(e.Priority))
            .Select(e => new RosterEntry { Id = e.Id, ChampionId = e.ChampionId, Priority = e.Priority, Proficiency = e.Proficiency })
            .ToList();
        var rows = PoolCheck.Run(_meta, Role, entries, _matchups)
            .Where(r => game.Champion(r.Enemy.Champion) is not null)
            .Select(r => new PoolCheckRowViewModel(r, game, BeatenBy(r.Enemy.Champion)))
            .ToList();
        Gaps = rows.Where(r => !r.Row.Covered).ToList();
        Covered = rows.Where(r => r.Row.Covered).ToList();
        var who = IncludeAll ? L.T("Your champions") : L.T("Your Mains and Secondaries");
        Summary = entries.Count == 0
            ? L.T("This group has no champions to check yet.")
            : L.F("{0} in {1} beat {2} of the {3} champions OP.GG publishes {4} stats for", who, _group.Name, Covered.Count, rows.Count, Role.DisplayName()) +
              (Gaps.Count == 0 ? L.T(" — every one.") : L.F("; {0} have no answer. Most picked first.", Gaps.Count));
    }

    /// <summary>The champions with the best record against the enemy in the role (from its list: its worst matchups).</summary>
    private IReadOnlyList<string> BeatenBy(string enemy) =>
        _meta.Matchups(enemy, Role)
            .Where(m => m.WinRate < 0.5 && _owner.Game.Champion(m.Opponent) is not null)
            .OrderBy(m => m.WinRate)
            .Take(3)
            .Select(m => $"{_owner.Game.Champion(m.Opponent)!.Name} {MetaFormat.Percent(1 - m.WinRate)}")
            .ToList();

    /// <summary>Opens the enemy's Meta tab in this role: its "Countered by" list is every champion that beats it.</summary>
    [RelayCommand]
    private void OpenEnemy(PoolCheckRowViewModel row)
    {
        _owner.Shell.Preferences.Set("meta.role." + row.EnemyId, Role);
        _owner.PoolCheck = null;
        _owner.Shell.OpenChampion(row.EnemyId, ChampionTab.Meta);
    }

    [RelayCommand]
    private void Close() => _owner.PoolCheck = null;
}

/// <summary>One enemy in the pool check.</summary>
public sealed class PoolCheckRowViewModel
{
    public PoolCheckRowViewModel(PoolCheckRow row, GameDataSnapshot game, IReadOnlyList<string> beatenBy)
    {
        Row = row;
        var enemy = game.Champion(row.Enemy.Champion)!;
        EnemyId = enemy.Id;
        EnemyName = enemy.Name;
        EnemyIconUrl = AssetUrls.ChampionSquare(game.Version, enemy.ImageFile);
        if (row.Best is { } best && game.Champion(best.Entry.ChampionId) is { } answer)
        {
            BestIconUrl = AssetUrls.ChampionSquare(game.Version, answer.ImageFile);
            BestText = answer.Name + (best.Note is { } note
                ? note.Favorable ? L.T(" · your note: good") : L.T(" · your note: weak")
                : best.WinRate is { } w ? " " + MetaFormat.Percent(w) : "");
            BestBrush = best.Note is { } n ? Palette.Hex(n.Favorable ? Palette.Good : Palette.Bad) : MetaFormat.Brush(best.WinRate ?? 0.5);
        }
        else
        {
            BestText = L.T("No numbers for your champions");
            BestBrush = Palette.Hex(Palette.Muted);
        }
        BeatenByText = beatenBy.Count > 0 ? L.T("Beaten by ") + string.Join(", ", beatenBy) : "";
        PickText = row.Enemy.PickRate is { } p ? MetaFormat.Percent(p) + " pick" : "";
    }

    public PoolCheckRow Row { get; }
    public string EnemyId { get; }
    public string EnemyName { get; }
    public string EnemyIconUrl { get; }
    public string? BestIconUrl { get; }
    public bool HasBest => BestIconUrl is not null;
    public string BestText { get; }
    public IBrush BestBrush { get; }
    public string BeatenByText { get; }
    public bool HasBeatenBy => BeatenByText.Length > 0;
    public string PickText { get; }
    public string Tooltip => L.F("{0}: {1}", EnemyName, PickText) + (HasBeatenBy ? L.F("\n{0} (OP.GG)", BeatenByText) : "") + L.F("\nYour best answer: {0}\nClick to open {1}'s Meta tab.", BestText, EnemyName);
}
