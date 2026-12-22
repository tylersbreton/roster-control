using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.Rules;
using RosterControl.Data;

namespace RosterControl.UI.ViewModels;

/// <summary>Share codes: sending a roster or backup to another device with a code, and opening one (see <see cref="ShareCodeViewModel"/>).</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The feedback form, when open.</summary>
    [ObservableProperty]
    private FeedbackViewModel? _feedback;

    /// <summary>Opens the feedback form (a bug, an idea or anything else; filed as a GitHub issue).</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenFeedback() => Feedback = new FeedbackViewModel(this, _feedbackService, _paths);

    /// <summary>The tip sheet, when open.</summary>
    [ObservableProperty]
    private TipJarViewModel? _tipJar;

    /// <summary>True where support goes through the store's tips (iOS); otherwise GitHub Sponsors.</summary>
    public bool TipsInStore => _tips.IsSupported;

    /// <summary>
    /// Settings → Support development: the tip sheet where payments must go through the store (iOS, whose rules don't
    /// allow links to other ways of paying), GitHub Sponsors in the browser elsewhere.
    /// </summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void SupportDevelopment()
    {
        if (!_tips.IsSupported)
        {
            Launcher.OpenUrl(SettingsViewModel.SponsorUrl);
            return;
        }
        var sheet = new TipJarViewModel(this, _tips);
        TipJar = sheet;
        _ = sheet.LoadAsync();
    }

    /// <summary>The share code dialog, when open.</summary>
    [ObservableProperty]
    private ShareCodeViewModel? _shareCode;

    partial void OnShareCodeChanged(ShareCodeViewModel? oldValue, ShareCodeViewModel? newValue)
    {
        oldValue?.Dispose();
        if (newValue is null && _syncRefreshPending) Dispatcher.UIThread.Post(() => _ = RefreshIfSyncedAsync());
    }

    /// <summary>Opens the dialog and makes a code for <paramref name="content"/> (JSON of the given kind).</summary>
    public async Task ShareByCodeAsync(string kind, string what, Func<Task<string>> content)
    {
        var dialog = ShareCodeViewModel.ForSending(this, _shares, kind, what, content);
        ShareCode = dialog;
        await dialog.MakeCodeAsync();
    }

    /// <summary>Opens the dialog for typing a code; with <paramref name="code"/> (a scanned QR code), gets it straight away.</summary>
    public async Task EnterShareCodeAsync(string? code = null)
    {
        var dialog = ShareCodeViewModel.ForReceiving(this, _shares, code);
        ShareCode = dialog;
        if (code is not null && dialog.CanGet) await dialog.GetAsync();
    }

    /// <summary>A link opened the app (a scanned QR code: <c>rostercontrol://share/CODE</c>). Waits for startup.</summary>
    public async Task ReceiveLinkAsync(Uri uri)
    {
        if (!string.Equals(uri.Scheme, Core.Rules.ShareCode.UrlScheme, StringComparison.OrdinalIgnoreCase)) return;
        // A home-screen widget: rostercontrol://games (today's games) or rostercontrol://rank (the goals).
        if (WidgetLinkSection(uri) is { } section)
        {
            if (_game is null || IsLoading) _pendingSection = section;
            else await NavigateAsync(section);
            return;
        }
        if (Core.Rules.ShareCode.Normalize(uri.ToString()) is not { } code)
        {
            ShowToast(L.T("That link isn't a Roster Control share code."), ToastKind.Warning);
            return;
        }
        if (_game is null || IsLoading)
        {
            _pendingCode = code;
            return;
        }
        await EnterShareCodeAsync(code);
    }

    private string? _pendingCode;
    private Section? _pendingSection;

    /// <summary>The page a widget's link opens; null for other links.</summary>
    internal static Section? WidgetLinkSection(Uri uri) => uri.Host.ToLowerInvariant() switch
    {
        "games" => Section.Games,
        "rank" => Section.Rank,
        _ => null,
    };

    private async Task OpenPendingCodeAsync()
    {
        if (_pendingSection is { } section)
        {
            _pendingSection = null;
            await NavigateAsync(section);
        }
        if (_pendingCode is not { } code) return;
        _pendingCode = null;
        await EnterShareCodeAsync(code);
    }

    /// <summary>A share that arrived by code: a roster opens the add-roster dialog, a backup asks before replacing everything.</summary>
    internal async Task OpenSharedContentAsync(string kind, string content, string? appVersion)
    {
        switch (kind)
        {
            case Core.Rules.ShareCode.RosterKind when Rosters is { } rosters:
                if (!SharedRosterFile.TryParse(content, out var file, out var error))
                {
                    ShowToast(error!, ToastKind.Warning);
                    return;
                }
                await NavigateAsync(Section.Rosters);
                rosters.ShowSharedRoster(file);
                break;
            case Core.Rules.ShareCode.BackupKind when Settings is { } settings:
                RosterBackup backup;
                try
                {
                    using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content));
                    backup = await BackupService.ReadAsync(stream);
                }
                catch (InvalidDataException ex)
                {
                    ShowToast(ex.Message, ToastKind.Error);
                    return;
                }
                await NavigateAsync(Section.Settings);
                await settings.ImportBackupAsync(backup, L.T("The backup from the share code"));
                break;
            case Core.Rules.ShareCode.SyncKind:
                await JoinSyncAsync(content.Trim());
                break;
            default:
                ShowToast(L.F("This share was made by a newer version of Roster Control{0}. Update to open it.", (appVersion is null ? "" : $" ({appVersion})")), ToastKind.Warning);
                break;
        }
    }
}
