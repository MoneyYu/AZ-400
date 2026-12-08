using System.Net.Mail;
using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Telemetry;
using Northwind.Pricing;

namespace Northwind.OrderOps.Web.Services;

/// <param name="Sku">Catalog SKU; matched ignoring case.</param>
/// <param name="Quantity">Units, 1 to <see cref="OrderService.MaxQuantity"/>.</param>
public sealed record OrderLineRequest(string? Sku, int Quantity);

public sealed record OrderRequest(
    string? CustomerName,
    ContactInfo? Contact,
    ShippingAddress? ShippingAddress,
    IReadOnlyList<OrderLineRequest>? Lines,
    string? Notes = null,
    string? AttachmentFile = null);

public sealed record QuotedLine(CatalogItem Item, QuoteLine Pricing);

/// <summary>A priced basket: the <see cref="PricingQuote"/> plus the catalog item behind each line.</summary>
public sealed record OrderQuote(PricingQuote Pricing, IReadOnlyList<QuotedLine> Lines, bool BulkDiscountEnabled);

/// <summary>Validates, prices and stores orders. Prices come from <c>Northwind.Pricing</c>; the bulk discount follows the feature flag.</summary>
public sealed class OrderService(
    CatalogService catalog,
    IOrderRepository orders,
    IAttachmentStore attachments,
    FeatureGate features,
    IOptionsMonitor<OrderOpsOptions> options,
    TimeProvider clock,
    OrderOpsMetrics metrics,
    ILogger<OrderService> logger)
{
    public const int MaxLines = 50;
    public const int MaxQuantity = 10_000;

    private const int IdAttempts = 5;

    public async Task<IReadOnlyList<Order>> ListAsync(string? status = null, string? customer = null, int? take = null, CancellationToken cancellationToken = default)
    {
        IEnumerable<Order> result = await orders.ListAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(status))
        {
            result = result.Where(order => string.Equals(order.Status, status.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(customer))
        {
            result = result.Where(order => order.CustomerName.Contains(customer.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        return take is > 0 ? result.Take(take.Value).ToList() : result.ToList();
    }

    public Task<Order?> FindAsync(string id, CancellationToken cancellationToken = default) => orders.FindAsync(OrderIds.Canonical(id), cancellationToken);

    /// <summary>The newest order of a customer, used to prefill the express form.</summary>
    public async Task<Order?> FindLatestForCustomerAsync(string customerName, CancellationToken cancellationToken = default) =>
        (await orders.ListAsync(cancellationToken))
            .FirstOrDefault(order => string.Equals(order.CustomerName, customerName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Prices a basket without storing it. The flag is read but not counted as a feature use.</summary>
    public async Task<ServiceResult<OrderQuote>> QuoteAsync(IReadOnlyList<OrderLineRequest>? lines, string? taxRegion = null, CancellationToken cancellationToken = default)
    {
        var errors = new ErrorBag();
        var merged = await ValidateLinesAsync(lines, errors, cancellationToken);
        if (errors.Any)
        {
            return ServiceResult<OrderQuote>.Failure(errors.ToDictionary());
        }

        var bulk = await features.IsEnabledAsync(FeatureNames.BulkDiscountCalculator, cancellationToken);
        return ServiceResult<OrderQuote>.Success(BuildQuote(merged, taxRegion, bulk));
    }

    /// <summary>Validates a whole order and prices it for the review step. Nothing is stored.</summary>
    public async Task<ServiceResult<OrderQuote>> PreviewAsync(OrderRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new ErrorBag();
        var merged = await ValidateRequestAsync(request, errors, cancellationToken);
        if (errors.Any)
        {
            return ServiceResult<OrderQuote>.Failure(errors.ToDictionary());
        }

        var bulk = await features.IsEnabledAsync(FeatureNames.BulkDiscountCalculator, cancellationToken);
        return ServiceResult<OrderQuote>.Success(BuildQuote(merged, request.ShippingAddress!.TaxRegion, bulk));
    }

    public async Task<ServiceResult<Order>> PlaceAsync(OrderRequest request, string? createdBy = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new ErrorBag();
        var merged = await ValidateRequestAsync(request, errors, cancellationToken);
        if (errors.Any)
        {
            return ServiceResult<Order>.Failure(errors.ToDictionary());
        }

        using var activity = OrderOpsTelemetry.Source.StartActivity("orders.place");

        var bulk = await features.UseAsync(FeatureNames.BulkDiscountCalculator, cancellationToken);
        var address = Normalize(request.ShippingAddress!);
        var quote = BuildQuote(merged, address.TaxRegion, bulk);
        var now = clock.GetUtcNow();
        var persona = createdBy ?? features.Persona.Id;

        var order = new Order(
            Id: string.Empty,
            OrderDate: DateOnly.FromDateTime(now.UtcDateTime),
            CustomerName: request.CustomerName!.Trim(),
            Status: OrderStatuses.Pending,
            Contact: new ContactInfo(request.Contact!.Name.Trim(), request.Contact.Email.Trim(), string.IsNullOrWhiteSpace(request.Contact.Phone) ? null : request.Contact.Phone.Trim()),
            ShippingAddress: address,
            LineItems: quote.Lines
                .Select(line => new OrderLine(line.Pricing.Sku, line.Pricing.Quantity, line.Pricing.UnitPrice, line.Pricing.GrossAmount, line.Pricing.DiscountPercent, line.Pricing.DiscountAmount))
                .ToList(),
            Subtotal: quote.Pricing.Subtotal,
            Discount: quote.Pricing.Discount,
            Tax: quote.Pricing.Tax,
            Total: quote.Pricing.Total,
            AttachmentFile: string.IsNullOrWhiteSpace(request.AttachmentFile) ? null : request.AttachmentFile.Trim(),
            CreatedUtc: now,
            CreatedBy: persona,
            // PricingQuote.BulkDiscountApplied only says the rules ran; the order records whether they took anything off.
            BulkDiscountApplied: quote.Pricing.Discount > 0m,
            PricingVersion: quote.Pricing.PricingVersion,
            Notes: string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim());

        for (var attempt = 1; attempt <= IdAttempts; attempt++)
        {
            var existing = await orders.ListAsync(cancellationToken);
            var candidate = order with { Id = OrderIds.Next(existing.Select(item => item.Id), now.Year) };

            if (await orders.TryAddAsync(candidate, cancellationToken))
            {
                metrics.OrderCreated(persona, candidate.BulkDiscountApplied, candidate.Total, candidate.Discount);
                activity?.SetTag("orderops.order.id", candidate.Id);
                activity?.SetTag("orderops.order.total", (double)candidate.Total);
                activity?.SetTag("orderops.order.lines", candidate.LineItems.Count);
                activity?.SetTag("orderops.order.bulk_discount", candidate.BulkDiscountApplied);

                logger.LogInformation(
                    "Order {orderId} placed by {persona}: {lineCount} lines, discount {discount}, total {total}.",
                    candidate.Id,
                    persona,
                    candidate.LineItems.Count,
                    candidate.Discount,
                    candidate.Total);

                return ServiceResult<Order>.Success(candidate);
            }

            logger.LogWarning("Order id {orderId} was taken by a concurrent order (attempt {attempt}).", candidate.Id, attempt);
        }

        return ServiceResult<Order>.Failure("order", "An order number could not be allocated. Please try again.");
    }

    private async Task<IReadOnlyList<(CatalogItem Item, int Quantity)>> ValidateRequestAsync(OrderRequest request, ErrorBag errors, CancellationToken cancellationToken)
    {
        ValidateHeader(request, errors);
        var merged = await ValidateLinesAsync(request.Lines, errors, cancellationToken);
        await ValidateAttachmentAsync(request.AttachmentFile, errors, cancellationToken);
        return merged;
    }

    private OrderQuote BuildQuote(IReadOnlyList<(CatalogItem Item, int Quantity)> merged, string? taxRegion, bool bulkDiscountEnabled)
    {
        var current = options.CurrentValue;
        var pricing = PricingQuote.Create(
            merged.Select(line => new PricingLine(line.Item.Sku, line.Quantity, line.Item.UnitPrice)),
            new PricingQuoteOptions
            {
                TaxRegion = string.IsNullOrWhiteSpace(taxRegion) ? current.DefaultTaxRegion : taxRegion,
                BulkDiscount = bulkDiscountEnabled ? new BulkDiscountCalculator(maxPercent: Math.Clamp(current.MaxBulkDiscountPercent, 0m, 100m)) : null,
            });

        var lines = pricing.Lines
            .Select((line, index) => new QuotedLine(merged[index].Item, line))
            .ToList();

        return new OrderQuote(pricing, lines, bulkDiscountEnabled);
    }

    private async Task<IReadOnlyList<(CatalogItem Item, int Quantity)>> ValidateLinesAsync(IReadOnlyList<OrderLineRequest>? lines, ErrorBag errors, CancellationToken cancellationToken)
    {
        if (lines is null || lines.Count == 0)
        {
            errors.Add("lines", "Add at least one line.");
            return [];
        }

        if (lines.Count > MaxLines)
        {
            errors.Add("lines", $"An order can have at most {MaxLines} lines.");
            return [];
        }

        var items = await catalog.ListAsync(cancellationToken);
        var merged = new List<(CatalogItem Item, int Quantity)>();

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var key = $"lines[{index}]";

            if (string.IsNullOrWhiteSpace(line.Sku))
            {
                errors.Add($"{key}.sku", $"Line {index + 1}: choose a product.");
                continue;
            }

            var item = items.FirstOrDefault(candidate => string.Equals(candidate.Sku, line.Sku.Trim(), StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                errors.Add($"{key}.sku", $"Line {index + 1}: '{line.Sku.Trim()}' is not in the catalog.");
                continue;
            }

            if (line.Quantity is < 1 or > MaxQuantity)
            {
                errors.Add($"{key}.quantity", $"Line {index + 1}: quantity for {item.Sku} must be between 1 and {MaxQuantity:N0}.");
                continue;
            }

            var existing = merged.FindIndex(entry => entry.Item.Sku == item.Sku);
            if (existing >= 0)
            {
                merged[existing] = (item, merged[existing].Quantity + line.Quantity);
                if (merged[existing].Quantity > MaxQuantity)
                {
                    errors.Add($"{key}.quantity", $"The combined quantity for {item.Sku} cannot exceed {MaxQuantity:N0}.");
                }
            }
            else
            {
                merged.Add((item, line.Quantity));
            }
        }

        return merged;
    }

    private static void ValidateHeader(OrderRequest request, ErrorBag errors)
    {
        Require(errors, "customerName", "Customer name", request.CustomerName, 120);

        if (request.Contact is null)
        {
            errors.Add("contact", "Contact details are required.");
        }
        else
        {
            Require(errors, "contact.name", "Contact name", request.Contact.Name, 120);
            if (Require(errors, "contact.email", "Contact email", request.Contact.Email, 254) && !IsEmail(request.Contact.Email))
            {
                errors.Add("contact.email", "Contact email is not a valid address.");
            }

            if (request.Contact.Phone?.Length > 40)
            {
                errors.Add("contact.phone", "Contact phone is longer than 40 characters.");
            }
        }

        if (request.ShippingAddress is null)
        {
            errors.Add("shippingAddress", "A shipping address is required.");
        }
        else
        {
            var address = request.ShippingAddress;
            Require(errors, "shippingAddress.line1", "Address line", address.Line1, 120);
            Require(errors, "shippingAddress.city", "City", address.City, 80);
            Require(errors, "shippingAddress.postalCode", "Postal code", address.PostalCode, 20);

            if (address.State?.Length > 40)
            {
                errors.Add("shippingAddress.state", "State is longer than 40 characters.");
            }

            if (address.Country?.Trim() is not { Length: 2 } country || !country.All(char.IsAsciiLetter))
            {
                errors.Add("shippingAddress.country", "Country must be a two-letter code such as US.");
            }
        }

        if (request.Notes?.Length > 500)
        {
            errors.Add("notes", "Notes are longer than 500 characters.");
        }
    }

    private async Task ValidateAttachmentAsync(string? attachmentFile, ErrorBag errors, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(attachmentFile))
        {
            return;
        }

        var name = attachmentFile.Trim();
        if (!AttachmentRules.IsSafeName(name))
        {
            errors.Add("attachmentFile", "The attachment name is not valid.");
            return;
        }

        await using var content = await attachments.OpenAsync(name, cancellationToken);
        if (content is null)
        {
            errors.Add("attachmentFile", $"The attachment '{name}' does not exist. Upload it first.");
        }
    }

    private static bool Require(ErrorBag errors, string key, string label, string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(key, $"{label} is required.");
            return false;
        }

        if (value.Trim().Length > maxLength)
        {
            errors.Add(key, $"{label} is longer than {maxLength} characters.");
            return false;
        }

        return true;
    }

    private static bool IsEmail(string value) =>
        value.Trim() is { Length: > 2 } trimmed
        && !trimmed.Contains(' ', StringComparison.Ordinal)
        && MailAddress.TryCreate(trimmed, out var parsed)
        && parsed.Address == trimmed
        && parsed.Host.Contains('.', StringComparison.Ordinal);

    private static ShippingAddress Normalize(ShippingAddress address) => new(
        address.Line1.Trim(),
        address.City.Trim(),
        (address.State ?? string.Empty).Trim().ToUpperInvariant(),
        address.PostalCode.Trim(),
        address.Country.Trim().ToUpperInvariant());
}
