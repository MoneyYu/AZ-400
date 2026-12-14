namespace Contoso.eShop.Core;

public sealed record CatalogItem(
    string Id,
    string Sku,
    string Name,
    string Brand,
    string Category,
    string Description,
    decimal UnitPrice,
    int StockOnHand,
    int ReorderPoint,
    int LeadTimeDays,
    string ImageFile);

public sealed record CatalogBrand(string Code, string DisplayName);

public sealed record CatalogType(string Code, string DisplayName);
