namespace Northwind.Pricing;

/// <summary>
/// The price of an order: line amounts, bulk discount, tax and total.
/// </summary>
/// <remarks>
/// Tax is charged on the discounted subtotal and rounded once for the whole order, which matches the
/// seed orders: <c>Total = Subtotal - Discount + Tax</c>.
/// </remarks>
public sealed class PricingQuote
{
    private PricingQuote(
        IReadOnlyList<QuoteLine> lines,
        string currency,
        string taxRegion,
        bool taxExempt,
        bool bulkDiscountApplied,
        decimal taxRate,
        decimal subtotal,
        decimal discount,
        decimal tax)
    {
        Lines = lines;
        Currency = currency;
        TaxRegion = taxRegion;
        TaxExempt = taxExempt;
        BulkDiscountApplied = bulkDiscountApplied;
        TaxRate = taxRate;
        Subtotal = subtotal;
        Discount = discount;
        TaxableAmount = subtotal - discount;
        Tax = tax;
        Total = TaxableAmount + tax;
    }

    /// <summary>The priced lines, in the order they were supplied.</summary>
    public IReadOnlyList<QuoteLine> Lines { get; }

    /// <summary>The currency label.</summary>
    public string Currency { get; }

    /// <summary>The tax region the rate was looked up for.</summary>
    public string TaxRegion { get; }

    /// <summary>Whether tax was waived.</summary>
    public bool TaxExempt { get; }

    /// <summary>Whether bulk-discount rules were evaluated (a line can still earn 0%).</summary>
    public bool BulkDiscountApplied { get; }

    /// <summary>The applied tax rate as a fraction; 0 for a tax-exempt quote.</summary>
    public decimal TaxRate { get; }

    /// <summary>The sum of the line gross amounts.</summary>
    public decimal Subtotal { get; }

    /// <summary>The sum of the line discounts.</summary>
    public decimal Discount { get; }

    /// <summary><see cref="Subtotal"/> minus <see cref="Discount"/>.</summary>
    public decimal TaxableAmount { get; }

    /// <summary>The tax, rounded to cents.</summary>
    public decimal Tax { get; }

    /// <summary>The amount to pay: <see cref="TaxableAmount"/> plus <see cref="Tax"/>.</summary>
    public decimal Total { get; }

    /// <summary>The version of Northwind.Pricing that produced the quote.</summary>
    public string PricingVersion => PricingInfo.Version;

    /// <summary>Prices <paramref name="lines"/>.</summary>
    /// <param name="lines">At least one line.</param>
    /// <param name="options">Currency, tax and discount settings; <see langword="null"/> uses the defaults without a bulk discount.</param>
    /// <exception cref="ArgumentException">No lines, a blank SKU, or a blank currency or region.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A quantity below 1 or a negative unit price.</exception>
    public static PricingQuote Create(IEnumerable<PricingLine> lines, PricingQuoteOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        options ??= new PricingQuoteOptions();

        if (string.IsNullOrWhiteSpace(options.Currency))
        {
            throw new ArgumentException("A currency code is required.", nameof(options));
        }

        if (string.IsNullOrWhiteSpace(options.TaxRegion))
        {
            throw new ArgumentException("A tax region is required.", nameof(options));
        }

        var quoteLines = new List<QuoteLine>();
        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            if (string.IsNullOrWhiteSpace(line.Sku))
            {
                throw new ArgumentException("Every line needs a SKU.", nameof(lines));
            }

            if (line.Quantity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.Quantity, $"Quantity for {line.Sku} must be at least 1.");
            }

            if (line.UnitPrice < 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), line.UnitPrice, $"Unit price for {line.Sku} cannot be negative.");
            }

            var gross = Money.Round(line.UnitPrice * line.Quantity);
            var percent = options.BulkDiscount?.GetDiscountPercent(line.Quantity) ?? 0m;
            var discount = Money.Round(gross * percent / 100m);
            quoteLines.Add(new QuoteLine(line.Sku.Trim(), line.Quantity, line.UnitPrice, gross, percent, discount, gross - discount));
        }

        if (quoteLines.Count == 0)
        {
            throw new ArgumentException("A quote needs at least one line.", nameof(lines));
        }

        var subtotal = quoteLines.Sum(line => line.GrossAmount);
        var totalDiscount = quoteLines.Sum(line => line.DiscountAmount);
        var taxCalculator = options.TaxCalculator ?? TaxCalculator.Default;
        var region = options.TaxRegion.Trim().ToUpperInvariant();
        var rate = options.TaxExempt ? 0m : taxCalculator.GetRate(region);
        var tax = options.TaxExempt ? 0m : taxCalculator.Calculate(subtotal - totalDiscount, region);

        return new PricingQuote(
            quoteLines,
            options.Currency.Trim().ToUpperInvariant(),
            region,
            options.TaxExempt,
            options.BulkDiscount is not null,
            rate,
            subtotal,
            totalDiscount,
            tax);
    }
}
