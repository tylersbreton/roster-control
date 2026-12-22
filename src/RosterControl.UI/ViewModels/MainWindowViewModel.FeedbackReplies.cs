using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;

namespace RosterControl.UI.ViewModels;

/// <summary>Feedback this device sent (from 1.18 on), kept in its preferences to follow the issue.</summary>
public sealed record SentFeedback(int Issue, string Url, string Token, string Kind, string Title, DateTimeOffset SentAt)
{
    /// <summary>The last answer from the Worker; null until it was first checked.</summary>
    public FeedbackStatus? Status { get; init; }
    /// <summary>The developer's replies already told about (a toast once each).</summary>
    public List<long> ToldComments { get; init; } = [];
    /// <summary>The state already told about ("open", "closed:completed:1.18.0", …).</summary>
    public string ToldState { get; init; } = "open";
    /// <summary>When it was first seen closed: followed for 30 days more (a late reply still shows).</summary>
    public DateTimeOffset? ClosedSeenAt { get; init; }
}

/// <summary>
/// "Your feedback" (Settings, under Send feedback): what happened to the feedback this device sent, and the developer's
/// replies. Checked through the Worker at most once a day, with a toast for each new reply or state.
/// </summary>
public partial class MainWindowViewModel
{
    internal const string SentFeedbackKey = "feedback.sent";
    internal const string FeedbackCheckedKey = "feedback.checked";
    private static readonly TimeSpan FeedbackCheckEvery = TimeSpan.FromDays(1);
    private static readonly TimeSpan FollowClosedFor = TimeSpan.FromDays(30);
    private const int KeepSentFeedback = 50;
    private bool _checkingFeedback;

    [ObservableProperty]
    private IReadOnlyList<FeedbackRowViewModel> _yourFeedback = [];

    [ObservableProperty]
    private bool _isCheckingFeedback;

    public bool HasYourFeedback => YourFeedback.Count > 0;

    partial void OnYourFeedbackChanged(IReadOnlyList<FeedbackRowViewModel> value) => OnPropertyChanged(nameof(HasYourFeedback));

    private List<SentFeedback> LoadSentFeedback() => _preferences.Get(SentFeedbackKey, new List<SentFeedback>());

    private void SaveSentFeedback(List<SentFeedback> sent)
    {
        _preferences.Set(SentFeedbackKey, sent.OrderByDescending(s => s.SentAt).Take(KeepSentFeedback).ToList());
        RefreshYourFeedback();
    }

    internal void RefreshYourFeedback() =>
        YourFeedback = LoadSentFeedback().OrderByDescending(s => s.SentAt).Select(s => new FeedbackRowViewModel(this, s)).ToList();

    /// <summary>Feedback was just sent: follow it (only when the Worker gave a token).</summary>
    internal void RememberFeedback(FeedbackReport report, FeedbackReceipt receipt)
    {
        if (receipt.Token is not { Length: > 0 } token) return;
        var sent = LoadSentFeedback();
        sent.RemoveAll(s => s.Issue == receipt.Issue);
        sent.Add(new SentFeedback(receipt.Issue, receipt.Url, token, report.Kind, report.Title, DateTimeOffset.UtcNow));
        SaveSentFeedback(sent);
    }

    internal void ForgetFeedback(int issue)
    {
        var sent = LoadSentFeedback();
        sent.RemoveAll(s => s.Issue == issue);
        SaveSentFeedback(sent);
    }

    [RelayCommand]
    private Task CheckFeedbackNowAsync() => CheckFeedbackAsync(force: true);

