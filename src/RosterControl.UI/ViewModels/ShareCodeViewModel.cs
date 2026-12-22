using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The share code dialog. Sending: makes a code for a roster or a whole backup, uploads it encrypted and shows the code
/// (and a QR code) with the time left; it works once, for 30 minutes. Receiving: takes a typed or scanned code, downloads
/// and decrypts the share, and hands it to the roster or backup import. See <see cref="ShareCode"/>.
/// </summary>
public sealed partial class ShareCodeViewModel : ObservableObject, IDisposable
{
    /// <summary>Largest share the server takes (base64 characters).</summary>
    public const int MaxShareChars = 1_400_000;

    private readonly MainWindowViewModel _shell;
    private readonly IShareCodeService _service;
    private readonly string? _kind;
    private readonly Func<Task<string>>? _content;
    private DispatcherTimer? _timer;

    private ShareCodeViewModel(MainWindowViewModel shell, IShareCodeService service, string? kind, string what, Func<Task<string>>? content)
    {
        _shell = shell;
        _service = service;
        _kind = kind;
        What = what;
        _content = content;
    }

    internal static ShareCodeViewModel ForSending(MainWindowViewModel shell, IShareCodeService service, string kind, string what, Func<Task<string>> content) =>
        new(shell, service, kind, what, content);

    internal static ShareCodeViewModel ForReceiving(MainWindowViewModel shell, IShareCodeService service, string? code) =>
        new(shell, service, null, "", null) { Input = code is null ? "" : ShareCode.Format(ShareCode.Normalize(code) ?? code) };

    public bool IsSending => _content is not null;
    public bool IsReceiving => _content is null;

    /// <summary>What's being shared ("the roster \"Solo/Duo\"", "everything (a full backup)").</summary>
    public string What { get; }

    public string Title => IsSync ? L.T("Add a device") : IsSending ? L.T("Share with a code") : L.T("Enter a share code");

    /// <summary>The code lets another device join this one's sync (Settings → Sync between devices).</summary>
    public bool IsSync => _kind == ShareCode.SyncKind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGet), nameof(ShowCode))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ShowCode))]
    private string _error = "";

    public bool HasError => Error.Length > 0;

    // ── Sending ───────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormattedCode), nameof(Link), nameof(ShowCode))]
    private string? _code;

    public string FormattedCode => Code is null ? "" : ShareCode.Format(Code);

    /// <summary>What the QR code holds: scanning it with an iPhone's camera opens Roster Control on the code.</summary>
    public string? Link => Code is null ? null : ShareCode.Link(Code);

    public bool ShowCode => Code is not null && !IsExpired && !HasError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCode))]
    private bool _isExpired;

    [ObservableProperty]
    private string _remainingText = "";

    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>For tests: the time used for the countdown.</summary>
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    public string Instructions => IsSync
        ? L.T("On the other device, open Settings → Sync between devices and choose Join with a code, or scan the QR code with an iPhone's camera. It works once, for 30 minutes.")
        : L.T("On the other device, open Roster Control and choose Enter a share code (in the roster menu on Rosters, ") +
                                  L.T("or Settings → Backup), or scan the QR code with an iPhone's camera. It works once, for 30 minutes.");

    /// <summary>Makes the code: packs and encrypts the content, uploads it and starts the countdown.</summary>
    [RelayCommand]
    public async Task MakeCodeAsync()
    {
        if (_content is null || _kind is null) return;
        Error = "";
        Code = null;
        IsExpired = false;
        IsBusy = true;
        try
        {
            var content = await _content();
            var version = typeof(ShareCodeViewModel).Assembly.GetName().Version?.ToString(3);
            for (var attempt = 0; ; attempt++)
            {
                var code = ShareCode.Generate();
                var data = await Task.Run(() => ShareCode.Seal(code, _kind, content, version));
                if (data.Length > MaxShareChars)
                {
                    Error = L.F("That's too big to share with a code ({0:0.0} MB once compressed; the limit is 1 MB). Use a file instead.", data.Length * 3 / 4 / 1024.0 / 1024);
                    return;
                }
                try
                {
                    ExpiresAt = await _service.UploadAsync(ShareCode.Id(code), data);
                    Code = code;
                    break;
                }
                catch (ShareCodeException ex) when (ex.IdTaken && attempt < 3)
                {
                    // Another share has this code right now: try a new one.
                }
            }
            StartCountdown();
        }
        catch (ShareCodeException ex)
        {
            Error = ex.Message;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Making a share code failed");
            Error = L.T("Couldn't make a share code: ") + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void StartCountdown()
    {
        UpdateRemaining();
        _timer?.Stop();
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateRemaining());
        _timer.Start();
    }

    internal void UpdateRemaining()
    {
        var left = ExpiresAt - Now();
        if (left <= TimeSpan.Zero)
        {
            IsExpired = true;
            RemainingText = L.T("This code has expired.");
            _timer?.Stop();
            return;
        }
        RemainingText = L.F("Expires in {0}:{1:00}", (int)left.TotalMinutes, left.Seconds);
    }

    [RelayCommand]
    private async Task CopyCodeAsync()
    {
        if (Code is null) return;
        if (await _shell.CopyTextAsync(FormattedCode)) _shell.ShowToast(L.F("Copied {0}", FormattedCode), ToastKind.Success);
    }

    // ── Receiving ─────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGet))]
    private string _input = "";

    public bool CanGet => !IsBusy && ShareCode.Normalize(Input) is not null;

    partial void OnInputChanged(string value)
    {
        // Shown in capitals as typed, like the code on the other screen (case doesn't matter).
        var upper = value.ToUpperInvariant();
        if (upper != value)
        {
            Input = upper;
            return;
        }
        if (Error.Length > 0) Error = "";
    }

    /// <summary>Downloads the share (which uses up the code), decrypts it and opens it.</summary>
    [RelayCommand]
    public async Task GetAsync()
    {
        if (ShareCode.Normalize(Input) is not { } code)
        {
            Error = L.T("A code is 8 letters and numbers, like K7QM-4XPA (no 0, 1, I, L or O).");
            return;
        }
        Error = "";
        IsBusy = true;
        (string Kind, string Content, string? AppVersion) share;
        try
        {
            var data = await _service.ClaimAsync(ShareCode.Id(code));
            share = await Task.Run(() => ShareCode.Open(code, data));
        }
        catch (ShareCodeException ex)
        {
            Error = ex.Message;
            return;
        }
        catch (InvalidDataException ex)
        {
            Error = ex.Message;
            return;
        }
        finally
        {
            IsBusy = false;
        }
        Close();
        await _shell.OpenSharedContentAsync(share.Kind, share.Content, share.AppVersion);
    }

    [RelayCommand]
    public void Close()
    {
        Dispose();
        if (ReferenceEquals(_shell.ShareCode, this)) _shell.ShareCode = null;
    }

    public void Dispose() => _timer?.Stop();
}
