namespace Northwind.Pricing.Tests;

public class PricingQuoteTests
{
    private static readonly PricingLine[] Order =
    [
        new("VLV-400", 60, 24.50m),
        new("SNS-110", 5, 18.00m),
        new("BRG-204", 12, 7.25m),
    ];

    [Fact]
    public void Without_a_bulk_discount_the_order_is_priced_at_list_price_plus_tax()
    {
        var quote = PricingQuote.Create(Order);

        Assert.False(quote.BulkDiscountApplied);
        Assert.Equal(1647.00m, quote.Subtotal);
        Assert.Equal(0m, quote.Discount);
        Assert.Equal(0.0825m, quote.TaxRate);
        Assert.Equal(135.88m, quote.Tax);
        Assert.Equal(1782.88m, quote.Total);
        Assert.All(quote.Lines, line => Assert.Equal(0m, line.DiscountPercent));
    }

    [Fact]
    public void With_a_bulk_discount_each_line_earns_its_own_tier_and_the_total_drops()
    {
        var quote = PricingQuote.Create(Order, new PricingQuoteOptions { BulkDiscount = BulkDiscountCalculator.Default });

        Assert.True(quote.BulkDiscountApplied);
        Assert.Equal([10m, 0m, 3m], quote.Lines.Select(line => line.DiscountPercent));
        Assert.Equal([147.00m, 0m, 2.61m], quote.Lines.Select(line => line.DiscountAmount));
        Assert.Equal(1647.00m, quote.Subtotal);
        Assert.Equal(149.61m, quote.Discount);
        Assert.Equal(1497.39m, quote.TaxableAmount);
        Assert.Equal(123.53m, quote.Tax);
        Assert.Equal(1620.92m, quote.Total);
    }

    [Fact]
    public void Switching_the_discount_on_changes_the_total_by_more_than_the_discount_alone_because_tax_follows()
    {
        var off = PricingQuote.Create(Order);
        var on = PricingQuote.Create(Order, new PricingQuoteOptions { BulkDiscount = BulkDiscountCalculator.Default });

        Assert.Equal(161.96m, off.Total - on.Total);
        Assert.True(off.Total - on.Total > on.Discount);
    }

    [Fact]
    public void A_cap_lowers_the_discount()
    {
        var capped = new PricingQuoteOptions { BulkDiscount = new BulkDiscountCalculator(maxPercent: 5m) };

        var quote = PricingQuote.Create(Order, capped);

        Assert.Equal([5m, 0m, 3m], quote.Lines.Select(line => line.DiscountPercent));
    }

    [Fact]
    public void Tax_exempt_quotes_pay_no_tax()
    {
        var quote = PricingQuote.Create(
            Order,
            new PricingQuoteOptions { BulkDiscount = BulkDiscountCalculator.Default, TaxExempt = true });

        Assert.True(quote.TaxExempt);
        Assert.Equal(0m, quote.TaxRate);
        Assert.Equal(0m, quote.Tax);
        Assert.Equal(1497.39m, quote.Total);
    }

    [Fact]
    public void Tax_follows_the_region_and_the_region_is_normalised()
    {
        var quote = PricingQuote.Create(
            Order,
            new PricingQuoteOptions { BulkDiscount = BulkDiscountCalculator.Default, TaxRegion = " gb ", Currency = "gbp" });

        Assert.Equal("GB", quote.TaxRegion);
        Assert.Equal("GBP", quote.Currency);
        Assert.Equal(0.20m, quote.TaxRate);
        Assert.Equal(299.48m, quote.Tax);
        Assert.Equal(1796.87m, quote.Total);
    }

    [Fact]
    public void A_custom_tax_calculator_is_used()
    {
        var options = new PricingQuoteOptions
        {
            TaxRegion = "XX",
            TaxCalculator = new TaxCalculator(new Dictionary<string, decimal> { ["XX"] = 0.10m }),
        };

        var quote = PricingQuote.Create([new PricingLine("SKU-1", 2, 50m)], options);

        Assert.Equal(10m, quote.Tax);
        Assert.Equal(110m, quote.Total);
    }

    [Fact]
    public void Quote_reports_the_pricing_version_that_produced_it()
    {
        var quote = PricingQuote.Create(Order);

        Assert.Equal(PricingInfo.Version, quote.PricingVersion);
    }

    [Theory]
    [InlineData(1, 1, 0.01, true)]
    [InlineData(7, 3, 19.99, false)]
    [InlineData(10, 2, 33.33, true)]
    [InlineData(25, 4, 7.77, true)]
    [InlineData(99, 17, 123.45, false)]
    [InlineData(100, 1, 0.99, true)]
    [InlineData(333, 9, 1.11, true)]
    public void Totals_always_add_up(int quantity, int otherQuantity, double price, bool discount)
    {
        var options = new PricingQuoteOptions { BulkDiscount = discount ? BulkDiscountCalculator.Default : null };
        var lines = new[]
        {
            new PricingLine("A", quantity, (decimal)price),
            new PricingLine("B", otherQuantity, (decimal)price * 3),
        };

        var quote = PricingQuote.Create(lines, options);

        Assert.Equal(quote.Subtotal - quote.Discount + quote.Tax, quote.Total);
        Assert.Equal(quote.Lines.Sum(line => line.NetAmount), quote.TaxableAmount);
        Assert.Equal(quote.Lines.Sum(line => line.GrossAmount), quote.Subtotal);
        Assert.InRange(quote.Tax - (quote.TaxableAmount * quote.TaxRate), -0.005m, 0.005m);
    }

    [Fact]
    public void Lines_keep_the_order_they_were_supplied_in()
    {
        var quote = PricingQuote.Create(Order);

        Assert.Equal(["VLV-400", "SNS-110", "BRG-204"], quote.Lines.Select(line => line.Sku));
    }

    [Fact]
    public void Quote_needs_at_least_one_line()
    {
        Assert.Throws<ArgumentException>(() => PricingQuote.Create([]));
    }

    [Fact]
    public void Null_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => PricingQuote.Create(null!));
        Assert.Throws<ArgumentNullException>(() => PricingQuote.Create([null!]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Quantity_below_one_is_rejected(int quantity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PricingQuote.Create([new PricingLine("A", quantity, 1m)]));
    }

    [Fact]
    public void Negative_price_is_rejected_but_a_free_item_is_allowed()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PricingQuote.Create([new PricingLine("A", 1, -0.01m)]));

        var free = PricingQuote.Create([new PricingLine("SAMPLE", 3, 0m)]);
        Assert.Equal(0m, free.Total);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Blank_sku_is_rejected(string sku)
    {
        Assert.Throws<ArgumentException>(() => PricingQuote.Create([new PricingLine(sku, 1, 1m)]));
    }

    [Fact]
    public void Blank_currency_or_region_is_rejected()
    {
        PricingLine[] lines = [new("A", 1, 1m)];

        Assert.Throws<ArgumentException>(() => PricingQuote.Create(lines, new PricingQuoteOptions { Currency = " " }));
        Assert.Throws<ArgumentException>(() => PricingQuote.Create(lines, new PricingQuoteOptions { TaxRegion = "" }));
    }
}
