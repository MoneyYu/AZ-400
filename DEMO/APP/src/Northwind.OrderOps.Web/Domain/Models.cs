using System.Text.Json.Serialization;

namespace Northwind.OrderOps.Web.Domain;

public enum StockLevel
{
    InStock,
    Low,
    OutOfStock,
}

/// <summary>A part in the catalog. Property names match <c>sample-data\seed-catalog.json</c>.</summary>
public sealed record CatalogItem(
    string Id,
    string Sku,
    string Name,
    string Category,
    string Description,
    decimal UnitPrice,
    int StockOnHand,
    int ReorderPoint,
    int LeadTimeDays,
    string? ImageFile)
{
    public StockLevel Stock =>
        StockOnHand <= 0 ? StockLevel.OutOfStock : StockOnHand <= ReorderPoint ? StockLevel.Low : StockLevel.InStock;
}

public static class OrderStatuses
{
    public const string Pending = "Pending";
    public const string Processing = "Processing";
    public const string Shipped = "Shipped";
    public const string Delivered = "Delivered";
    public const string Cancelled = "Cancelled";

    public static IReadOnlyList<string> All { get; } = [Pending, Processing, Shipped, Delivered, Cancelled];

    public static bool IsOpen(string status) =>
        string.Equals(status, Pending, StringComparison.OrdinalIgnoreCase) || string.Equals(status, Processing, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One order line. <c>LineTotal</c> is the gross amount; discounts are recorded per order (and per line for new orders).</summary>
public sealed record OrderLine(
    string Sku,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal,
    decimal? DiscountPercent = null,
    decimal? DiscountAmount = null);

public sealed record ContactInfo(string Name, string Email, string? Phone);

public sealed record ShippingAddress(string Line1, string City, string State, string PostalCode, string Country)
{
    /// <summary>Region code for <see cref="Northwind.Pricing.TaxCalculator"/>, e.g. <c>US-TX</c>.</summary>
    public string TaxRegion =>
        string.IsNullOrWhiteSpace(State) ? Country.Trim().ToUpperInvariant() : $"{Country.Trim().ToUpperInvariant()}-{State.Trim().ToUpperInvariant()}";
}

/// <summary>
/// An order. The first block of properties is the seed schema; the rest is added to orders created by this app.
/// </summary>
public sealed record Order(
    string Id,
    DateOnly OrderDate,
    string CustomerName,
    string Status,
    ContactInfo Contact,
    ShippingAddress ShippingAddress,
    IReadOnlyList<OrderLine> LineItems,
    decimal Subtotal,
    decimal Discount,
    decimal Tax,
    decimal Total,
    string? AttachmentFile,
    DateTimeOffset? CreatedUtc = null,
    string? CreatedBy = null,
    bool BulkDiscountApplied = false,
    string? PricingVersion = null,
    string? Notes = null)
{
    public decimal TaxableAmount => Subtotal - Discount;

    [JsonIgnore]
    public bool CreatedByThisApp => CreatedUtc is not null;
}
