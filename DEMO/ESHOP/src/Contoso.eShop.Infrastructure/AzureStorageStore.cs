using System.Security.Cryptography;
using System.Text;
using Contoso.eShop.Core;

namespace Contoso.eShop.Infrastructure;

public sealed class AzureStorageStore : IEshopStore
{
    private const string ProductsTable = "products";
    private const string OrdersTable = "orders";
    private const string ReviewsTable = "reviews";
    private const string BasketsTable = "baskets";
    private const string ProductsPartition = "catalog";
    private const string OrdersPartition = "orders";
    private const string BasketsPartition = "baskets";
    private readonly SeedDataLoader _seed;
    private readonly ITableGateway _gateway;

    public AzureStorageStore(string seedDirectory, string connectionString)
        : this(seedDirectory, new AzureTableGateway(connectionString))
    {
    }

    internal AzureStorageStore(string seedDirectory, ITableGateway gateway)
    {
        _seed = new SeedDataLoader(seedDirectory);
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public async Task<IReadOnlyList<CatalogItem>> GetProductsAsync(CancellationToken cancellationToken = default)
    {
        var seed = await _seed.GetAsync(cancellationToken).ConfigureAwait(false);
        var entities = await _gateway.QueryAsync(ProductsTable, ProductsPartition, cancellationToken).ConfigureAwait(false);
        var saved = entities.Select(TableJson.Deserialize<CatalogItem>).ToArray();
        return StoreData.Merge(seed.Products, saved, item => item.Sku);
    }

    public async Task<CatalogItem?> GetProductAsync(string sku, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        var seed = await _seed.GetAsync(cancellationToken).ConfigureAwait(false);
        var entity = await _gateway.GetAsync(ProductsTable, ProductsPartition, SkuKey(sku), cancellationToken).ConfigureAwait(false);
        return entity is not null
            ? TableJson.Deserialize<CatalogItem>(entity)
            : seed.Products.FirstOrDefault(item => string.Equals(item.Sku, sku, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<Order>> GetOrdersAsync(CancellationToken cancellationToken = default)
    {
        var seed = await _seed.GetAsync(cancellationToken).ConfigureAwait(false);
        var entities = await _gateway.QueryAsync(OrdersTable, OrdersPartition, cancellationToken).ConfigureAwait(false);
        var saved = entities.Select(TableJson.Deserialize<Order>).ToArray();
        return StoreData.Merge(seed.Orders, saved, order => order.Id);
    }

    public async Task<Order?> GetOrderAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var seed = await _seed.GetAsync(cancellationToken).ConfigureAwait(false);
        if (OrderIds.TryGetSequence(id, out _))
        {
            var entity = await _gateway.GetAsync(OrdersTable, OrdersPartition, OrderKey(id), cancellationToken).ConfigureAwait(false);
            if (entity is not null)
            {
                var saved = TableJson.Deserialize<Order>(entity);
                if (string.Equals(saved.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return saved;
                }
            }
        }

        return seed.Orders.FirstOrDefault(order => string.Equals(order.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<Order> AddOrderAsync(Order order, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        var writeToken = Guid.NewGuid().ToString("N");
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var orders = await GetOrdersAsync(cancellationToken).ConfigureAwait(false);
            var added = order with { Id = OrderIds.Next(order.OrderDate, orders) };
            var entity = TableJson.Serialize(OrdersPartition, OrderKey(added.Id), added);
            entity["WriteToken"] = writeToken;
            if (await _gateway.TryAddAsync(OrdersTable, entity, cancellationToken).ConfigureAwait(false))
            {
                return added;
            }

            var existing = await _gateway.GetAsync(OrdersTable, OrdersPartition, OrderKey(added.Id), cancellationToken).ConfigureAwait(false);
            if (existing is not null && existing.TryGetValue("WriteToken", out var value) &&
                value is string existingToken && string.Equals(existingToken, writeToken, StringComparison.Ordinal))
            {
                return TableJson.Deserialize<Order>(existing);
            }
        }
    }

    public async Task<IReadOnlyList<ProductReview>> GetReviewsAsync(string? productSku = null, CancellationToken cancellationToken = default)
    {
        if (productSku is not null && string.IsNullOrWhiteSpace(productSku))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        }

        var seed = await _seed.GetAsync(cancellationToken).ConfigureAwait(false);
        var entities = await _gateway.QueryAsync(ReviewsTable, productSku is null ? null : SkuKey(productSku), cancellationToken).ConfigureAwait(false);
        return seed.Reviews.Concat(entities.Select(TableJson.Deserialize<ProductReview>))
            .Where(review => productSku is null || string.Equals(review.ProductSku, productSku, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public async Task<ProductReview> AddReviewAsync(ProductReview review, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(review);
        ArgumentException.ThrowIfNullOrWhiteSpace(review.ProductSku);
        var added = string.IsNullOrWhiteSpace(review.Id)
            ? review with { Id = $"REV-ESH-{Guid.NewGuid():N}" }
            : review;
        var reviews = await GetReviewsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (reviews.Any(existing => string.Equals(existing.Id, added.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"A review with ID '{added.Id}' already exists.");
        }

        var entity = TableJson.Serialize(SkuKey(added.ProductSku), Key(added.Id), added);
        if (!await _gateway.TryAddAsync(ReviewsTable, entity, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"A review with ID '{added.Id}' already exists.");
        }

        return added;
    }

    public async Task<Basket> GetBasketAsync(string visitorId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(visitorId);
        var entity = await _gateway.GetAsync(BasketsTable, BasketsPartition, BasketKey(visitorId), cancellationToken).ConfigureAwait(false);
        return entity is null ? new Basket(visitorId, []) : TableJson.Deserialize<Basket>(entity);
    }

    public Task SaveBasketAsync(Basket basket, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(basket);
        ArgumentException.ThrowIfNullOrWhiteSpace(basket.Id);
        return _gateway.UpsertAsync(BasketsTable, TableJson.Serialize(BasketsPartition, BasketKey(basket.Id), basket), cancellationToken);
    }

    public Task SaveProductAsync(CatalogItem product, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentException.ThrowIfNullOrWhiteSpace(product.Sku);
        return _gateway.UpsertAsync(ProductsTable, TableJson.Serialize(ProductsPartition, SkuKey(product.Sku), product), cancellationToken);
    }

    private static string SkuKey(string sku) => Key(sku);

    private static string OrderKey(string id) => $"sequence-{id[^4..]}";

    private static string Key(string value)
    {
        var key = Uri.EscapeDataString(value.ToUpperInvariant());
        return key.Length <= 1024 ? key : throw new ArgumentException("The encoded Azure Table key exceeds 1024 characters.", nameof(value));
    }

    private static string BasketKey(string visitorId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(visitorId)));
}
