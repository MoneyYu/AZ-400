using Contoso.eShop.Core;
using Contoso.eShop.Hosting;
using Contoso.eShop.Web.Models;

namespace Contoso.eShop.Web.Services;

public sealed class BasketService(IEshopStore store, VisitorSession visitor, FeatureFlags flags)
{
    public const string PromoCookie = "eshop_promo";
    public const string PromoCode = "FREESHIP10";

    public async Task<BasketPage> GetPageAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var basket = await store.GetBasketAsync(visitor.GetId(context), cancellationToken);
        var products = (await store.GetProductsAsync(cancellationToken))
            .ToDictionary(item => item.Sku, StringComparer.OrdinalIgnoreCase);
        var lines = basket.Items.Where(item => item.Quantity > 0 && products.ContainsKey(item.Sku))
            .Select(item => new BasketLine(products[item.Sku], item.Quantity,
                PricingRules.LineTotal(products[item.Sku].UnitPrice, item.Quantity))).ToArray();
        var persona = Personas.Current(context);
        var freeShipping = flags.IsEnabled("FreeShippingBanner", persona);
        var flashSale = flags.IsEnabled("FlashSaleDiscount", persona);
        var promo = string.Equals(context.Request.Cookies[PromoCookie], PromoCode, StringComparison.OrdinalIgnoreCase)
            ? PromoCode : null;
        var orderItems = lines.Select(line => new OrderItem(line.Product.Sku, line.Quantity, line.Product.UnitPrice, line.LineTotal));
        var quote = PricingRules.Quote(orderItems, promo ?? (flashSale ? PromoCode : null), freeShipping);
        return new BasketPage(lines, quote, promo, freeShipping, flashSale, basket.Revision);
    }

    public static void SetPromo(HttpContext context, string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            context.Response.Cookies.Delete(PromoCookie, new CookieOptions { Path = "/" });
            return;
        }

        context.Response.Cookies.Append(PromoCookie, code, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            IsEssential = true,
            Path = "/",
            MaxAge = TimeSpan.FromDays(365),
        });
    }
}
