using Android.BillingClient.Api;
using Android.Content;
using RosterControl.UI.Services;
using Serilog;

namespace RosterControl.Android;

/// <summary>
/// Tips as Google Play in-app products (consumable, the same ids and prices as the App Store's; created in Play Console).
/// Google shows its own payment sheet and keeps the receipts; the app lists the tips and consumes each purchase so it can
/// be bought again. Purchases still waiting at launch (a pending payment that went through, or one interrupted by the app
/// closing) are consumed then: Play refunds a purchase that isn't acknowledged within three days.
/// </summary>
public sealed class AndroidTipJar : Java.Lang.Object, ITipJar, IPurchasesUpdatedListener, IBillingClientStateListener
{
    /// <summary>Play's product type for one-time products (BillingClient.ProductType.INAPP).</summary>
    private const string InApp = "inapp";

    private readonly BillingClient _client;
    private readonly Dictionary<string, ProductDetails> _products = [];
    private TaskCompletionSource<bool>? _connected;
    private TaskCompletionSource<TipOutcome>? _waiting;

    public AndroidTipJar(Context context)
    {
        _client = BillingClient.NewBuilder(context)
            .SetListener(this)
            .EnablePendingPurchases(PendingPurchasesParams.NewBuilder().EnableOneTimeProducts().Build())
            .EnableAutoServiceReconnection()
            .Build();
        _ = FinishWaitingPurchasesAsync();
    }

    public bool IsSupported => true;

    /// <summary>Play has no switch to read; a device that can't pay gets Play's own message in its sheet.</summary>
    public bool CanPay => true;

    public async Task<IReadOnlyList<TipProduct>> GetTipsAsync(CancellationToken ct = default)
    {
        await ConnectAsync().WaitAsync(ct);
        var query = QueryProductDetailsParams.NewBuilder()
            .SetProductList(ITipJar.ProductIds.Select(id => QueryProductDetailsParams.Product.NewBuilder()
                .SetProductId(id).SetProductType(InApp).Build()).ToList())
            .Build();
        var answer = await _client.QueryProductDetailsAsync(query).WaitAsync(ct);
        if (answer.Result.ResponseCode != BillingResponseCode.Ok)
            throw new InvalidOperationException($"Google Play couldn't list the tips ({answer.Result.ResponseCode}: {answer.Result.DebugMessage})");
        var tips = new List<(long Micros, TipProduct Tip)>();
        foreach (var product in answer.ProductDetails ?? [])
        {
            if (product.GetOneTimePurchaseOfferDetails() is not { } offer) continue;
            _products[product.ProductId] = product;
            tips.Add((offer.PriceAmountMicros, new TipProduct(product.ProductId, product.Name, offer.FormattedPrice)));
        }
        if (tips.Count < ITipJar.ProductIds.Length)
            Log.Warning("Google Play has {Count} of the {Expected} tips", tips.Count, ITipJar.ProductIds.Length);
        return tips.OrderBy(t => t.Micros).Select(t => t.Tip).ToList();
    }

    public async Task<TipOutcome> TipAsync(string productId)
    {
        if (!_products.TryGetValue(productId, out var product) || MainActivity.Current is not { } activity) return TipOutcome.Failed;
        _waiting?.TrySetResult(TipOutcome.Cancelled);
        var waiting = _waiting = new TaskCompletionSource<TipOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var flow = BillingFlowParams.NewBuilder()
            .SetProductDetailsParamsList([BillingFlowParams.ProductDetailsParams.NewBuilder().SetProductDetails(product).Build()])
            .Build();
        var launched = _client.LaunchBillingFlow(activity, flow);
        if (launched.ResponseCode != BillingResponseCode.Ok)
        {
            Log.Warning("Couldn't open Google Play's payment sheet: {Code} {Message}", launched.ResponseCode, launched.DebugMessage);
            _waiting = null;
            return launched.ResponseCode == BillingResponseCode.UserCancelled ? TipOutcome.Cancelled : TipOutcome.Failed;
        }
        return await waiting.Task;
    }

    /// <summary>Play's answer to the payment sheet (and to purchases that complete later, e.g. a pending payment).</summary>
    public void OnPurchasesUpdated(BillingResult result, IList<Purchase>? purchases)
    {
        var waiting = _waiting;
        _waiting = null;
        switch (result.ResponseCode)
        {
            case BillingResponseCode.Ok:
                var outcome = TipOutcome.Failed;
                foreach (var purchase in purchases ?? [])
                {
                    if (purchase.PurchaseState == PurchaseState.Purchased)
                    {
                        outcome = TipOutcome.Thanked;
                        _ = ConsumeAsync(purchase);
                    }
                    else if (purchase.PurchaseState == PurchaseState.Pending && outcome != TipOutcome.Thanked) outcome = TipOutcome.Pending;
                }
                Log.Information("Tip: {Outcome}", outcome);
                waiting?.TrySetResult(outcome);
                break;
            case BillingResponseCode.UserCancelled:
                waiting?.TrySetResult(TipOutcome.Cancelled);
                break;
            default:
                Log.Warning("Tip failed: {Code} {Message}", result.ResponseCode, result.DebugMessage);
                waiting?.TrySetResult(TipOutcome.Failed);
                break;
        }
    }

    public void OnBillingSetupFinished(BillingResult result)
    {
        if (result.ResponseCode == BillingResponseCode.Ok) _connected?.TrySetResult(true);
        else
        {
            Log.Warning("Google Play Billing unavailable: {Code} {Message}", result.ResponseCode, result.DebugMessage);
            _connected?.TrySetException(new InvalidOperationException($"Google Play Billing is unavailable ({result.ResponseCode})"));
            _connected = null; // try again next time
        }
    }

    /// <summary>Reconnects by itself (EnableAutoServiceReconnection) on the next call.</summary>
    public void OnBillingServiceDisconnected() => Log.Information("Google Play Billing disconnected");

    private Task ConnectAsync()
    {
        if (_client.IsReady) return Task.CompletedTask;
        if (_connected is { } connecting) return connecting.Task;
        _connected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.StartConnection(this);
        return _connected.Task;
    }

    private async Task FinishWaitingPurchasesAsync()
    {
        try
        {
            await ConnectAsync();
            var owned = await _client.QueryPurchasesAsync(QueryPurchasesParams.NewBuilder().SetProductType(InApp).Build());
            foreach (var purchase in owned.Purchases ?? [])
                if (purchase.PurchaseState == PurchaseState.Purchased) await ConsumeAsync(purchase);
        }
        catch (Exception e)
        {
            Log.Information(e, "Couldn't check for unfinished tips");
        }
    }

    private async Task ConsumeAsync(Purchase purchase)
    {
        try
        {
            var consumed = await _client.ConsumeAsync(ConsumeParams.NewBuilder().SetPurchaseToken(purchase.PurchaseToken).Build());
            if (consumed.BillingResult.ResponseCode != BillingResponseCode.Ok)
                Log.Warning("Couldn't finish a tip: {Code} {Message}", consumed.BillingResult.ResponseCode, consumed.BillingResult.DebugMessage);
        }
        catch (Exception e)
        {
            Log.Warning(e, "Couldn't finish a tip");
        }
    }
}
