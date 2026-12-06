using Foundation;
using RosterControl.UI.Services;
using Serilog;
using StoreKit;

namespace RosterControl.iOS;

/// <summary>
/// Tips as App Store in-app purchases (consumables, created in App Store Connect by tools/AppStoreListing.cs). Apple
/// shows its own payment sheet and keeps the receipts; the app only lists the tips and finishes each transaction. It
/// watches the payment queue from launch (registered in AppDelegate), as Apple asks, so a tip approved later (Ask to Buy)
/// or interrupted by the app closing is still finished.
/// </summary>
public sealed class IosTipJar : SKPaymentTransactionObserver, ITipJar
{
    private readonly Dictionary<string, SKProduct> _products = [];
    private readonly Dictionary<string, TaskCompletionSource<TipOutcome>> _waiting = [];
    // Product requests and their delegates, kept alive until they answer (StoreKit holds them weakly).
    private readonly HashSet<object> _requests = [];

    public bool IsSupported => true;

    public bool CanPay => SKPaymentQueue.CanMakePayments;

    public Task<IReadOnlyList<TipProduct>> GetTipsAsync(CancellationToken ct = default)
    {
        var done = new TaskCompletionSource<IReadOnlyList<TipProduct>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ids = new NSSet<NSString>(ITipJar.ProductIds.Select(id => new NSString(id)).ToArray());
        var request = new SKProductsRequest(ids);
        var answer = new ProductsAnswer(this, request, done);
        request.Delegate = answer;
        _requests.Add(request);
        _requests.Add(answer);
        ct.Register(() =>
        {
            request.Cancel();
            done.TrySetCanceled(ct);
        });
        request.Start();
        return done.Task;
    }

    public Task<TipOutcome> TipAsync(string productId)
    {
        if (!_products.TryGetValue(productId, out var product)) return Task.FromResult(TipOutcome.Failed);
        var done = new TaskCompletionSource<TipOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting[productId] = done;
        SKPaymentQueue.DefaultQueue.AddPayment(SKPayment.CreateFrom(product));
        return done.Task;
    }

    public override void UpdatedTransactions(SKPaymentQueue queue, SKPaymentTransaction[] transactions)
    {
        foreach (var transaction in transactions)
        {
            var id = transaction.Payment.ProductIdentifier;
            TipOutcome? outcome = transaction.TransactionState switch
            {
                SKPaymentTransactionState.Purchased or SKPaymentTransactionState.Restored => TipOutcome.Thanked,
                SKPaymentTransactionState.Failed => transaction.Error?.Code == (nint)(long)SKError.PaymentCancelled ? TipOutcome.Cancelled : TipOutcome.Failed,
                SKPaymentTransactionState.Deferred => TipOutcome.Pending,
                _ => null, // still purchasing
            };
            if (outcome is null) continue;
            // A deferred payment is finished later, when it's approved or declined.
            if (outcome != TipOutcome.Pending) queue.FinishTransaction(transaction);
            if (outcome == TipOutcome.Failed) Log.Warning("Tip {Id} failed: {Error}", id, transaction.Error?.LocalizedDescription);
            else Log.Information("Tip {Id}: {Outcome}", id, outcome);
            if (_waiting.Remove(id, out var waiting)) waiting.TrySetResult(outcome.Value);
        }
    }

    private void Received(SKProductsRequest request, ProductsAnswer answer, SKProduct[] products, string[] invalid)
    {
        _requests.Remove(request);
        _requests.Remove(answer);
        if (invalid.Length > 0) Log.Warning("The App Store doesn't know the tips {Ids}", string.Join(", ", invalid));
        var tips = new List<(double Price, TipProduct Tip)>();
        foreach (var product in products)
        {
            _products[product.ProductIdentifier] = product;
            var price = new NSNumberFormatter { NumberStyle = NSNumberFormatterStyle.Currency, Locale = product.PriceLocale }.StringFromNumber(product.Price) ?? "";
            tips.Add((product.Price.DoubleValue, new TipProduct(product.ProductIdentifier, product.LocalizedTitle, price)));
        }
        answer.Done.TrySetResult(tips.OrderBy(t => t.Price).Select(t => t.Tip).ToList());
    }

    private void Failed(SKProductsRequest request, ProductsAnswer answer, NSError error)
    {
        _requests.Remove(request);
        _requests.Remove(answer);
        Log.Warning("Couldn't load the tips: {Error}", error.LocalizedDescription);
        answer.Done.TrySetException(new InvalidOperationException(error.LocalizedDescription));
    }

    private sealed class ProductsAnswer(IosTipJar owner, SKProductsRequest request, TaskCompletionSource<IReadOnlyList<TipProduct>> done) : SKProductsRequestDelegate
    {
        public TaskCompletionSource<IReadOnlyList<TipProduct>> Done { get; } = done;

        public override void ReceivedResponse(SKProductsRequest request_, SKProductsResponse response) =>
            owner.Received(request, this, response.Products ?? [], response.InvalidProducts ?? []);

        public override void RequestFailed(SKRequest request_, NSError error) => owner.Failed(request, this, error);
    }
}
