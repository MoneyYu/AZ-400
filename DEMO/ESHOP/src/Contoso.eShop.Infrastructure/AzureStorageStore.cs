using System.Security.Cryptography;
using System.Text;
using Azure.Data.Tables;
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
        // The same partition also contains purchase markers, which are not orders.
        var saved = entities.Where(entity => entity.RowKey.StartsWith("sequence-", StringComparison.Ordinal))
            .Select(TableJson.Deserialize<Order>).ToArray();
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

    public async Task<Order?> GetOrderByPurchaseKeyAsync(string purchaseKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purchaseKey);
        var entity = await _gateway.GetAsync(OrdersTable, OrdersPartition, PurchaseKey(purchaseKey), cancellationToken).ConfigureAwait(false);
        return entity is null ? null : TableJson.Deserialize<PurchaseMarker>(entity).Order;
    }

    public async Task<PurchaseResult> PlaceOrderOnceAsync(
        Order order, string purchaseKey, string basketId, long basketRevision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentException.ThrowIfNullOrWhiteSpace(purchaseKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(basketId);
        ArgumentOutOfRangeException.ThrowIfNegative(basketRevision);
        var row = PurchaseKey(purchaseKey);
        var existing = await _gateway.GetAsync(OrdersTable, OrdersPartition, row, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return await CompletePurchaseAsync(existing, null, cancellationToken).ConfigureAwait(false);
        }

        var writeToken = Guid.NewGuid().ToString("N");
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var orders = await GetOrdersAsync(cancellationToken).ConfigureAwait(false);
            existing = await _gateway.GetAsync(OrdersTable, OrdersPartition, row, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                return await CompletePurchaseAsync(existing, writeToken, cancellationToken).ConfigureAwait(false);
            }

            var added = order with { Id = OrderIds.Next(order.OrderDate, orders) };
            var marker = TableJson.Serialize(OrdersPartition, row, new PurchaseMarker(added, basketId, basketRevision));
            marker["WriteToken"] = writeToken;
            var orderEntity = TableJson.Serialize(OrdersPartition, OrderKey(added.Id), added);
            if (await _gateway.TryAddBatchAsync(OrdersTable, [marker, orderEntity], cancellationToken).ConfigureAwait(false))
            {
                var cleared = await ClearPurchasedBasketAsync(basketId, basketRevision, cancellationToken).ConfigureAwait(false);
                return new PurchaseResult(added, true, cleared);
            }

            existing = await _gateway.GetAsync(OrdersTable, OrdersPartition, row, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                return await CompletePurchaseAsync(existing, writeToken, cancellationToken).ConfigureAwait(false);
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

    public async Task SaveBasketAsync(Basket basket, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(basket);
        ArgumentException.ThrowIfNullOrWhiteSpace(basket.Id);
        ArgumentOutOfRangeException.ThrowIfNegative(basket.Revision);
        var row = BasketKey(basket.Id);
        var current = await _gateway.GetAsync(BasketsTable, BasketsPartition, row, cancellationToken).ConfigureAwait(false);
        var currentRevision = current is null ? 0 : TableJson.Deserialize<Basket>(current).Revision;
        if (basket.Revision != currentRevision)
        {
            throw new BasketConcurrencyException();
        }

        var updated = basket with { Revision = checked(currentRevision + 1) };
        var entity = TableJson.Serialize(BasketsPartition, row, updated);
        var writeToken = Guid.NewGuid().ToString("N");
        entity["WriteToken"] = writeToken;
        var saved = current is null
            ? await _gateway.TryAddAsync(BasketsTable, entity, cancellationToken).ConfigureAwait(false)
            : await _gateway.TryReplaceAsync(BasketsTable, entity, current.ETag, cancellationToken).ConfigureAwait(false);
        if (!saved)
        {
            var latest = await _gateway.GetAsync(BasketsTable, BasketsPartition, row, cancellationToken).ConfigureAwait(false);
            if (HasWriteToken(latest, writeToken))
            {
                return;
            }

            // A later revision may have replaced our token after this write committed.
            if (latest is null || TableJson.Deserialize<Basket>(latest).Revision != updated.Revision)
            {
                throw new BasketWriteOutcomeUnknownException();
            }

            throw new BasketConcurrencyException();
        }
    }

    public Task SaveProductAsync(CatalogItem product, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentException.ThrowIfNullOrWhiteSpace(product.Sku);
        return _gateway.UpsertAsync(ProductsTable, TableJson.Serialize(ProductsPartition, SkuKey(product.Sku), product), cancellationToken);
    }

    private async Task<PurchaseResult> CompletePurchaseAsync(TableEntity entity, string? writeToken, CancellationToken cancellationToken)
    {
        var marker = TableJson.Deserialize<PurchaseMarker>(entity);
        var cleared = await ClearPurchasedBasketAsync(marker.BasketId, marker.BasketRevision, cancellationToken).ConfigureAwait(false);
        return new PurchaseResult(marker.Order, writeToken is not null && HasWriteToken(entity, writeToken), cleared);
    }

    private async Task<bool> ClearPurchasedBasketAsync(string basketId, long basketRevision, CancellationToken cancellationToken)
    {
        var row = BasketKey(basketId);
        var current = await _gateway.GetAsync(BasketsTable, BasketsPartition, row, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return false;
        }

        var basket = TableJson.Deserialize<Basket>(current);
        if (basket.Revision != basketRevision)
        {
            return false;
        }

        var cleared = basket with { Items = [], Revision = checked(basket.Revision + 1) };
        var entity = TableJson.Serialize(BasketsPartition, row, cleared);
        var writeToken = Guid.NewGuid().ToString("N");
        entity["WriteToken"] = writeToken;
        if (await _gateway.TryReplaceAsync(BasketsTable, entity, current.ETag, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        return HasWriteToken(await _gateway.GetAsync(BasketsTable, BasketsPartition, row, cancellationToken).ConfigureAwait(false), writeToken);
    }

    private static bool HasWriteToken(TableEntity? entity, string token) =>
        entity is not null && entity.TryGetValue("WriteToken", out var value) &&
        value is string saved && string.Equals(saved, token, StringComparison.Ordinal);

    private static string SkuKey(string sku) => Key(sku);

    private static string OrderKey(string id) => $"sequence-{id[^4..]}";

    private static string PurchaseKey(string purchaseKey) =>
        $"purchase-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(purchaseKey)))}";

    private static string Key(string value)
    {
        var key = Uri.EscapeDataString(value.ToUpperInvariant());
        return key.Length <= 1024 ? key : throw new ArgumentException("The encoded Azure Table key exceeds 1024 characters.", nameof(value));
    }

    private static string BasketKey(string visitorId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(visitorId)));

    private sealed record PurchaseMarker(Order Order, string BasketId, long BasketRevision);
}
