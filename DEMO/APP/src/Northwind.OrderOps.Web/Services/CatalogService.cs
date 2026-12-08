using Microsoft.Extensions.Caching.Memory;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Domain;

namespace Northwind.OrderOps.Web.Services;

/// <summary>The catalog, with a short cache when it comes from Azure Table storage (local files are cheap to read).</summary>
public sealed class CatalogService(ICatalogRepository repository, IMemoryCache cache, OrderOpsSettings settings)
{
    public static readonly TimeSpan AzureCacheDuration = TimeSpan.FromSeconds(30);

    private const string CacheKey = "catalog.items";

    public async Task<IReadOnlyList<CatalogItem>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!settings.UseAzureStorage)
        {
            return await repository.ListAsync(cancellationToken);
        }

        var items = await cache.GetOrCreateAsync(CacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = AzureCacheDuration;
            return await repository.ListAsync(cancellationToken);
        });

        return items ?? [];
    }

    /// <summary>Finds an item by SKU or id, ignoring case.</summary>
    public async Task<CatalogItem?> FindAsync(string? skuOrId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(skuOrId))
        {
            return null;
        }

        var key = skuOrId.Trim();
        var items = await ListAsync(cancellationToken);
        return items.FirstOrDefault(item => string.Equals(item.Sku, key, StringComparison.OrdinalIgnoreCase))
            ?? items.FirstOrDefault(item => string.Equals(item.Id, key, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<CatalogItem>> SearchAsync(string? query, string? category, bool inStockOnly = false, CancellationToken cancellationToken = default)
    {
        IEnumerable<CatalogItem> items = await ListAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(category))
        {
            items = items.Where(item => string.Equals(item.Category, category.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            items = items.Where(item =>
                item.Sku.Contains(term, StringComparison.OrdinalIgnoreCase)
                || item.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || item.Description.Contains(term, StringComparison.OrdinalIgnoreCase)
                || item.Category.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (inStockOnly)
        {
            items = items.Where(item => item.StockOnHand > 0);
        }

        return items.ToList();
    }

    public async Task<IReadOnlyList<string>> CategoriesAsync(CancellationToken cancellationToken = default) =>
        (await ListAsync(cancellationToken))
            .Select(item => item.Category)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
