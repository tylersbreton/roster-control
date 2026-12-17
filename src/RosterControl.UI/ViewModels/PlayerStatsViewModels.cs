using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>Texts for the player's own records (Settings → Riot account).</summary>
public static class PlayerStatsFormat
{
    /// <summary>"+18 LP", or "+21 LP*" when it's an estimate (the game was part of a change covering several).</summary>
    public static string LpChange(int change, bool estimated) =>
        (change > 0 ? "+" : change < 0 ? "−" : "±") + Math.Abs(change).ToString(L.Culture) + " LP" + (estimated ? "*" : "");

    /// <summary>"7W 5L"</summary>
    public static string Record(int wins, int losses) => L.F("{0}W {1}L", wins, losses);

    /// <summary>A win rate in whole percent ("58%"): a player's own games are too few for decimals.</summary>
    public static string Percent(double rate) => double.IsNaN(rate) ? "—" : (rate * 100).ToString("0", L.Culture) + "%";

    /// <summary>"12 games · 7W 5L · 58% · 3.1 KDA"</summary>
    public static string Line(PlayerChampionStats s) => L.F("{0} · {1} · {2} · {3} KDA",
        L.P("{0} game", "{0} games", s.Games), Record(s.Wins, s.Losses), Percent(s.WinRate), s.Kda.ToString("0.0", L.Culture));

    /// <summary>Green from 55%, red at 45% or less (with only the player's own games, a wider middle than OP.GG's).</summary>
    public static IBrush Brush(double rate) => Palette.Hex(double.IsNaN(rate) ? Palette.Muted : rate >= 0.55 ? Palette.Good : rate <= 0.45 ? Palette.Bad : Palette.Muted);

    public static string Mastery(RiotMastery m) => L.F("Mastery {0} · {1} points", m.Level, m.Points.ToString("N0", L.Culture));

    /// <summary>
    /// The Draft's line under one of your options: "You: 8W 4L in Middle · 3W 1L vs Zed" (the lane part when the opponent
    /// is known and you've played that matchup). Empty without games.
    /// </summary>
    public static string DraftLine(PlayerStatsIndex? stats, string championId, Position role, ChampionInfo? lane)
    {
        if (stats is null) return "";
        var parts = new List<string>();
        if (stats.Champion(championId, role) is { } s) parts.Add(L.F("{0} in {1}", Record(s.Wins, s.Losses), role.DisplayName()));
        if (lane is not null && stats.Versus(championId, lane.Id, role) is { } v) parts.Add(L.F("{0} vs {1}", Record(v.Wins, v.Losses), lane.Name));
        return parts.Count == 0 ? "" : L.F("You: {0}", string.Join(" · ", parts));
    }

    /// <summary>
    /// Counter Picks' line under a champion: your record with it against the selected enemies ("You: 3W 1L vs these")
    /// and, for the tooltip, each enemy's. Empty without games against them.
    /// </summary>
    public static (string Text, string Tip) VersusLine(PlayerStatsIndex? stats, string championId, IEnumerable<ChampionInfo> enemies, Position? role)
    {
        if (stats is null) return ("", "");
        int wins = 0, losses = 0;
        var lines = new List<string>();
        foreach (var enemy in enemies)
        {
            if (stats.Versus(championId, enemy.Id, role) is not { } v) continue;
            wins += v.Wins;
            losses += v.Losses;
            lines.Add(L.F("vs {0}: {1}", enemy.Name, Record(v.Wins, v.Losses)));
        }
        return lines.Count == 0 ? ("", "")
            : (L.F("You: {0} vs these", Record(wins, losses)), L.T("Your Summoner's Rift games in lane against them:") + "\n" + string.Join("\n", lines));
    }
}

