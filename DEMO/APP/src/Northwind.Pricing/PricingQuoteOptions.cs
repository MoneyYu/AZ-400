namespace Northwind.Pricing;

/// <summary>Settings for <see cref="PricingQuote.Create"/>.</summary>
public sealed record PricingQuoteOptions
{
    /// <summary>ISO 4217 currency code. It is a label only; no conversion happens.</summary>
    public string Currency { get; init; } = "USD";

    /// <summary>Tax region such as <c>US-TX</c>. See <see cref="TaxCalculator"/>.</summary>
    public string TaxRegion { get; init; } = "US-TX";

    /// <summary>When <see langword="true"/> no tax is charged.</summary>
    public bool TaxExempt { get; init; }

    /// <summary>
    /// The bulk-discount rules to apply, or <see langword="null"/> for list prices (feature flag off).
    /// </summary>
    public BulkDiscountCalculator? BulkDiscount { get; init; }

    /// <summary>Tax rules, or <see langword="null"/> for <see cref="TaxCalculator.Default"/>.</summary>
    public TaxCalculator? TaxCalculator { get; init; }
}
