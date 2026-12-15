using Contoso.eShop.Core;

namespace Contoso.eShop.UnitTests;

public sealed class PricingRulesTests
{
    [Fact]
    public void QuoteUsesQuantitiesAndPricesRatherThanSuppliedLineTotals()
    {
        OrderItem[] items =
        [
            new("ESH-001", 2, 100m, 1m),
            new("ESH-002", 1, 50m, 1m),
        ];

        var quote = PricingRules.Quote(items, "FREESHIP10", freeShippingBanner: true);

        Assert.Equal(24.69m, PricingRules.LineTotal(12.345m, 2));
        Assert.Equal(250m, quote.Subtotal);
        Assert.Equal(25m, quote.Discount);
        Assert.Equal(18.56m, quote.Tax);
        Assert.Equal(0m, quote.Shipping);
        Assert.Equal(243.56m, quote.Total);
    }

    [Fact]
    public void DiscountAndTaxRoundMidpointsAwayFromZero()
    {
        var discount = PricingRules.Quote([new OrderItem("A", 1, 0.05m, 0.05m)], "FREESHIP10", false);
        var tax = PricingRules.Quote([new OrderItem("A", 1, 2m, 2m)], null, false);

        Assert.Equal(0.01m, discount.Discount);
        Assert.Equal(12.04m, discount.Total);
        Assert.Equal(0.17m, tax.Tax);
        Assert.Equal(14.17m, tax.Total);
    }

    [Fact]
    public void FreeShippingRequiresBannerAndDiscountedSubtotalAtLeast150()
    {
        var boundary = new[] { new OrderItem("A", 1, 150m, 150m) };

        Assert.Equal(0m, PricingRules.Quote(boundary, null, true).Shipping);
        Assert.Equal(12m, PricingRules.Quote(boundary, null, false).Shipping);
        Assert.Equal(12m, PricingRules.Quote(boundary, "FREESHIP10", true).Shipping);
        Assert.Equal(12m, PricingRules.Quote([new("A", 1, 149.99m, 149.99m)], null, true).Shipping);
    }
}
