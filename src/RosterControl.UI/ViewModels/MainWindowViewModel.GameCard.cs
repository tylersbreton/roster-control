using Avalonia.Controls;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.UI.Controls;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Sharing one game as a picture (<see cref="GameCardImage"/>): from an opened game in Match history, a post-game
/// notification, or the last game on Rank and Insights. A preview first, with the choice of showing your Riot ID
/// (off unless turned on; remembered).
/// </summary>
public sealed partial class MainWindowViewModel
{
    internal const string GameCardRiotIdKey = "gameCard.riotId";

    /// <summary>The share-a-game preview, when open.</summary>
    [ObservableProperty]
    private GameCardViewModel? _gameCard;

    /// <summary>Renders a picture off-screen at twice its size; set by the main view (it holds the hidden host).</summary>
    public Func<Control, Task<RenderTargetBitmap>>? RenderImage { get; set; }

    /// <summary>The card for one of the player's games, or null when it isn't in their history.</summary>
    public GameCardInfo? GameCardFor(string matchId)
    {
        if (RiotAccount is not { } account || RiotHistory.Matches.FirstOrDefault(m => m.Id == matchId) is not { } match) return null;
        return GameCardFor(match, account.Puuid);
    }

    private GameCardInfo? GameCardFor(RiotMatch match, string puuid)
    {
        var byKey = Game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
        return GameCardInfo.For(Game, match, puuid, byKey, LpByMatch().GetValueOrDefault(match.Id));
    }

    private (RiotHistory History, GameDataSnapshot Game, LastGameSummary? Summary)? _lastGame;

    /// <summary>The player's newest game (any queue), shown with a Share button on Rank and Insights.</summary>
    public LastGameSummary? LastGame
    {
        get
        {
            if (_lastGame is { } cached && ReferenceEquals(cached.History, RiotHistory) && ReferenceEquals(cached.Game, Game)) return cached.Summary;
            LastGameSummary? summary = null;
            if (RiotAccount is { } account && RiotHistory.Matches.Where(m => m.Player(account.Puuid) is not null).MaxBy(m => m.Start) is { } match
                && GameCardFor(match, account.Puuid) is { } card)
                summary = new LastGameSummary(card);
            _lastGame = (RiotHistory, Game, summary);
            return summary;
        }
    }

    public bool HasLastGame => LastGame is not null;

    private void OnLastGameMaybeChanged()
    {
        OnPropertyChanged(nameof(LastGame));
        OnPropertyChanged(nameof(HasLastGame));
    }

    [RelayCommand]
    private async Task OpenLastGameAsync()
    {
        if (LastGame is not { } last) return;
        await NavigateAsync(Section.Games);
        Games?.ShowMatch(last.MatchId);
    }

    /// <summary>Opens a game in Match history; Back returns to the page it was opened from.</summary>
    public async Task OpenGameAsync(string matchId)
    {
        if (Games is null || _game is null) return;
        if (CurrentPage is not null && !ReferenceEquals(CurrentPage, Games)) _history.Push((CurrentSection, CurrentPage));
        await NavigateAsync(Section.Games, pushHistory: true);
        CanGoBack = _history.Count > 0;
        Games.ShowMatch(matchId);
    }

    /// <summary>Opens the preview for a game.</summary>
    [RelayCommand]
    public void ShareGame(string? matchId)
    {
        if (matchId is null) return;
        if (GameCardFor(matchId) is not { } card)
        {
            ShowToast(L.T("That game isn't in your match history any more."), ToastKind.Warning);
            return;
        }
        IsNotificationsOpen = false;
        GameCard = new GameCardViewModel(this, card, _preferences.Get(GameCardRiotIdKey, false));
    }

    [RelayCommand]
    private void ShareLastGame() => ShareGame(LastGame?.MatchId);

    [RelayCommand]
    private void ShareNotificationGame(NotificationViewModel notification) => ShareGame(notification.Stored.MatchId);

