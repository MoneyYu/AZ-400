namespace Contoso.eShop.Core;

public sealed record PricingQuote(decimal Subtotal, decimal Discount, decimal Tax, decimal Shipping, decimal Total);
