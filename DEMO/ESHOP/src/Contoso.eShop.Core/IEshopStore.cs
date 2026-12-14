namespace Contoso.eShop.Core;

public interface IEshopStore
{
    Task<IReadOnlyList<CatalogItem>> GetProductsAsync(CancellationToken cancellationToken = default);
    Task<CatalogItem?> GetProductAsync(string sku, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Order>> GetOrdersAsync(CancellationToken cancellationToken = default);
    Task<Order?> GetOrderAsync(string id, CancellationToken cancellationToken = default);
    Task<Order> AddOrderAsync(Order order, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductReview>> GetReviewsAsync(string? productSku = null, CancellationToken cancellationToken = default);
    Task<ProductReview> AddReviewAsync(ProductReview review, CancellationToken cancellationToken = default);
    Task<Basket> GetBasketAsync(string visitorId, CancellationToken cancellationToken = default);
    Task SaveBasketAsync(Basket basket, CancellationToken cancellationToken = default);
    Task SaveProductAsync(CatalogItem product, CancellationToken cancellationToken = default);
}
