namespace Contoso.eShop.Core;

public interface IEshopStore
{
    Task<IReadOnlyList<CatalogItem>> GetProductsAsync(CancellationToken cancellationToken = default);
    Task<CatalogItem?> GetProductAsync(string sku, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Order>> GetOrdersAsync(CancellationToken cancellationToken = default);
    Task<Order?> GetOrderAsync(string id, CancellationToken cancellationToken = default);
    Task<Order> AddOrderAsync(Order order, CancellationToken cancellationToken = default);
    Task<Order?> GetOrderByPurchaseKeyAsync(string purchaseKey, CancellationToken cancellationToken = default);
    Task<PurchaseResult> PlaceOrderOnceAsync(
        Order order, string purchaseKey, string basketId, long basketRevision, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductReview>> GetReviewsAsync(string? productSku = null, CancellationToken cancellationToken = default);
    Task<ProductReview> AddReviewAsync(ProductReview review, CancellationToken cancellationToken = default);
    Task<Basket> GetBasketAsync(string visitorId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Saves against the supplied revision and advances it. A known conflict raises
    /// <see cref="BasketConcurrencyException"/>; an uncertain result raises <see cref="BasketWriteOutcomeUnknownException"/>.
    /// </summary>
    Task SaveBasketAsync(Basket basket, CancellationToken cancellationToken = default);
    Task SaveProductAsync(CatalogItem product, CancellationToken cancellationToken = default);
}
