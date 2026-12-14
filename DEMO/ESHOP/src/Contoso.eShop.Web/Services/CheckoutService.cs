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
        protection.CreateProtector("Contoso.eShop.Checkout.v1").ToTimeLimitedDataProtector();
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

        return new CheckoutTicket(visitorId, variant, runId, measured, isPreview, "start", Fingerprint(basket), null);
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
                ticket.Stage is "start" or "review"
                    ? ticket : null;
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    public static bool Matches(CheckoutTicket ticket, BasketPage basket) =>
        basket.Lines.Count > 0 && string.Equals(ticket.BasketFingerprint, Fingerprint(basket), StringComparison.Ordinal);

    public Task<Order?> PlaceAsync(HttpContext context, CheckoutTicket ticket, CheckoutInput input, CancellationToken cancellationToken) =>
        locks.RunAsync<Order?>(ticket.VisitorId, async () =>
        {
            var basket = await baskets.GetPageAsync(context, cancellationToken);
            if (!Matches(ticket, basket) || basket.Lines.Any(line => line.Quantity > line.Product.StockOnHand))
            {
                return null;
            }

            var lines = basket.Lines.Select(line =>
                new OrderItem(line.Product.Sku, line.Quantity, line.Product.UnitPrice, line.LineTotal)).ToArray();
            var order = new Order("", DateOnly.FromDateTime(DateTime.UtcNow), input.Name.Trim(), "Pending",
                new Contact(input.Name.Trim(), input.Email.Trim(), input.Phone.Trim()),
                new ShippingAddress(input.Line1.Trim(), input.City.Trim(), input.State.Trim(), input.PostalCode.Trim(), input.Country.Trim()),
                lines, basket.Quote.Subtotal, basket.Quote.Discount, basket.Quote.Tax, basket.Quote.Total,
                ticket.Variant, ticket.RunId);
            var added = await store.AddOrderAsync(order, cancellationToken);
            await store.SaveBasketAsync(new Basket(ticket.VisitorId, []), CancellationToken.None);
            BasketService.SetPromo(context, null);
            if (ticket.Measured)
            {
                summary.Conversion(ticket.RunId, ticket.VisitorId, ticket.Variant, added.Total);
            }

            return added;
        }, cancellationToken);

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