/// <summary>The player's record with one champion against a lane opponent (champion page → Matchups).</summary>
public sealed partial class PlayerVersusViewModel(IShell shell, ChampionInfo opponent, PlayerVersus versus) : ObservableObject
{
    public ChampionInfo Opponent { get; } = opponent;
    public string Name => Opponent.Name;
    public string IconUrl { get; } = AssetUrls.ChampionSquare(shell.Game.Version, opponent.ImageFile);
    public string RoleIconUrl { get; } = AssetUrls.PositionIcon(versus.Role);
    public string RecordText { get; } = PlayerStatsFormat.Record(versus.Wins, versus.Losses);
    public string WinRateText { get; } = PlayerStatsFormat.Percent((double)versus.Wins / versus.Games);
    public IBrush WinRateBrush { get; } = PlayerStatsFormat.Brush((double)versus.Wins / versus.Games);
    public string Tip { get; } = L.F("Your games against {0} in {1}: {2}", opponent.Name, versus.Role.DisplayName(), PlayerStatsFormat.Record(versus.Wins, versus.Losses));

    [RelayCommand]
    private void Open() => shell.OpenChampion(Opponent.Id, ChampionTab.Matchups);
}

/// <summary>The champion page's "Your games": the player's record on this champion, Rift and ARAM apart, and mastery.</summary>
public sealed partial class ChampionDetailViewModel : IPlayerStatsPage
{
    public bool HasPlayerStats => _shell.PlayerStats is { } s && (s.Champion(Champion.Id) is not null || s.Champion(Champion.Id, RiotGameMode.Aram) is not null || s.Mastery(Champion.Id) is not null);
    public bool HasRiftStats => RiftStats is not null;
    public bool HasAramStats => AramStats is not null;
    public bool HasMastery => _shell.PlayerStats?.Mastery(Champion.Id) is not null;
    private PlayerChampionStats? RiftStats => _shell.PlayerStats?.Champion(Champion.Id);
    private PlayerChampionStats? AramStats => _shell.PlayerStats?.Champion(Champion.Id, RiotGameMode.Aram);

    public string RiftText => RiftStats is { } s ? PlayerStatsFormat.Line(s) : "";
    public IBrush RiftBrush => PlayerStatsFormat.Brush(RiftStats?.WinRate ?? double.NaN);
    public string AramText => AramStats is { } s ? PlayerStatsFormat.Line(s) : "";
    public string MasteryText => _shell.PlayerStats?.Mastery(Champion.Id) is { } m ? PlayerStatsFormat.Mastery(m) : "";

    public void OnPlayerStatsChanged()
    {
        foreach (var name in new[] { nameof(HasPlayerStats), nameof(HasRiftStats), nameof(HasAramStats), nameof(HasMastery), nameof(RiftText), nameof(RiftBrush), nameof(AramText), nameof(MasteryText), nameof(PlayedBuilds), nameof(HasPlayedBuilds) })
            OnPropertyChanged(name);
        Matchups.OnPlayerStatsChanged();
        Meta.UpdateYourGames();
        _yourRunes?.Refresh();
    }

    private YourRunesViewModel? _yourRunes;

    /// <summary>Builds → Runes: what each rune did itself in the player's games on the champion.</summary>
    public YourRunesViewModel YourRunes
    {
        get
        {
            if (_yourRunes is not null) return _yourRunes;
            _yourRunes = new YourRunesViewModel(_shell, Champion);
            _yourRunes.MarkBuild(SelectedBuild?.Model.Runes);
            return _yourRunes;
        }
    }