    /// <summary>Asks about the feedback this device follows (at most once a day unless forced) and tells what's new.</summary>
    public async Task CheckFeedbackAsync(bool force = false)
    {
        if (_checkingFeedback) return;
        var sent = LoadSentFeedback();
        var now = DateTimeOffset.UtcNow;
        var follow = sent.Where(s => s.ClosedSeenAt is not { } closed || now - closed < FollowClosedFor)
            .OrderByDescending(s => s.SentAt).Take(20).ToList();
        if (follow.Count == 0) return;
        if (!force && now - _preferences.Get(FeedbackCheckedKey, DateTimeOffset.MinValue) < FeedbackCheckEvery) return;
        _checkingFeedback = true;
        IsCheckingFeedback = true;
        try
        {
            var statuses = await _feedbackService.GetStatusAsync(follow.Select(s => new FeedbackFollow(s.Issue, s.Token)).ToList());
            _preferences.Set(FeedbackCheckedKey, now);
            var news = new List<(SentFeedback Item, string Text)>();
            var updated = LoadSentFeedback(); // re-read: feedback may have been sent meanwhile
            foreach (var status in statuses)
            {
                var i = updated.FindIndex(s => s.Issue == status.Issue);
                if (i < 0) continue;
                var item = updated[i];
                var replies = status.Comments.Where(c => !item.ToldComments.Contains(c.Id)).ToList();
                var state = StateKey(status);
                if (replies.Count > 0) news.Add((item, L.F("The developer replied to your feedback \"{0}\".", item.Title)));
                if (state != item.ToldState && status.IsClosed) news.Add((item, ClosedText(item.Title, status)));
                updated[i] = item with
                {
                    Status = status,
                    ToldComments = [.. item.ToldComments, .. replies.Select(c => c.Id)],
                    ToldState = state,
                    ClosedSeenAt = status.IsClosed ? item.ClosedSeenAt ?? now : null,
                };
            }
            SaveSentFeedback(updated);
            if (news.Count == 0) return;
            // Each also goes into the notifications area (the toast below says it once for all of them).
            foreach (var (_, line) in news) Notify(NotificationKind.Feedback, L.T("Your feedback"), line, toast: false);
            var text = news.Count == 1 ? news[0].Text : L.P("{0} update on your feedback.", "{0} updates on your feedback.", news.Count);
            ShowToast(text, ToastKind.Info, L.T("Show"), () => NavigateAsync(Section.Settings));
        }
        catch (FeedbackException ex)
        {
            _logger.LogInformation("Feedback check: {Message}", ex.Message);
        }
        finally
        {
            _checkingFeedback = false;
            IsCheckingFeedback = false;
        }
    }

    private static string StateKey(FeedbackStatus s) => s.IsClosed ? $"closed:{s.Reason}:{s.FixedIn}" : "open";

    private static string ClosedText(string title, FeedbackStatus s) =>
        s.FixedIn is { } version ? L.F("Your feedback \"{0}\" was fixed in version {1}.", title, version)
        : s.Reason == "not_planned" ? L.F("Your feedback \"{0}\" was closed.", title)
        : L.F("Your feedback \"{0}\" was marked done.", title);
}

/// <summary>A row of "Your feedback": its title, where it stands and the developer's replies.</summary>
public sealed partial class FeedbackRowViewModel(MainWindowViewModel shell, SentFeedback item) : ObservableObject
{
    public int Issue => item.Issue;
    public string Title => item.Title;
    public string KindIcon => item.Kind switch { "bug" => "bug", "idea" => "lightbulb", _ => "message-square" };
    public string SentText => L.F("#{0} · sent {1}", item.Issue, item.SentAt.ToLocalTime().ToString("d", L.Culture));

    public string StatusText => item.Status switch
    {
        null => L.T("Sent"),
        { IsClosed: false } => L.T("Open"),
        { FixedIn: { } v } => L.F("Fixed in {0}", v),
        { Reason: "not_planned" } => L.T("Closed"),
        _ => L.T("Done"),
    };

    /// <summary>"good" (done or fixed), "muted" (closed, not planned) or "" (open).</summary>
    public bool IsDone => item.Status is { IsClosed: true } s && s.Reason != "not_planned";
    public bool IsClosedNotPlanned => item.Status is { IsClosed: true, Reason: "not_planned" };

    public IReadOnlyList<FeedbackReplyViewModel> Replies { get; } = (item.Status?.Comments ?? [])
        .OrderBy(c => c.At).Select(c => new FeedbackReplyViewModel(c.Body.Trim(), c.At.ToLocalTime().ToString("d", L.Culture))).ToList();
    public bool HasReplies => Replies.Count > 0;

    [RelayCommand]
    private void Open() => shell.Launcher.OpenUrl(item.Url);

    [RelayCommand]
    private void Forget() => shell.ForgetFeedback(item.Issue);
}

public sealed record FeedbackReplyViewModel(string Body, string AtText);
