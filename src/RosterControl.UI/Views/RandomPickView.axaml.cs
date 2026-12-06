using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using RosterControl.UI.Controls;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

/// <summary>Slides the reel one portrait per step while rolling, pops the frame when it lands, and shares picks as images.</summary>
public partial class RandomPickView : UserControl
{
    private RandomPickViewModel? _vm;
    private CancellationTokenSource? _slide;

    public RandomPickView()
    {
        InitializeComponent();
        ReelViewport.SizeChanged += (_, _) => CenterStrip();
        ReelStrip.SizeChanged += (_, _) => CenterStrip();
        SizeChanged += (_, _) => ApplyLayout();
    }

    /// <summary>Narrow screens: the roll fills the page and what to roll opens in a sheet (the Options button).</summary>
    private void ApplyLayout()
    {
        var narrow = Controls.Responsive.IsNarrow(this);
        OptionsSheet.Collapsed = narrow;
        OptionsButton.IsVisible = narrow;
    }

    private void OnOptionsClick(object? sender, RoutedEventArgs e) => OptionsSheet.IsOpen = true;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.ReelStepped -= OnReelStepped;
            _vm.Landed -= OnLanded;
        }
        _vm = DataContext as RandomPickViewModel;
        if (_vm is not null)
        {
            _vm.ReelStepped += OnReelStepped;
            _vm.Landed += OnLanded;
        }
    }

    /// <summary>The strip is wider than the viewport, so it sits on a canvas with its middle portrait in the middle.</summary>
    private void CenterStrip()
    {
        Canvas.SetLeft(ReelStrip, (ReelViewport.Bounds.Width - ReelStrip.Bounds.Width) / 2);
        Canvas.SetTop(ReelStrip, (ReelViewport.Bounds.Height - ReelStrip.Bounds.Height) / 2);
    }

    /// <summary>
    /// The portraits have just moved one place to the left; start the strip one place to the right and slide it back, so
    /// the reel appears to scroll.
    /// </summary>
    private void OnReelStepped(object? sender, TimeSpan duration)
    {
        if (ReelStrip.RenderTransform is not TranslateTransform || duration <= TimeSpan.Zero) return;
        _slide?.Cancel();
        _slide = new CancellationTokenSource();
        var stride = ReelStrip.Bounds.Width / RandomPickViewModel.ReelLength + 10.0 / RandomPickViewModel.ReelLength;
        var animation = new Animation
        {
            Duration = duration,
            FillMode = FillMode.None,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.XProperty, stride) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.XProperty, 0d) } },
            },
        };
        _ = animation.RunAsync(ReelStrip, _slide.Token);
    }

    private void OnLanded(object? sender, EventArgs e)
    {
        if (_vm?.ReduceMotion != false || _vm.IsTeamMode) return; // team seats settle with their own transitions
        if (ReelFrame.RenderTransform is ScaleTransform)
        {
            var pop = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(420),
                Easing = new CubicEaseOut(),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1d), new Setter(ScaleTransform.ScaleYProperty, 1d) } },
                    new KeyFrame { Cue = new Cue(0.35), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1.16), new Setter(ScaleTransform.ScaleYProperty, 1.16) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(ScaleTransform.ScaleXProperty, 1d), new Setter(ScaleTransform.ScaleYProperty, 1d) } },
                },
            };
            _ = pop.RunAsync(ReelFrame);
        }
        var fade = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(320),
            Easing = new CubicEaseOut(),
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } },
            },
        };
        _ = fade.RunAsync(ResultCard);
    }

    // ── Share as an image ──────────────────────────────────────────────────────────────────────────

    /// <summary>The current pick or team as an image; null when there's nothing to share.</summary>
    public async Task<RenderTargetBitmap?> RenderShareImageAsync(TimeSpan? timeout = null)
    {
        if (_vm is not { } vm || vm.IsRolling) return null;
        Control? image = vm.IsTeamMode
            ? vm.Seats.Count > 0 ? PickImage.Team(vm.Seats.ToList()) : null
            : vm.Result is { } result ? PickImage.Single(result) : null;
        return image is null ? null : await PickImage.RenderAsync(image, ExportHost, timeout ?? TimeSpan.FromSeconds(5));
    }

    private string ShareName() => _vm is { IsTeamMode: true } ? L.T("Team roll") : L.F("Random pick - {0}", _vm?.Result?.Name ?? "champion");

    private async void OnCopyImageClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm || sender is not Button button) return;
        try
        {
            button.IsEnabled = false;
            using var bitmap = await RenderShareImageAsync();
            if (bitmap is null) return;
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            await Avalonia.Input.Platform.ClipboardExtensions.SetBitmapAsync(clipboard, bitmap);
            vm.Shell.ShowToast(L.T("Image copied. Paste it in Discord or anywhere else."), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Copying the random pick image failed");
            vm.Shell.ShowToast(L.T("Couldn't copy the image: ") + ex.Message, ToastKind.Error);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private async void OnSaveImageClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm || sender is not Button button) return;
        try
        {
            button.IsEnabled = false;
            using var bitmap = await RenderShareImageAsync();
            if (bitmap is null) return;
            var safeName = string.Concat(ShareName().Split(Path.GetInvalidFileNameChars()));
            var saved = await vm.Shell.SaveFileAsync(L.T("Save image"), L.F("{0}.png", safeName), "png", L.T("PNG image"), path =>
            {
                bitmap.Save(path, new PngBitmapEncoderOptions());
                return Task.CompletedTask;
            });
            if (saved is null) return;
            if (saved.Path is { } savedPath)
                vm.Shell.ShowToast(L.F("Saved {0}", saved.Name), ToastKind.Success, L.T("Open"), () =>
                {
                    vm.Shell.Launcher.OpenFile(savedPath);
                    return Task.CompletedTask;
                });
            else
                vm.Shell.ShowToast(L.F("Shared {0}", saved.Name), ToastKind.Success);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Saving the random pick image failed");
            vm.Shell.ShowToast(L.T("Couldn't save the image: ") + ex.Message, ToastKind.Error);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }
}
