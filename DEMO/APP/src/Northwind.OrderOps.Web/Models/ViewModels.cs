using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Services;
using Northwind.Pricing;

namespace Northwind.OrderOps.Web.Models;

public sealed record ProductStat(string Sku, string Name, int Quantity);

public sealed record DashboardViewModel(
    DemoPersona Persona,
    FeatureStates Features,
    int TotalOrders,
    int OpenOrders,
    decimal Revenue,
    int CatalogItems,
    int LowStockCount,
    IReadOnlyList<CatalogItem> LowStock,
    IReadOnlyList<Order> RecentOrders,
    IReadOnlyDictionary<string, int> StatusCounts,
    IReadOnlyList<ProductStat> TopProducts,
    Order? PersonaLastOrder,
    int PersonaOrderCount);

public sealed record CatalogIndexViewModel(
    PagedResult<CatalogItem> Page,
    IReadOnlyList<string> Categories,
    string? Query,
    string? Category,
    bool InStockOnly,
    bool Express);

public sealed record CatalogDetailsViewModel(
    CatalogItem Item,
    IReadOnlyList<Order> RecentOrders,
    bool BulkDiscountEnabled,
    IReadOnlyList<BulkDiscountTier> Tiers,
    decimal MaxPercent,
    bool Express);

public sealed record OrdersIndexViewModel(
    PagedResult<Order> Page,
    string? Status,
    string? Customer,
    bool MineOnly,
    DemoPersona Persona);

public sealed record OrderDetailsViewModel(
    Order Order,
    AttachmentInfo? Attachment,
    IReadOnlyDictionary<string, CatalogItem> Products,
    bool JustPlaced);

public sealed class OrderFormLine
{
    public string? Sku { get; set; }

    public int? Quantity { get; set; }
}

/// <summary>The fields of the new-order form (classic and express share them).</summary>
public sealed class OrderFormModel
{
    public string? CustomerName { get; set; }

    public string? ContactName { get; set; }

    public string? ContactEmail { get; set; }

    public string? ContactPhone { get; set; }

    public string? AddressLine1 { get; set; }

    public string? City { get; set; }

    public string? State { get; set; }

    public string? PostalCode { get; set; }

    public string? Country { get; set; } = "US";

    public string? Notes { get; set; }

    public string? AttachmentFile { get; set; }

    public List<OrderFormLine> Lines { get; set; } = [];

    /// <summary>Turns the form into a service request. Rows without a quantity are dropped from the express grid.</summary>
    public OrderRequest ToRequest(bool dropRowsWithoutQuantity)
    {
        var lines = Lines
            .Where(line => !string.IsNullOrWhiteSpace(line.Sku))
            .Where(line => !dropRowsWithoutQuantity || line.Quantity is > 0)
            .Select(line => new OrderLineRequest(line.Sku, line.Quantity ?? 0))
            .ToList();

        return new OrderRequest(
            CustomerName,
            new ContactInfo(ContactName ?? string.Empty, ContactEmail ?? string.Empty, ContactPhone),
            new ShippingAddress(AddressLine1 ?? string.Empty, City ?? string.Empty, State ?? string.Empty, PostalCode ?? string.Empty, Country ?? string.Empty),
            lines,
            Notes,
            AttachmentFile);
    }

    public static OrderFormModel ForCustomer(DemoPersona persona, Order? latest)
    {
        var form = new OrderFormModel { CustomerName = persona.CustomerName };
        if (latest is not null)
        {
            form.ContactName = latest.Contact.Name;
            form.ContactEmail = latest.Contact.Email;
            form.ContactPhone = latest.Contact.Phone;
            form.AddressLine1 = latest.ShippingAddress.Line1;
            form.City = latest.ShippingAddress.City;
            form.State = latest.ShippingAddress.State;
            form.PostalCode = latest.ShippingAddress.PostalCode;
            form.Country = latest.ShippingAddress.Country;
        }

        return form;
    }

    public int QuantityOf(string sku) =>
        Lines.Where(line => string.Equals(line.Sku, sku, StringComparison.OrdinalIgnoreCase)).Sum(line => line.Quantity ?? 0);
}

public sealed record OrderFormViewModel(
    OrderFormModel Form,
    IReadOnlyList<CatalogItem> Catalog,
    IReadOnlyList<AttachmentInfo> Attachments,
    bool Express,
    IReadOnlyDictionary<string, string[]> Errors,
    string? PrefilledFrom = null,
    string? PreviewVariant = null,
    string? ExperimentRunId = null)
{
    public bool HasErrors => Errors.Count > 0;

    // Keys come from the service (lines[0].quantity) and from model binding (lines[0].Quantity).
    public string? ErrorFor(string key) =>
        Errors.FirstOrDefault(pair => string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } messages ? messages[0] : null;

    public IEnumerable<string> AllErrors => Errors.Values.SelectMany(messages => messages);
}

public sealed record OrderReviewViewModel(OrderFormModel Form, OrderQuote Quote, string? AttachmentName, string? PreviewVariant, string? ExperimentRunId);

public sealed record AttachmentsViewModel(
    IReadOnlyList<AttachmentInfo> Items,
    long MaxUploadBytes,
    IReadOnlyDictionary<string, string[]> Errors);

public sealed record AttachmentPreviewViewModel(AttachmentInfo Info, IReadOnlyList<Order> LinkedOrders, bool JustUploaded);

public sealed record FlagsViewModel(IReadOnlyList<FlagRow> Rows, FeatureStates Current, CheckoutExperimentReport Experiment);

public sealed record KeyVaultViewModel(KeyVaultStatus Status, bool AppConfigurationConnected, string? SiteBanner);

public sealed record DiagnosticsViewModel(bool Enabled, int MaxDelayMs, IReadOnlyList<string> Faults, IReadOnlyList<int> StatusCodes);

public sealed record ErrorViewModel(int StatusCode, string Title, string Message, string? TraceId);
