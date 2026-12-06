using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The tip sheet (Settings → Support development, where tips go through the store): the store's tips with their
/// prices, the store's payment sheet for the one chosen, and a thank-you. Tips unlock nothing.
/// </summary>
public sealed partial class TipJarViewModel : ObservableObject
{
    private readonly MainWindowViewModel _shell;
    private readonly ITipJar _tips;

    internal TipJarViewModel(MainWindowViewModel shell, ITipJar tips)
    {
        _shell = shell;
        _tips = tips;
    }

    public List<TipOptionViewModel> Options { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOptions))]
    private bool _isLoading;

    /// <summary>Why the tips can't be shown or the last tip didn't go through; empty when all is well.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = "";

    public bool HasError => Error.Length > 0;

    /// <summary>A tip is waiting for a parent's approval (Ask to Buy).</summary>
    [ObservableProperty]
    private bool _isPending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOptions))]
    private bool _isThanked;

    /// <summary>The tip whose payment sheet is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    private TipOptionViewModel? _buying;

    public bool IsBusy => Buying is not null;

    /// <summary>Loaded, and not yet thanked.</summary>
    public bool ShowOptions => !IsLoading && !IsThanked && Options.Count > 0;

    /// <summary>Asks the store for the tips and their prices in the person's currency.</summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        Error = "";
        if (!_tips.CanPay)
        {
            Error = L.T("Purchases are turned off on this device (Screen Time).");
            return;
        }
        IsLoading = true;
        try
        {
            var tips = await _tips.GetTipsAsync();
            Options.Clear();
            Options.AddRange(tips.Select(t => new TipOptionViewModel(t)));
            OnPropertyChanged(nameof(Options));
            if (Options.Count == 0) Error = L.T("Couldn't load the tips. Check your connection and try again.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Serilog.Log.Warning(ex, "Couldn't load the tips");
            Error = L.T("Couldn't load the tips. Check your connection and try again.");
        }
        finally
        {
            IsLoading = false;
        }
    }

    public bool CanRetry => HasError && Options.Count == 0 && _tips.CanPay;

    partial void OnErrorChanged(string value) => OnPropertyChanged(nameof(CanRetry));

    /// <summary>Opens the store's payment sheet for a tip.</summary>
    [RelayCommand]
    private async Task TipAsync(TipOptionViewModel option)
    {
        if (IsBusy) return;
        Error = "";
        IsPending = false;
        Buying = option;
        try
        {
            switch (await _tips.TipAsync(option.Id))
            {
                case TipOutcome.Thanked:
                    IsThanked = true;
                    break;
                case TipOutcome.Pending:
                    IsPending = true;
                    break;
                case TipOutcome.Failed:
                    Error = L.T("The tip didn't go through.");
                    break;
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Tip {Id} failed", option.Id);
            Error = L.T("The tip didn't go through.");
        }
        finally
        {
            Buying = null;
        }
    }

    [RelayCommand]
    public void Close()
    {
        if (ReferenceEquals(_shell.TipJar, this)) _shell.TipJar = null;
    }
}

/// <summary>One tip: the store's name and price.</summary>
public sealed class TipOptionViewModel(TipProduct product)
{
    public string Id { get; } = product.Id;
    public string Name { get; } = product.Name;
    public string Price { get; } = product.Price;
}
