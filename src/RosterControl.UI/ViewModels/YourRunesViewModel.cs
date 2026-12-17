using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Champion page → Builds → Runes: what each rune did itself in the player's games on the champion (Settings → Riot
/// account), as the post-game Runes tab counts it: per game and per minute of those games, with how often they took it
/// and their win rate. Summoner's Rift and ARAM apart; folds to its title (remembered).
/// </summary>
public sealed partial class YourRunesViewModel : ObservableObject
{
    private const string OpenKey = "champion.runes.open";
    private const string AramKey = "champion.runes.aram";
    private readonly IShell _shell;
    private readonly ChampionInfo _champion;
    private RunePageData? _page;
    private IReadOnlyList<RuneAverage> _rift = [], _aram = [];

    public YourRunesViewModel(IShell shell, ChampionInfo champion)
    {
        _shell = shell;
        _champion = champion;
        _isOpen = shell.Preferences.Get(OpenKey, true);
        _isAram = shell.Preferences.Get(AramKey, false);
        Refresh();
    }

    public string Title => L.F("YOUR RUNES ON {0}", _champion.Name.ToUpper(L.Culture));

    [ObservableProperty]
    private bool _isOpen;

    partial void OnIsOpenChanged(bool value) => _shell.Preferences.Set(OpenKey, value);

    [RelayCommand]
    private void ToggleOpen() => IsOpen = !IsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRift))]
    private bool _isAram;

    public bool IsRift { get => !IsAram; set { if (value) IsAram = false; } }

    partial void OnIsAramChanged(bool value)
    {
        _shell.Preferences.Set(AramKey, value);
        Show();
    }

    /// <summary>Games with runes' numbers in either mode: the section shows only then.</summary>
    [ObservableProperty]
    private bool _hasGames;

    /// <summary>Both modes have games: the Rift / ARAM switch shows.</summary>
    [ObservableProperty]
    private bool _hasBothModes;

    [ObservableProperty]
    private IReadOnlyList<YourRuneViewModel> _runes = [];

    [ObservableProperty]
    private string _caption = "";

    /// <summary>Recomputes from the player's games (after a refresh, or when the champion page opens).</summary>
    public void Refresh()
    {
        if (_shell.PlayerStats?.History is { } history)
        {
            _rift = RuneStats.Averages(history, _champion.Key, RiotGameMode.Rift, _shell.Game);
            _aram = RuneStats.Averages(history, _champion.Key, RiotGameMode.Aram, _shell.Game);
        }
        else _rift = _aram = [];
        HasGames = _rift.Count > 0 || _aram.Count > 0;
        HasBothModes = _rift.Count > 0 && _aram.Count > 0;
        // Only one mode played: show that one, whatever was picked last.
        if (_rift.Count == 0 && _aram.Count > 0 && !IsAram) IsAram = true;
        else if (_aram.Count == 0 && _rift.Count > 0 && IsAram) IsAram = false;
        else Show();
    }

    /// <summary>Marks the runes on the build's page (the one being edited).</summary>
    public void MarkBuild(RunePageData? page)
    {
        _page = page;
        foreach (var r in Runes) r.IsInBuild = InPage(r.Rune);
    }

    private bool InPage(int rune) => _page is { } p && (p.PrimaryPerks.Contains(rune) || p.SubPerks.Contains(rune));

    private void Show()
    {
        var shown = IsAram ? _aram : _rift;
        var game = _shell.Game;
        Runes = shown.Select(a => new YourRuneViewModel(game, a) { IsInBuild = InPage(a.Rune) }).ToList();
        // Every game has one keystone, so the keystones' games add up to the games counted.
        var games = shown.Where(a => game.Rune(a.Rune)?.Row == 0).Sum(a => a.Games);
        var waiting = Waiting(IsAram ? RiotGameMode.Aram : RiotGameMode.Rift);
        Caption = (IsAram
                ? L.P("What each rune did itself in your {0} ARAM game on {1}, as the post-game Runes tab counts it.", "What each rune did itself in your {0} ARAM games on {1}, as the post-game Runes tab counts it.", games, _champion.Name)
                : L.P("What each rune did itself in your {0} Summoner's Rift game on {1}, as the post-game Runes tab counts it.", "What each rune did itself in your {0} Summoner's Rift games on {1}, as the post-game Runes tab counts it.", games, _champion.Name))
            + " " + L.T("Riot gives a game's total only, so these are per game and per minute of the game, not by when it happened.")
            + (waiting > 0 ? " " + L.P("{0} older game is still being updated with its runes' numbers.", "{0} older games are still being updated with their runes' numbers.", waiting) : "");
    }

    /// <summary>The player's games on the champion saved before runes' numbers (format 6), not updated yet.</summary>
    private int Waiting(RiotGameMode mode)
    {
        if (_shell.PlayerStats?.History is not { Account.Puuid: { } puuid } history) return 0;
        return history.Matches.Count(m => !m.Remake && RiotQueues.ModeOf(m.Queue) == mode
            && m.Player(puuid) is { } me && me.Champion == _champion.Key && me.Runes is { Vars: null });
    }
}

/// <summary>One rune in "Your runes": icon, name, games and win rate, and each of its numbers per game and per minute.</summary>
public sealed partial class YourRuneViewModel : ObservableObject
{
    public YourRuneViewModel(GameDataSnapshot game, RuneAverage average)
    {
        Rune = average.Rune;
        var rune = game.Rune(average.Rune);
        Name = rune?.Name ?? "";
        IconUrl = rune is null ? null : AssetUrls.Rune(rune.IconPath);
        IsKeystone = rune?.Row == 0;
        GamesText = L.P("{0} game", "{0} games", average.Games) + " · " + PlayerStatsFormat.Percent(average.WinRate);
        WinRateBrush = PlayerStatsFormat.Brush(average.WinRate);
        Lines = average.Lines.Select(a => new YourRuneLineViewModel(
            a.Line.Label,
            a.Line.Kind == RuneStatKind.Text ? RuneStats.Format(a.Line, a.MeanVars, L.Culture) : RuneStats.FormatValue(a.Line, a.PerGame, L.Culture),
            a.PerMinute is { } m && m >= 1 ? L.F("{0} a minute", RuneStats.Number(m, L.Culture)) : "")).ToList();
        Tip = L.F("{0}: {1} with it, {2} won", Name, L.P("{0} game", "{0} games", average.Games), PlayerStatsFormat.Percent(average.WinRate));
    }

    public int Rune { get; }
    public string Name { get; }
    public string? IconUrl { get; }
    public bool IsKeystone { get; }
    public double IconSize => IsKeystone ? 30 : 24;
    public string GamesText { get; }
    public IBrush WinRateBrush { get; }
    public string Tip { get; }
    public IReadOnlyList<YourRuneLineViewModel> Lines { get; }
    public bool HasLines => Lines.Count > 0;

    /// <summary>On the rune page being edited.</summary>
    [ObservableProperty]
    private bool _isInBuild;
}

/// <summary>"Total Damage Dealt · 1,840 · 72 a minute"</summary>
public sealed record YourRuneLineViewModel(string Label, string PerGameText, string PerMinuteText)
{
    public bool HasPerMinute => PerMinuteText.Length > 0;
}