    /// <summary>Builds tab → "From your games": what the player actually built on the champion, most played first.</summary>
    public IReadOnlyList<PlayedBuildViewModel> PlayedBuilds
    {
        get
        {
            if (_shell.PlayerStats?.History is not { } history) return [];
            var game = _shell.Game;
            return Core.Rules.PlayedBuilds.For(history, Champion.Key, null, key => game.Item(key.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                .Take(5).Select(b => new PlayedBuildViewModel(this, game, b)).ToList();
        }
    }

    public bool HasPlayedBuilds => PlayedBuilds.Count > 0;

    /// <summary>Saves a build the player played as one of the champion's builds, and opens it.</summary>
    internal async Task SavePlayedBuildAsync(Core.Rules.PlayedBuild played)
    {
        var game = _shell.Game;
        var build = Core.Rules.PlayedBuilds.ToBuild(played, Champion.Id,
            L.F("From your games ({0})", PlayerStatsFormat.Record(played.Wins, played.Games - played.Wins)), game.Version, key => game.SpellByKey(key)?.Id);
        build.Id = await _shell.Repository.SaveBuildAsync(build);
        var vm = Track(new BuildViewModel(_shell, build));
        Builds.Add(vm);
        SelectedBuild = vm;
        NotifyBuilds();
        _shell.MarkDirty();
        _shell.ShowToast(L.T("Saved as a build: change its name or add a skill order whenever you like."), ToastKind.Success);
    }
}

/// <summary>One build the player played: items, keystone and secondary tree, spells, record; Save makes it a build.</summary>
public sealed partial class PlayedBuildViewModel
{
    private readonly ChampionDetailViewModel _owner;

    public PlayedBuildViewModel(ChampionDetailViewModel owner, GameDataSnapshot game, Core.Rules.PlayedBuild played)
    {
        _owner = owner;
        Played = played;
        Items = played.Items.Select(id => game.Item(id.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } item
            ? new GameIconViewModel(AssetUrls.Item(game.Version, item.Id), item.Name) : new GameIconViewModel(null, "")).ToList();
        var keystone = played.Runes.Perks.Count > 0 ? game.Rune(played.Runes.Perks[0]) : null;
        KeystoneIconUrl = keystone is null ? null : AssetUrls.Rune(keystone.IconPath);
        KeystoneName = keystone?.Name ?? "";
        var tree = game.Tree(played.Runes.Secondary);
        TreeIconUrl = tree is null ? null : AssetUrls.Rune(tree.IconPath);
        RecordText = PlayerStatsFormat.Record(played.Wins, played.Games - played.Wins) + " · " + PlayerStatsFormat.Percent(played.WinRate);
        RecordBrush = PlayerStatsFormat.Brush(played.WinRate);
        RoleIconUrl = played.Role is { } r ? AssetUrls.PositionIcon(r) : null;
    }

    public Core.Rules.PlayedBuild Played { get; }
    public IReadOnlyList<GameIconViewModel> Items { get; }
    public string? KeystoneIconUrl { get; }
    public string KeystoneName { get; }
    public string? TreeIconUrl { get; }
    public string RecordText { get; }
    public IBrush RecordBrush { get; }
    public string? RoleIconUrl { get; }
    public bool HasRole => RoleIconUrl is not null;

    [RelayCommand]
    private Task Save() => _owner.SavePlayedBuildAsync(Played);
}

/// <summary>Champion page → Matchups: lane opponents from the player's own games.</summary>
public sealed partial class MatchupsViewModel
{
    public ObservableCollection<PlayerVersusViewModel> PlayerVersus { get; } = [];

    [ObservableProperty]
    private bool _hasPlayerVersus;

    /// <summary>"From your games" heading with the count of games behind it.</summary>
    [ObservableProperty]
    private string _playerVersusText = "";

    public void OnPlayerStatsChanged()
    {
        PlayerVersus.Clear();
        var stats = _shell.PlayerStats;
        foreach (var v in stats?.Versus(_champion.Id) ?? [])
        {
            if (SelectedRole is { } role && v.Role != role) continue;
            if (_shell.Game.Champion(v.Opponent) is { } opponent) PlayerVersus.Add(new PlayerVersusViewModel(_shell, opponent, v));
        }
        HasPlayerVersus = PlayerVersus.Count > 0;
        var games = stats?.Versus(_champion.Id).Where(v => SelectedRole is not { } r || v.Role == r).Sum(v => v.Games) ?? 0;
        PlayerVersusText = L.P("From your {0} game on Summoner's Rift", "From your {0} games on Summoner's Rift", games);
    }
}