    internal void SaveGameCardRiotId(bool show) => _preferences.Set(GameCardRiotIdKey, show);

    /// <summary>Renders the card and saves it (desktop) or opens the share sheet (touch).</summary>
    internal async Task SaveGameCardAsync(GameCardViewModel card)
    {
        if (RenderImage is not { } render) return;
        try
        {
            card.IsBusy = true;
            using var bitmap = await render(GameCardImage.Build(card.Card));
            var when = card.Card.Match.StartedAt.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var name = string.Concat(L.F("Game card - {0}.png", card.Card.Me.ChampionName + " " + when).Split(Path.GetInvalidFileNameChars()));
            var saved = await SaveFileAsync(L.T("Save game image"), name, "png", L.T("PNG image"), path =>
            {
                bitmap.Save(path, new PngBitmapEncoderOptions());
                return Task.CompletedTask;
            });
            if (saved is null) return;
            GameCard = null;
            if (saved.Path is { } savedPath)
                ShowToast(L.F("Saved {0}", saved.Name), ToastKind.Success, L.T("Open"), () =>
                {
                    Launcher.OpenFile(savedPath);
                    return Task.CompletedTask;
                });
            else
                ShowToast(L.F("Shared {0}", saved.Name), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Game card export failed");
            ShowToast(L.T("Couldn't save the image: ") + ex.Message, ToastKind.Error);
        }
        finally
        {
            card.IsBusy = false;
        }
    }
}

/// <summary>The newest game in one line: champion, result, KDA, the LP it was worth, when and the queue.</summary>
public sealed class LastGameSummary(GameCardInfo card)
{
    public string MatchId => card.Match.Id;
    public string? ChampionIconUrl => card.Me.ChampionIconUrl;
    public string ChampionName => card.Me.ChampionName;
    public string ResultText => card.Match.Remake ? L.T("Remake") : card.Me.Player.Win ? L.T("Victory") : L.T("Defeat");
    public Avalonia.Media.IBrush ResultBrush => Palette.Hex(card.Match.Remake ? Palette.Muted : card.Me.Player.Win ? Palette.Good : Palette.Bad);
    public string KdaText => card.Me.KdaText;
    public bool HasLp => card.Lp is not null;
    public string LpText => card.Lp is { } lp ? PlayerStatsFormat.LpChange(lp.Change, lp.Estimated) : "";
    public Avalonia.Media.IBrush LpBrush => Palette.Hex(card.Lp is { Change: > 0 } ? Palette.Good : card.Lp is { Change: < 0 } ? Palette.Bad : Palette.Muted);

    public string DetailText
    {
        get
        {
            var at = card.Match.StartedAt.ToLocalTime();
            var days = (DateTimeOffset.Now.Date - at.Date).Days;
            var time = at.ToString("t", L.Culture);
            var when = days switch
            {
                0 => L.F("Today {0}", time),
                1 => L.F("Yesterday {0}", time),
                _ => L.MonthDay(at.DateTime) + " " + time,
            };
            return when + " · " + GameCardImage.QueueText(card.Match.Queue);
        }
    }
}

/// <summary>The share-a-game preview: the card as it will look, the Riot ID switch, and Save (or Share on touch).</summary>
public sealed partial class GameCardViewModel(MainWindowViewModel main, GameCardInfo card, bool showRiotId) : ObservableObject
{
    private readonly GameCardInfo _card = card;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Card))]
    private bool _showRiotId = showRiotId;

    partial void OnShowRiotIdChanged(bool value) => main.SaveGameCardRiotId(value);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isBusy;

    public GameCardInfo Card => _card with { ShowRiotId = ShowRiotId };

    public string SaveText => DeviceInfo.IsTouch ? L.T("Share") : L.T("Save image");
    public string SaveIcon => DeviceInfo.IsTouch ? "share-2" : "image";

    private bool CanSave => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync() => main.SaveGameCardAsync(this);

    [RelayCommand]
    private void Close() => main.GameCard = null;
}
