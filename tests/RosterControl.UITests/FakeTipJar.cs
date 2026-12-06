using RosterControl.UI.Services;

namespace RosterControl.UITests;

/// <summary>
/// The store's tips in memory. Off by default (the tests run as the Windows app, which links to GitHub Sponsors); a test
/// turns it on to see the iOS tip sheet.
/// </summary>
public sealed class FakeTipJar : ITipJar
{
    public bool IsSupported { get; set; }
    public bool CanPay { get; set; } = true;
    public bool FailLoading { get; set; }
    public TipOutcome NextOutcome { get; set; } = TipOutcome.Thanked;
    public List<string> Tipped { get; } = [];

    public Task<IReadOnlyList<TipProduct>> GetTipsAsync(CancellationToken ct = default)
    {
        if (FailLoading) throw new InvalidOperationException("No connection");
        return Task.FromResult<IReadOnlyList<TipProduct>>(
        [
            new(ITipJar.ProductIds[0], "Small tip", "$2.99"),
            new(ITipJar.ProductIds[1], "Medium tip", "$4.99"),
            new(ITipJar.ProductIds[2], "Large tip", "$9.99"),
        ]);
    }

    public Task<TipOutcome> TipAsync(string productId)
    {
        if (NextOutcome == TipOutcome.Thanked) Tipped.Add(productId);
        return Task.FromResult(NextOutcome);
    }
}
