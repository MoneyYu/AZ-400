namespace Contoso.eShop.Core;

public static class PricingRules
{
    public const decimal TaxRate = 0.0825m;

    public static decimal LineTotal(decimal unitPrice, int quantity) => unitPrice * quantity;

    public static PricingQuote Quote(IEnumerable<OrderItem> items, string? promoCode, bool freeShippingBanner)
    {
        ArgumentNullException.ThrowIfNull(items);

        var subtotal = items.Sum(item => LineTotal(item.UnitPrice, item.Quantity));
        var discount = string.Equals(promoCode?.Trim(), "FREESHIP10", StringComparison.OrdinalIgnoreCase)
            ? decimal.Round(subtotal * 0.10m, 2, MidpointRounding.AwayFromZero)
            : 0m;
        var discountedSubtotal = subtotal - discount;
        var tax = decimal.Round(discountedSubtotal * TaxRate, 2, MidpointRounding.AwayFromZero);
        var shipping = freeShippingBanner && discountedSubtotal >= 150m ? 0m : 12m;
        return new PricingQuote(subtotal, discount, tax, shipping, discountedSubtotal + tax + shipping);
    }
}
