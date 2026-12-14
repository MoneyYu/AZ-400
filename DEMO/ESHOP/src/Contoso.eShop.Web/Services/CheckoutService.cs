using System.Security.Cryptography;
using System.Text.Json;
using Contoso.eShop.Core;
using Contoso.eShop.Hosting;
using Contoso.eShop.Web.Models;
using Microsoft.AspNetCore.DataProtection;

namespace Contoso.eShop.Web.Services;

public sealed class CheckoutService(
    IDataProtectionProvider protection,
    VisitorSession visitor,
    BasketService baskets,
    IEshopStore store,
    FeatureFlags flags,
    ExperimentSummary summary,
    VisitorOperationLocks locks)
{
    private readonly ITimeLimitedDataProtector _protector =
        protection.CreateProtector("Contoso.eShop.Checkout.v2").ToTimeLimitedDataProtector();
    public CheckoutTicket Begin(HttpContext context, BasketPage basket)
    {
        var visitorId = visitor.GetId(context);
        var preview = context.Request.Query["variant"].ToString().Trim().ToUpperInvariant();
        var isPreview = preview is "A" or "B";
        var measured = flags.ExperimentEnabled && !isPreview;
        var runId = isPreview ? "preview" : measured ? flags.ExperimentRunId : "flag-mode";
        var variant = isPreview
            ? $"Variant{preview}"
            : measured
                ? ExperimentAllocator.Allocate(runId, visitorId)
                : flags.IsEnabled("CheckoutV2Experiment", Personas.Current(context)) ? "VariantB" : "VariantA";

        if (measured)
        {
            summary.Impression(runId, visitorId, variant);
        }

        return new CheckoutTicket(visitorId, variant, runId, measured, isPreview, "start", basket.Revision, Fingerprint(basket), null);
    }

    public string Protect(CheckoutTicket ticket) =>
        _protector.Protect(JsonSerializer.Serialize(ticket), TimeSpan.FromHours(2));

    public CheckoutTicket? Read(HttpContext context, string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            var ticket = JsonSerializer.Deserialize<CheckoutTicket>(_protector.Unprotect(token));
            return ticket is not null &&
                string.Equals(ticket.VisitorId, visitor.GetId(context), StringComparison.Ordinal) &&
                ticket.Variant is "VariantA" or "VariantB" &&
                ticket.Stage is "start" or "review" &&
                ticket.BasketRevision >= 0
                    ? ticket : null;
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    public static bool Matches(CheckoutTicket ticket, BasketPage basket) =>
        basket.Lines.Count > 0 && ticket.BasketRevision == basket.Revision &&
        string.Equals(ticket.BasketFingerprint, Fingerprint(basket), StringComparison.Ordinal);

    public async Task<Order?> GetExistingAsync(HttpContext context, CheckoutTicket ticket, CancellationToken cancellationToken)
    {
        var key = PurchaseKey(ticket);
        var existing = await store.GetOrderByPurchaseKeyAsync(key, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        var result = await store.PlaceOrderOnceAsync(existing, key, ticket.VisitorId, ticket.BasketRevision, cancellationToken);
        if (result.BasketCleared)
        {
            BasketService.SetPromo(context, null);
        }

        return result.Order;
    }

    public Task<Order?> PlaceAsync(HttpContext context, CheckoutTicket ticket, CheckoutInput input, CancellationToken cancellationToken) =>
        locks.RunAsync<Order?>(ticket.VisitorId, async () =>
        {
            var existing = await GetExistingAsync(context, ticket, cancellationToken);
            if (existing is not null)
            {
                return existing;
            }

            var basket = await baskets.GetPageAsync(context, cancellationToken);
            if (!Matches(ticket, basket) || basket.Lines.Any(line => line.Quantity > line.Product.StockOnHand))
            {
                return await GetExistingAsync(context, ticket, cancellationToken);
            }

            var lines = basket.Lines.Select(line =>
                new OrderItem(line.Product.Sku, line.Quantity, line.Product.UnitPrice, line.LineTotal)).ToArray();
            var order = new Order("", DateOnly.FromDateTime(DateTime.UtcNow), input.Name.Trim(), "Pending",
                new Contact(input.Name.Trim(), input.Email.Trim(), input.Phone.Trim()),
                new ShippingAddress(input.Line1.Trim(), input.City.Trim(), input.State.Trim(), input.PostalCode.Trim(), input.Country.Trim()),
                lines, basket.Quote.Subtotal, basket.Quote.Discount, basket.Quote.Tax, basket.Quote.Total,
                ticket.Variant, ticket.RunId);
            var result = await store.PlaceOrderOnceAsync(order, PurchaseKey(ticket), ticket.VisitorId,
                ticket.BasketRevision, cancellationToken);
            if (result.BasketCleared)
            {
                BasketService.SetPromo(context, null);
            }

            if (ticket.Measured && result.Created)
            {
                summary.Conversion(ticket.RunId, ticket.VisitorId, ticket.Variant, result.Order.Total);
            }

            return result.Order;
        }, cancellationToken);

    private static string PurchaseKey(CheckoutTicket ticket) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { ticket.VisitorId, ticket.BasketRevision })));

    private static string Fingerprint(BasketPage basket)
    {
        var snapshot = new
        {
            lines = basket.Lines.OrderBy(line => line.Product.Sku, StringComparer.OrdinalIgnoreCase)
                .Select(line => new { line.Product.Sku, line.Quantity, line.Product.UnitPrice, line.Product.StockOnHand }).ToArray(),
            basket.Quote,
            basket.PromoCode,
            basket.FreeShippingBanner,
            basket.FlashSaleDiscount,
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot)));
    }
}
