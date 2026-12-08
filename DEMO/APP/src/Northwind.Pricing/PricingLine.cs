namespace Northwind.Pricing;

/// <summary>One requested line of a quote.</summary>
/// <param name="Sku">Stock-keeping unit, for example <c>VLV-400</c>.</param>
/// <param name="Quantity">Units requested, at least 1.</param>
/// <param name="UnitPrice">List price of one unit, zero or more.</param>
public sealed record PricingLine(string Sku, int Quantity, decimal UnitPrice);

/// <summary>A priced quote line.</summary>
/// <param name="Sku">Stock-keeping unit.</param>
/// <param name="Quantity">Units priced.</param>
/// <param name="UnitPrice">List price of one unit.</param>
/// <param name="GrossAmount">Quantity times unit price, rounded to cents.</param>
/// <param name="DiscountPercent">Bulk discount percentage applied to the line (0 when no discount applies).</param>
/// <param name="DiscountAmount">Bulk discount on the line, rounded to cents.</param>
/// <param name="NetAmount">Gross amount minus the line discount.</param>
public sealed record QuoteLine(
    string Sku,
    int Quantity,
    decimal UnitPrice,
    decimal GrossAmount,
    decimal DiscountPercent,
    decimal DiscountAmount,
    decimal NetAmount);
