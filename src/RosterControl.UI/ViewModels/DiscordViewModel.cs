using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>One line of the card's preview: Strong in bold (the KDA), then the rest.</summary>
public sealed record DiscordPreviewLine(string Strong, string Rest)
{
    public bool HasStrong => Strong.Length > 0;
}

/// <summary>
/// My history → Discord integration: the channel's webhook, on/off, the queues, what a post shows, a preview of your
/// newest game's card and a test post.
/// </summary>
public sealed partial class DiscordViewModel : ObservableObject, IPage, IPlayerStatsPage
{
    private readonly MainWindowViewModel _main;
    private bool _loading;

    internal DiscordViewModel(MainWindowViewModel main)
    {
        _main = main;
        Queues = OverlayQueueChoice.For(main.DiscordSettings.Queues, list =>
        {
            main.DiscordSettings.Queues = list;
            main.SaveDiscordSettings();
            OnPropertyChanged(nameof(NoQueuePicked));
        });
        Load();
    }

    public string Title => L.T("Discord integration");
    private DiscordSettings Settings => _main.DiscordSettings;

    public IReadOnlyList<OverlayQueueChoice> Queues { get; }
    public bool NoQueuePicked => Queues.All(q => !q.IsSelected);

    /// <summary>What's typed or pasted into the link box (the saved link isn't shown: anyone with it can post to the channel).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WebhookError))]
    [NotifyCanExecuteChangedFor(nameof(SaveWebhookCommand))]
    private string _webhookInput = "";

    public bool HasWebhook => DiscordWebhook.IsValid(Settings.Webhook);
    public bool IsEditingWebhook => !HasWebhook || _editing;
    public string MaskedWebhook => DiscordWebhook.Masked(Settings.Webhook);
    private bool _editing;

    public string? WebhookError => WebhookInput.Trim().Length > 0 && !DiscordWebhook.IsValid(WebhookInput)
        ? L.T("That isn't a Discord webhook link. It starts with https://discord.com/api/webhooks/.")
        : null;

    [RelayCommand(CanExecute = nameof(CanSaveWebhook))]
    private void SaveWebhook()
    {
        Settings.Webhook = WebhookInput.Trim();
        Settings.LastError = null;
        WebhookInput = "";
        _editing = false;
        _main.SaveDiscordSettings();
    }

    private bool CanSaveWebhook() => DiscordWebhook.IsValid(WebhookInput);

    [RelayCommand]
    private void ChangeWebhook()
    {
        _editing = true;
        WebhookInput = "";
        Refresh();
    }

    [RelayCommand]
    private void CancelChange()
    {
        _editing = false;
        WebhookInput = "";
        Refresh();
    }

    [RelayCommand]
    private void RemoveWebhook()
    {
        Settings.Webhook = "";
        Settings.LastError = null;
        _editing = false;
        _main.SetDiscordEnabled(false);
        _main.SaveDiscordSettings();
    }

    [ObservableProperty]
    private bool _enabled;

    partial void OnEnabledChanged(bool value)
    {
        if (!_loading) _main.SetDiscordEnabled(value);
    }

    /// <summary>The game card picture (Save as image's) or the text card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextStyle))]
    private bool _isImageStyle;

    public bool IsTextStyle => !IsImageStyle;

    [RelayCommand]
    private void SetStyle(string style)
    {
        Settings.Style = style == DiscordStyles.Text ? DiscordStyles.Text : DiscordStyles.Image;
        _main.SaveDiscordSettings();
    }

    [ObservableProperty] private bool _showRiotId;
    [ObservableProperty] private bool _showRole;
    [ObservableProperty] private bool _showQueue;
    [ObservableProperty] private bool _showCs;
    [ObservableProperty] private bool _showDuration;
    [ObservableProperty] private bool _showRank;
    [ObservableProperty] private bool _showBestStat;

    partial void OnShowRiotIdChanged(bool value) => Set(s => s.ShowRiotId = value);
    partial void OnShowRoleChanged(bool value) => Set(s => s.ShowRole = value);
    partial void OnShowQueueChanged(bool value) => Set(s => s.ShowQueue = value);
    partial void OnShowCsChanged(bool value) => Set(s => s.ShowCs = value);
    partial void OnShowDurationChanged(bool value) => Set(s => s.ShowDuration = value);
    partial void OnShowRankChanged(bool value) => Set(s => s.ShowRank = value);
    partial void OnShowBestStatChanged(bool value) => Set(s => s.ShowBestStat = value);

    private void Set(Action<DiscordSettings> change)
    {
        if (_loading) return;
        change(Settings);
        _main.SaveDiscordSettings();
    }

    // ---- The preview: your newest game's card ----

