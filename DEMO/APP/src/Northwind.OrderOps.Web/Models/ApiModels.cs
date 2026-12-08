using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Models;

public sealed class ContactApiRequest
{
    public string? Name { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }
}

public sealed class AddressApiRequest
{
    public string? Line1 { get; set; }

    public string? City { get; set; }

    public string? State { get; set; }

    public string? PostalCode { get; set; }

    public string? Country { get; set; }
}

/// <summary>One line of an order; <c>productId</c> and <c>qty</c> are accepted as synonyms of <c>sku</c> and <c>quantity</c>.</summary>
public sealed class OrderLineApiRequest
{
    public string? Sku { get; set; }

    public string? ProductId { get; set; }

    public int? Quantity { get; set; }

    public int? Qty { get; set; }

    public OrderLineRequest ToLine() => new(Sku ?? ProductId, Quantity ?? Qty ?? 1);
}

/// <summary>
/// Body of <c>POST /api/orders</c>. Besides the full shape, a short form works too:
/// <c>{ "customer": "Contoso", "lines": [ { "sku": "VLV-400", "quantity": 12 } ] }</c> or a single <c>sku</c> and <c>quantity</c>.
/// Missing contact and address are taken from the customer's latest order, or from a demo placeholder.
/// </summary>
public sealed class OrderApiRequest
{
    public string? CustomerName { get; set; }

    public string? Customer { get; set; }

    public ContactApiRequest? Contact { get; set; }

    public AddressApiRequest? ShippingAddress { get; set; }

    public List<OrderLineApiRequest>? Lines { get; set; }

    public List<OrderLineApiRequest>? Items { get; set; }

    public string? Sku { get; set; }

    public string? ProductId { get; set; }

    public int? Quantity { get; set; }

    public int? Qty { get; set; }

    public string? Notes { get; set; }

    public string? AttachmentFile { get; set; }

    public static ContactInfo DefaultContact { get; } = new("Demo Contact", "demo@northwind.example", null);

    public static ShippingAddress DefaultAddress { get; } = new("1 Demo Way", "Austin", "TX", "78701", "US");

    public OrderRequest ToRequest(Order? latestOrderOfCustomer)
    {
        var lines = (Lines ?? Items)?.Select(line => line.ToLine()).ToList();
        if (lines is null && (Sku is not null || ProductId is not null))
        {
            lines = [new OrderLineRequest(Sku ?? ProductId, Quantity ?? Qty ?? 1)];
        }

        var contact = Contact is null
            ? latestOrderOfCustomer?.Contact ?? DefaultContact
            : new ContactInfo(Contact.Name ?? string.Empty, Contact.Email ?? string.Empty, Contact.Phone);

        var address = ShippingAddress is null
            ? latestOrderOfCustomer?.ShippingAddress ?? DefaultAddress
            : new ShippingAddress(
                ShippingAddress.Line1 ?? string.Empty,
                ShippingAddress.City ?? string.Empty,
                ShippingAddress.State ?? string.Empty,
                ShippingAddress.PostalCode ?? string.Empty,
                ShippingAddress.Country ?? string.Empty);

        return new OrderRequest(CustomerName ?? Customer, contact, address, lines, Notes, AttachmentFile);
    }
}

public sealed class QuoteApiRequest
{
    public List<OrderLineApiRequest>? Lines { get; set; }

    public string? TaxRegion { get; set; }
}

public sealed record QuoteLineResponse(
    string Sku,
    string Name,
    int Quantity,
    decimal UnitPrice,
    decimal GrossAmount,
    decimal DiscountPercent,
    decimal DiscountAmount,
    decimal NetAmount,
    int StockOnHand,
    int LeadTimeDays);

/// <summary>What the express form shows while the user types: the same numbers an order would be stored with.</summary>
public sealed record QuoteResponse(
    string Currency,
    string TaxRegion,
    decimal TaxRate,
    bool BulkDiscountEnabled,
    bool BulkDiscountApplied,
    decimal Subtotal,
    decimal Discount,
    decimal Tax,
    decimal Total,
    string PricingVersion,
    IReadOnlyList<QuoteLineResponse> Lines)
{
    public static QuoteResponse From(OrderQuote quote) => new(
        quote.Pricing.Currency,
        quote.Pricing.TaxRegion,
        quote.Pricing.TaxRate,
        quote.BulkDiscountEnabled,
        quote.Pricing.Discount > 0m,
        quote.Pricing.Subtotal,
        quote.Pricing.Discount,
        quote.Pricing.Tax,
        quote.Pricing.Total,
        quote.Pricing.PricingVersion,
        quote.Lines.Select(line => new QuoteLineResponse(
            line.Item.Sku,
            line.Item.Name,
            line.Pricing.Quantity,
            line.Pricing.UnitPrice,
            line.Pricing.GrossAmount,
            line.Pricing.DiscountPercent,
            line.Pricing.DiscountAmount,
            line.Pricing.NetAmount,
            line.Item.StockOnHand,
            line.Item.LeadTimeDays)).ToList());
}

public sealed record AttachmentResponse(
    string Id,
    string Name,
    string FileName,
    string? OriginalName,
    string ContentType,
    long Length,
    DateTimeOffset? LastModified,
    bool IsSample,
    string Url,
    string DownloadUrl,
    string Href)
{
    public static AttachmentResponse From(AttachmentInfo info, string baseUrl)
    {
        var url = $"{baseUrl}/{Uri.EscapeDataString(info.Name)}";
        return new AttachmentResponse(info.Name, info.Name, info.Name, info.OriginalName, info.ContentType, info.Length, info.LastModified, info.IsSample, url, url, url);
    }
}

/// <summary>Controls for <c>POST /api/diagnostics/simulate</c>.</summary>
public sealed class SimulationRequest
{
    /// <summary><c>none</c>, <c>error</c>, <c>http500</c> or <c>exception</c>.</summary>
    public string? Fault { get; set; }

    public int? DelayMs { get; set; }

    public int? StatusCode { get; set; }

    public double? FailureRate { get; set; }

    public bool? ThrowException { get; set; }
}
