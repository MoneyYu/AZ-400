using Contoso.eShop.Core;

namespace Contoso.eShop.Web.Models;

public sealed record BasketLine(CatalogItem Product, int Quantity, decimal LineTotal);

public sealed record BasketPage(
    IReadOnlyList<BasketLine> Lines,
    PricingQuote Quote,
    string? PromoCode,
    bool FreeShippingBanner,
    bool FlashSaleDiscount,
    long Revision);
