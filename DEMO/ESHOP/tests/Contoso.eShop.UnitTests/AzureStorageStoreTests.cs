using Azure.Data.Tables;
using Contoso.eShop.Core;
using Contoso.eShop.Infrastructure;

namespace Contoso.eShop.UnitTests;

public sealed class AzureStorageStoreTests
{
    [Fact]
    public async Task MergesRealSeedsAndPersistsEveryStoreOperation()
    {
        var gateway = new InMemoryTableGateway();
        var store = Open(gateway);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));
        var review = (await store.GetReviewsAsync("ESH-118"))[0];

        Assert.Equal(120, (await store.GetProductsAsync()).Count);
        Assert.Equal(250, (await store.GetOrdersAsync()).Count);
        Assert.Equal(300, (await store.GetReviewsAsync()).Count);
        await store.SaveProductAsync(product with { Name = "Cloud edit", UnitPrice = 19.99m });
        var addedOrder = await store.AddOrderAsync(order);
        var addedReview = await store.AddReviewAsync(review with { Id = "", Title = "Cloud review" });
        await store.SaveBasketAsync(new Basket("visitor/42?", [new BasketItem("ESH-001", 2)]));

        var reloaded = Open(gateway);
        var products = await reloaded.GetProductsAsync();
        var orders = await reloaded.GetOrdersAsync();
        Assert.Equal(120, products.Count);
        Assert.Single(products, item => item.Sku == "ESH-001");
        Assert.Equal("Cloud edit", (await reloaded.GetProductAsync("esh-001"))?.Name);
        Assert.Equal(19.99m, (await reloaded.GetProductAsync("ESH-001"))?.UnitPrice);
        Assert.Equal("ORD-ESH-2026-0251", addedOrder.Id);
        Assert.Equal(251, orders.Count);
        Assert.Equal(addedOrder.Id, (await reloaded.GetOrderAsync(addedOrder.Id))?.Id);
        Assert.Contains(await reloaded.GetReviewsAsync("esh-118"), item => item.Id == addedReview.Id);
        Assert.DoesNotContain(await reloaded.GetReviewsAsync("ESH-001"), item => item.Id == addedReview.Id);
        Assert.Equal(301, (await reloaded.GetReviewsAsync()).Count);
        Assert.Equal(new BasketItem("ESH-001", 2), Assert.Single((await reloaded.GetBasketAsync("visitor/42?")).Items));
        Assert.Empty((await reloaded.GetBasketAsync("different")).Items);
    }

    [Fact]
    public async Task NewOrderSequencesContinuePastSeedDataAcrossYears()
    {
        var store = Open(new InMemoryTableGateway());
        var seedOrder = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));

        var laterYear = await store.AddOrderAsync(seedOrder with { OrderDate = new DateOnly(2027, 1, 1) });
        var seedYear = await store.AddOrderAsync(seedOrder);

        Assert.Equal("ORD-ESH-2027-0251", laterYear.Id);
        Assert.Equal("ORD-ESH-2026-0252", seedYear.Id);
    }

    [Fact]
    public async Task ConcurrentCloudOrderWritersCannotClaimTheSameId()
    {
        var gateway = new InMemoryTableGateway();
        var seedOrder = Assert.IsType<Order>(await Open(gateway).GetOrderAsync("ORD-ESH-2026-0001"));

        var added = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Open(gateway).AddOrderAsync(seedOrder)));
        var all = await Open(gateway).GetOrdersAsync();

        Assert.Equal(20, added.Select(order => order.Id).Distinct().Count());
        Assert.Equal(270, all.Count);
        Assert.All(added, order => Assert.Contains(all, saved => saved.Id == order.Id));
    }

    [Fact]
    public async Task ConcurrentCloudOrdersInDifferentYearsClaimDistinctSequences()
    {
        var gateway = new SimultaneousOrderQueriesGateway();
        var seedOrder = Assert.IsType<Order>(await Open(gateway).GetOrderAsync("ORD-ESH-2026-0001"));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var added = await Task.WhenAll(
            Open(gateway).AddOrderAsync(seedOrder, cancellation.Token),
            Open(gateway).AddOrderAsync(seedOrder with { OrderDate = new DateOnly(2027, 1, 1) }, cancellation.Token));

        Assert.Equal(["0251", "0252"], added.Select(order => order.Id[^4..]).Order().ToArray());
        var reloaded = Open(gateway);
        foreach (var order in added)
        {
            Assert.Equal(order.Id, (await reloaded.GetOrderAsync(order.Id))?.Id);
        }

        Assert.Null(await reloaded.GetOrderAsync("ORD-ESH-2028-0251"));
    }

    [Fact]
    public async Task LongJsonAndUnsafeKeyCharactersRoundTripWithinTableLimits()
    {
        var gateway = new InMemoryTableGateway();
        var store = Open(gateway);
        var source = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        var product = source with
        {
            Id = "custom",
            Sku = "custom/#?\\ sku",
            Description = new string('x', 75_000) + "📦",
            UnitPrice = 123.4567890123456789012345678m,
        };
        var review = (await store.GetReviewsAsync("ESH-118"))[0] with { Id = "", ProductSku = product.Sku };

        await store.SaveProductAsync(product);
        var addedReview = await store.AddReviewAsync(review);
        var reloaded = Open(gateway);

        Assert.Equal(product, await reloaded.GetProductAsync(product.Sku));
        Assert.Equal(121, (await reloaded.GetProductsAsync()).Count);
        Assert.Contains(await reloaded.GetReviewsAsync(product.Sku), item => item.Id == addedReview.Id);
    }

    [Fact]
    public async Task RejectsAnAddedReviewWhoseIdAlreadyBelongsToSeedData()
    {
        var store = Open(new InMemoryTableGateway());
        var seedReview = (await store.GetReviewsAsync())[0];

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddReviewAsync(seedReview));
        Assert.Equal(300, (await store.GetReviewsAsync()).Count);
    }

    private static AzureStorageStore Open(ITableGateway gateway) =>
        new(EshopTestScope.SeedDirectory, gateway);

    private sealed class SimultaneousOrderQueriesGateway : ITableGateway
    {
        private readonly InMemoryTableGateway _inner = new();
        private readonly TaskCompletionSource _bothQueries = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _orderQueryCount;

        public async Task<IReadOnlyList<TableEntity>> QueryAsync(string table, string? partition, CancellationToken cancellationToken)
        {
            var snapshot = await _inner.QueryAsync(table, partition, cancellationToken);
            if (table == "orders" && partition == "orders")
            {
                var count = Interlocked.Increment(ref _orderQueryCount);
                if (count <= 2)
                {
                    if (count == 2)
                    {
                        _bothQueries.TrySetResult();
                    }

                    await _bothQueries.Task.WaitAsync(cancellationToken);
                }
            }

            return snapshot;
        }

        public Task<TableEntity?> GetAsync(string table, string partition, string row, CancellationToken cancellationToken) =>
            _inner.GetAsync(table, partition, row, cancellationToken);

        public Task<bool> TryAddAsync(string table, TableEntity entity, CancellationToken cancellationToken) =>
            _inner.TryAddAsync(table, entity, cancellationToken);

        public Task UpsertAsync(string table, TableEntity entity, CancellationToken cancellationToken) =>
            _inner.UpsertAsync(table, entity, cancellationToken);
    }
}
