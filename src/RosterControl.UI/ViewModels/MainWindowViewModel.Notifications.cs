using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RosterControl.UI.ViewModels;

public enum NotificationKind
{
    /// <summary>A post-game summary (<see cref="Core.Rules.GameRecaps"/>); opens the game.</summary>
    PostGame,
    /// <summary>Games found after time away, in one line; opens Match history.</summary>
    Rollup,
    /// <summary>A promotion, demotion or first rank; opens Rank.</summary>
    Rank,
    /// <summary>A new patch to load.</summary>
    Patch,
    /// <summary>An app update downloaded and ready.</summary>
    Update,
    /// <summary>A Riot refresh that failed; opens Settings → Riot account.</summary>
    Riot,
}

/// <summary>A notification as saved (preferences "notifications"), in the language it was made in.</summary>
public sealed record StoredNotification(string Id, NotificationKind Kind, DateTimeOffset At, string Title, string Text,
    string? MatchId = null, bool? Win = null, bool Read = false);

/// <summary>
/// The notifications area: the bell in the title bar opens a list of what happened while you weren't looking: post-game
/// summaries, rank changes, a new patch, an app update, a Riot refresh that failed. Kept on the device (the newest
/// <see cref="MaxNotifications"/>); opening the list and closing it again marks them read.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string NotificationsKey = "notifications";
    internal const int MaxNotifications = 200;

    public ObservableCollection<NotificationViewModel> Notifications { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnreadNotifications), nameof(UnreadNotificationsText))]
    private int _unreadNotifications;

    [ObservableProperty]
    private bool _isNotificationsOpen;

    public bool HasUnreadNotifications => UnreadNotifications > 0;
    public string UnreadNotificationsText => UnreadNotifications > 9 ? "9+" : UnreadNotifications.ToString(L.Culture);
    public bool HasNotifications => Notifications.Count > 0;

    private void InitNotifications()
    {
        foreach (var n in _preferences.Get(NotificationsKey, new List<StoredNotification>()).OrderByDescending(n => n.At).Take(MaxNotifications))
            Notifications.Add(new NotificationViewModel(n));
        CountUnread();
    }

    private void CountUnread()
    {
        UnreadNotifications = Notifications.Count(n => !n.IsRead);
        OnPropertyChanged(nameof(HasNotifications));
    }

    private void SaveNotifications() =>
        _preferences.Set(NotificationsKey, Notifications.Select(n => n.Stored with { Read = n.IsRead }).ToList());

    /// <summary>
    /// Adds a notification at the top (and a toast, unless the caller already showed one). A game's summary is added
    /// once, and the same Riot error at most once a day.
    /// </summary>
    public void Notify(NotificationKind kind, string title, string text, string? matchId = null, bool? win = null, bool toast = true, DateTimeOffset? at = null)
    {
        // The same Riot error on every hourly check (an expired key overnight) is noted once a day.
        if (kind == NotificationKind.Riot && Notifications.Any(n => n.Stored.Kind == kind && n.Stored.Text == text &&
                (!n.IsRead || DateTimeOffset.UtcNow - n.Stored.At < TimeSpan.FromDays(1)))) return;
        if (matchId is not null && Notifications.Any(n => n.Stored.MatchId == matchId && n.Stored.Kind == kind)) return;
        var stored = new StoredNotification(Guid.NewGuid().ToString("N"), kind, at ?? DateTimeOffset.UtcNow, title, text, matchId, win);
        Notifications.Insert(0, new NotificationViewModel(stored));
        while (Notifications.Count > MaxNotifications) Notifications.RemoveAt(Notifications.Count - 1);
        CountUnread();
        SaveNotifications();
        if (toast)
        {
            var toastKind = kind switch
            {
                NotificationKind.PostGame => win == true ? ToastKind.Success : ToastKind.Info,
                NotificationKind.Riot => ToastKind.Warning,
                _ => ToastKind.Info,
            };
            ShowToast(title + " · " + text, toastKind);
        }
    }

    [RelayCommand]
    private void ToggleNotifications()
    {
        if (IsNotificationsOpen) CloseNotifications();
        else
        {
            IsMoreOpen = false;
            IsNotificationsOpen = true;
        }
    }

    /// <summary>Closing the list marks what was in it read.</summary>
    [RelayCommand]
    private void CloseNotifications()
    {
        if (!IsNotificationsOpen) return;
        IsNotificationsOpen = false;
        MarkNotificationsRead();
    }

    public void MarkNotificationsRead()
    {
        if (Notifications.All(n => n.IsRead)) return;
        foreach (var n in Notifications) n.IsRead = true;
        CountUnread();
        SaveNotifications();
    }

    [RelayCommand]
    private void ClearNotifications()
    {
        Notifications.Clear();
        CountUnread();
        SaveNotifications();
    }

    /// <summary>Opens what a notification is about: the game, Match history, Rank, the patch, the update, or Settings.</summary>
    [RelayCommand]
    private async Task OpenNotificationAsync(NotificationViewModel notification)
    {
        notification.IsRead = true;
        CloseNotifications();
        switch (notification.Stored.Kind)
        {
            case NotificationKind.PostGame when notification.Stored.MatchId is { } id:
                await NavigateAsync(Section.Games);
                Games?.ShowMatch(id);
                break;
            case NotificationKind.PostGame or NotificationKind.Rollup:
                await NavigateAsync(Section.Games);
                break;
            case NotificationKind.Rank:
                await NavigateAsync(Section.Rank);
                break;
            case NotificationKind.Patch when HasNewPatch:
                await UpdatePatchCommand.ExecuteAsync(null);
                break;
            case NotificationKind.Update when IsAppUpdateReady:
                await RestartToUpdateCommand.ExecuteAsync(null);
                break;
            case NotificationKind.Riot:
                await NavigateAsync(Section.Settings);
                break;
        }
    }
}

