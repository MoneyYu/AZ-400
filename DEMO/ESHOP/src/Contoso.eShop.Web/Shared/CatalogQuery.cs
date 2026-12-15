using Contoso.eShop.Core;

namespace Contoso.eShop.Hosting;

public static class CatalogQuery
{
    public static PagedResult<CatalogItem> Search(
        IEnumerable<CatalogItem> source, string? query, string? category, string? brand,
        string? sort, int page, int pageSize)
    {
        var items = source;
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            items = items.Where(item => Contains(item.Sku, term) || Contains(item.Name, term) || Contains(item.Description, term));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            items = items.Where(item => string.Equals(item.Category, category.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(brand))
        {
            items = items.Where(item => string.Equals(item.Brand, brand.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        items = sort?.ToLowerInvariant() switch
        {
            "name" => items.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
            "price" => items.OrderBy(item => item.UnitPrice).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
            "stock" => items.OrderByDescending(item => item.StockOnHand).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase),
            _ => items,
        };

        var all = items.ToArray();
        pageSize = Math.Clamp(pageSize, 1, 100);
        var totalPages = Math.Max(1, (int)(((long)all.Length + pageSize - 1) / pageSize));
        page = Math.Clamp(page, 1, totalPages);
        return new PagedResult<CatalogItem>(all.Skip((page - 1) * pageSize).Take(pageSize).ToArray(), all.Length, page, pageSize);
    }

    private static bool Contains(string value, string term) => value.Contains(term, StringComparison.OrdinalIgnoreCase);
}