    [ObservableProperty] private bool _hasPreview;
    [ObservableProperty] private string _previewTitle = "";
    [ObservableProperty] private string? _previewAuthor;
    [ObservableProperty] private string? _previewIcon;
    [ObservableProperty] private string _previewFooter = "";
    [ObservableProperty] private bool _previewWin;
    [ObservableProperty] private IReadOnlyList<DiscordPreviewLine> _previewLines = [];

    /// <summary>The image style's preview: the picture, and the line of text under it.</summary>
    [ObservableProperty] private GameCardInfo? _previewCard;
    [ObservableProperty] private string? _previewImageLine;

    // ---- Status and the test post ----

    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _statusIsError;
    [ObservableProperty] private string? _testText;
    [ObservableProperty] private bool _testFailed;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendTestCommand))]
    private bool _isSending;

    [RelayCommand(CanExecute = nameof(CanSendTest))]
    private async Task SendTest()
    {
        IsSending = true;
        TestText = null;
        try
        {
            var result = await _main.SendDiscordTestAsync();
            TestFailed = result != DiscordPostResult.Sent;
            TestText = result == DiscordPostResult.Sent ? L.T("Sent. Have a look in your channel.") : ErrorText(result switch
            {
                DiscordPostResult.Gone => "gone",
                DiscordPostResult.Rejected => "rejected",
                _ => "offline",
            });
        }
        finally
        {
            IsSending = false;
        }
    }

    private bool CanSendTest() => HasWebhook && !IsSending;

    public Task OnNavigatedToAsync()
    {
        Refresh();
        return Task.CompletedTask;
    }

    public void OnPlayerStatsChanged() => Refresh();

    /// <summary>The settings changed (here, or a post went out): everything shown follows.</summary>
    internal void OnSettingsChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(Refresh);

    private void Load()
    {
        _loading = true;
        var s = Settings;
        Enabled = s.Enabled && HasWebhook;
        IsImageStyle = s.Style != DiscordStyles.Text;
        ShowRiotId = s.ShowRiotId;
        ShowRole = s.ShowRole;
        ShowQueue = s.ShowQueue;
        ShowCs = s.ShowCs;
        ShowDuration = s.ShowDuration;
        ShowRank = s.ShowRank;
        ShowBestStat = s.ShowBestStat;
        _loading = false;
    }

    internal void Refresh()
    {
        Load();
        OnPropertyChanged(nameof(HasWebhook));
        OnPropertyChanged(nameof(IsEditingWebhook));
        OnPropertyChanged(nameof(MaskedWebhook));
        SendTestCommand.NotifyCanExecuteChanged();

        var embed = _main.DiscordPreview();
        HasPreview = embed is not null;
        var image = IsImageStyle ? _main.DiscordImagePreview() : null;
        PreviewCard = image?.Card;
        PreviewImageLine = image?.Line;
        if (embed is not null)
        {
            PreviewTitle = embed.Title;
            PreviewAuthor = embed.Author;
            PreviewIcon = embed.Thumbnail;
            PreviewFooter = embed.Footer ?? "";
            PreviewWin = embed.Color == MainWindowViewModel.DiscordWin;
            PreviewLines = [.. embed.Description.Split('\n').Select(Line)];
        }

        var s = Settings;
        StatusIsError = s.LastError is not null && HasWebhook;
        StatusText = !HasWebhook ? L.T("Paste a webhook link to start.")
            : s.LastError is { } error ? ErrorText(error)
            : !s.Enabled ? L.T("Off: nothing is posted.")
            : s.LastPostAt > 0 && s.LastPostAt >= s.EnabledAt
                ? L.F("Last post: {0}, {1}.", s.LastPostTitle, MainWindowViewModel.Ago(DateTimeOffset.FromUnixTimeMilliseconds(s.LastPostAt)))
                : L.T("On: your next game in these queues is posted when the app picks it up.");
    }

    /// <summary>"**8 / 2 / 11** · 214 CS": the bold part apart from the rest.</summary>
    private static DiscordPreviewLine Line(string line)
    {
        if (line.StartsWith("**", StringComparison.Ordinal) && line.IndexOf("**", 2, StringComparison.Ordinal) is var end and > 2)
            return new DiscordPreviewLine(line[2..end], line[(end + 2)..]);
        return new DiscordPreviewLine("", line);
    }

    private static string ErrorText(string error) => error switch
    {
        "gone" => L.T("Discord says this webhook no longer exists. Make a new one in the channel's settings and paste it here."),
        "rejected" => L.T("Discord turned the last post down. The next game will be tried as usual."),
        _ => L.T("Couldn't reach Discord. Games waiting are posted after the next refresh."),
    };
}