/// <summary>One line in the notifications list.</summary>
public sealed partial class NotificationViewModel(StoredNotification stored) : ObservableObject
{
    public StoredNotification Stored { get; } = stored;

    [ObservableProperty]
    private bool _isRead = stored.Read;

    public string Title => Stored.Title;
    public string Text => Stored.Text;

    public string Icon => Stored.Kind switch
    {
        NotificationKind.PostGame => Stored.Win == true ? "trophy" : "swords",
        NotificationKind.Rollup => "history",
        NotificationKind.Rank => "trending-up",
        NotificationKind.Patch => "sparkles",
        NotificationKind.Update => "download",
        _ => "triangle-alert",
    };

    public IBrush AccentBrush => Palette.Hex(Stored.Kind switch
    {
        NotificationKind.PostGame => Stored.Win == true ? Palette.Good : Palette.Bad,
        NotificationKind.Riot => "#E6B85C",
        NotificationKind.Rank or NotificationKind.Patch => Palette.Gold,
        _ => Palette.Teal,
    });

    /// <summary>"Just now", "12 min ago", "3 h ago", "Yesterday 9:14 PM", or the date.</summary>
    public string WhenText
    {
        get
        {
            var ago = DateTimeOffset.UtcNow - Stored.At;
            var local = Stored.At.ToLocalTime();
            if (ago < TimeSpan.FromMinutes(1)) return L.T("Just now");
            if (ago < TimeSpan.FromHours(1)) return L.F("{0} min ago", (int)ago.TotalMinutes);
            if (local.Date == DateTimeOffset.Now.Date) return L.F("{0} h ago", (int)ago.TotalHours);
            if (local.Date == DateTimeOffset.Now.Date.AddDays(-1)) return L.F("Yesterday {0}", local.ToString("t", L.Culture));
            return L.MonthDay(local.DateTime) + " " + local.ToString("t", L.Culture);
        }
    }
}
