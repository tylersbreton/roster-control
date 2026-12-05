using CoreGraphics;
using Foundation;
using RosterControl.UI.Services;
using UIKit;

namespace RosterControl.iOS;

/// <summary>
/// The share sheet for files the app makes (backups, shared rosters, images, spreadsheets): Save to Files, AirDrop,
/// Mail, Messages and other apps. On iPad it's a popover pointing at the button that was tapped.
/// </summary>
public sealed class IosFileSharer : IFileSharer
{
    public bool IsSupported => true;

    public Task<bool> ShareFileAsync(string path, string title)
    {
        if (TopController() is not { } presenter) return Task.FromResult(false);
        var done = new TaskCompletionSource<bool>();
        var sheet = new UIActivityViewController([NSUrl.FromFilename(path)], null)
        {
            CompletionWithItemsHandler = (_, completed, _, _) => done.TrySetResult(completed),
        };
        if (sheet.PopoverPresentationController is { } popover && presenter.View is { } view)
        {
            popover.SourceView = view;
            if (DeviceInfo.LastPressPosition is { } at)
            {
                popover.SourceRect = new CGRect(at.X - 1, at.Y - 1, 2, 2);
            }
            else
            {
                popover.SourceRect = new CGRect(view.Bounds.GetMidX(), view.Bounds.GetMidY(), 0, 0);
                popover.PermittedArrowDirections = 0;
            }
        }
        presenter.PresentViewController(sheet, true, null);
        return done.Task;
    }

    private static UIViewController? TopController()
    {
        var window = UIApplication.SharedApplication.ConnectedScenes.ToArray().OfType<UIWindowScene>()
            .SelectMany(s => s.Windows).OrderByDescending(w => w.IsKeyWindow).FirstOrDefault();
        var controller = window?.RootViewController;
        while (controller?.PresentedViewController is { } presented) controller = presented;
        return controller;
    }
}
