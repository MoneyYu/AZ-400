using Azure;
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
    public async Task OrderReaderIgnoresPurchaseMarkersInTheOrdersPartition()
    {
        var gateway = new InMemoryTableGateway();
        var store = Open(gateway);
        var seedOrder = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));
        var saved = seedOrder with { Id = "ORD-ESH-2026-0251" };
        await gateway.UpsertAsync("orders", TableJson.Serialize("orders", "sequence-0251", saved), default);
        await gateway.UpsertAsync("orders", TableJson.Serialize("orders", "purchase-example",
            new { Order = saved, BasketId = "visitor", BasketRevision = 1 }), default);

        Assert.Equal(2, (await gateway.QueryAsync("orders", "orders", default)).Count);
        var orders = await store.GetOrdersAsync();
        Assert.Equal(251, orders.Count);
        Assert.Single(orders, order => order.Id == saved.Id);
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
    public async Task ConcurrentCloudWorkersReturnOneOrderForTheSamePurchaseKey()
    {
        var gateway = new InMemoryTableGateway();
        var store = Open(gateway);
        await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        var basket = await store.GetBasketAsync("visitor");
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));

        var results = await Task.WhenAll(
            store.PlaceOrderOnceAsync(order, "shared-purchase", basket.Id, basket.Revision),
            Open(gateway).PlaceOrderOnceAsync(order, "shared-purchase", basket.Id, basket.Revision));

        Assert.Single(results.Select(result => result.Order.Id).Distinct());
        Assert.Single(results, result => result.Created);
        Assert.Equal(251, (await store.GetOrdersAsync()).Count);
        Assert.Equal(results[0].Order.Id, (await Open(gateway).GetOrderByPurchaseKeyAsync("shared-purchase"))?.Id);
        var cleared = await store.GetBasketAsync(basket.Id);
        Assert.Empty(cleared.Items);
        Assert.Equal(basket.Revision + 1, cleared.Revision);
    }

    [Fact]
    public async Task DifferentCloudPurchasesCompetingForAnOrderSequenceRemainDistinct()
    {
        var gateway = new InMemoryTableGateway();
        var store = Open(gateway);
        await store.SaveBasketAsync(new Basket("first", [new BasketItem("ESH-001", 1)]));
        await store.SaveBasketAsync(new Basket("second", [new BasketItem("ESH-002", 1)]));
        var first = await store.GetBasketAsync("first");
        var second = await store.GetBasketAsync("second");
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));

        var results = await Task.WhenAll(
            store.PlaceOrderOnceAsync(order, "purchase-first", first.Id, first.Revision),
            Open(gateway).PlaceOrderOnceAsync(order, "purchase-second", second.Id, second.Revision));

        Assert.Equal(2, results.Select(result => result.Order.Id).Distinct().Count());
        Assert.Equal(252, (await store.GetOrdersAsync()).Count);
    }

    [Fact]
    public async Task SamePurchaseStillReadsBackWhenAnotherWorkerClaimsTheLastSequence()
    {
        var gateway = new LastSequenceRaceGateway();
        var store = Open(gateway);
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));
        await gateway.UpsertAsync("orders",
            TableJson.Serialize("orders", "sequence-9998", order with { Id = "ORD-ESH-2026-9998" }), default);
        await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        var basket = await store.GetBasketAsync("visitor");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var results = await Task.WhenAll(
            store.PlaceOrderOnceAsync(order, "last-sequence", basket.Id, basket.Revision, cancellation.Token),
            Open(gateway).PlaceOrderOnceAsync(order, "last-sequence", basket.Id, basket.Revision, cancellation.Token));

        Assert.All(results, result => Assert.Equal("ORD-ESH-2026-9999", result.Order.Id));
        Assert.Single(results, result => result.Created);
    }

    [Fact]
    public async Task CommittedCloudPurchaseWithLostResponseIsReadBackWithoutAnotherOrder()
    {
        var gateway = new LostPurchaseResponseGateway();
        var store = Open(gateway);
        await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        var basket = await store.GetBasketAsync("visitor");
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));

        var first = await store.PlaceOrderOnceAsync(order, "purchase-retry", basket.Id, basket.Revision);
        var replay = await Open(gateway).PlaceOrderOnceAsync(order, "purchase-retry", basket.Id, basket.Revision);

        Assert.True(first.Created);
        Assert.False(replay.Created);
        Assert.Equal(first.Order.Id, replay.Order.Id);
        Assert.Equal(251, (await store.GetOrdersAsync()).Count);
    }

    [Fact]
    public async Task RetryingACommittedPurchaseCompletesAPreviouslyFailedBasketClear()
    {
        var gateway = new FailFirstClearGateway();
        var store = Open(gateway);
        await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        var basket = await store.GetBasketAsync("visitor");
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));

        await Assert.ThrowsAsync<IOException>(() =>
            store.PlaceOrderOnceAsync(order, "retry-clear", basket.Id, basket.Revision));
        var retry = await Open(gateway).PlaceOrderOnceAsync(order, "retry-clear", basket.Id, basket.Revision);

        Assert.False(retry.Created);
        Assert.True(retry.BasketCleared);
        Assert.Equal(251, (await store.GetOrdersAsync()).Count);
        var cleared = await store.GetBasketAsync(basket.Id);
        Assert.Empty(cleared.Items);
        Assert.Equal(basket.Revision + 1, cleared.Revision);
    }

    [Fact]
    public async Task CloudPurchaseDoesNotClearABasketChangedAfterOrderCommit()
    {
        var gateway = new PausedPurchaseGateway();
        var store = Open(gateway);
        await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        var purchasedBasket = await store.GetBasketAsync("visitor");
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var pending = store.PlaceOrderOnceAsync(order, "purchase-before-update", purchasedBasket.Id,
            purchasedBasket.Revision, cancellation.Token);
        await gateway.Committed.Task.WaitAsync(cancellation.Token);
        try
        {
            await Open(gateway).SaveBasketAsync(purchasedBasket with { Items = [new BasketItem("ESH-002", 2)] }, cancellation.Token);
        }
        finally
        {
            gateway.Continue.TrySetResult();
        }

        var result = await pending;
        var current = await store.GetBasketAsync("visitor");
        Assert.True(result.Created);
        Assert.False(result.BasketCleared);
        Assert.Equal(purchasedBasket.Revision + 1, current.Revision);
        Assert.Equal(new BasketItem("ESH-002", 2), Assert.Single(current.Items));
        var replay = await Open(gateway).PlaceOrderOnceAsync(order, "purchase-before-update", purchasedBasket.Id, purchasedBasket.Revision);
        Assert.Equal(result.Order.Id, replay.Order.Id);
        Assert.Equal(new BasketItem("ESH-002", 2), Assert.Single((await store.GetBasketAsync("visitor")).Items));
    }

    [Fact]
    public async Task StaleCloudBasketSaveCannotOverwriteANewerMutation()
    {
        var store = Open(new InMemoryTableGateway());
        var stale = await store.GetBasketAsync("visitor");
        await store.SaveBasketAsync(stale with { Items = [new BasketItem("ESH-001", 1)] });

        await Assert.ThrowsAsync<BasketConcurrencyException>(() =>
            store.SaveBasketAsync(stale with { Items = [new BasketItem("ESH-002", 1)] }));

        var current = await store.GetBasketAsync("visitor");
        Assert.Equal(1, current.Revision);
        Assert.Equal("ESH-001", Assert.Single(current.Items).Sku);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmbiguousCloudBasketWriteIsNotRetriedAfterANewerMutation(bool alreadyExists)
    {
        var gateway = new LostBasketResponseGateway(newerMutation: true);
        var store = Open(gateway);
        if (alreadyExists)
        {
            await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        }

        gateway.Arm();
        var error = await Record.ExceptionAsync(async () =>
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var basket = await store.GetBasketAsync("visitor");
                var quantity = basket.Items.SingleOrDefault(item => item.Sku == "ESH-001")?.Quantity ?? 0;
                var items = basket.Items.Where(item => item.Sku != "ESH-001")
                    .Append(new BasketItem("ESH-001", quantity + 1)).ToArray();
                try
                {
                    await store.SaveBasketAsync(basket with { Items = items });
                    return;
                }
                catch (BasketConcurrencyException)
                {
                }
            }
        });

        var current = await store.GetBasketAsync("visitor");
        Assert.Equal(alreadyExists ? 2 : 1, current.Items.Single(item => item.Sku == "ESH-001").Quantity);
        Assert.Contains(current.Items, item => item.Sku == "ESH-002");
        Assert.IsAssignableFrom<InvalidOperationException>(error);
        Assert.IsNotType<BasketConcurrencyException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommittedCloudBasketWriteWithLostResponseIsReadBack(bool alreadyExists)
    {
        var gateway = new LostBasketResponseGateway(newerMutation: false);
        var store = Open(gateway);
        if (alreadyExists)
        {
            await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        }

        var basket = await store.GetBasketAsync("visitor");
        gateway.Arm();
        await store.SaveBasketAsync(basket with { Items = [new BasketItem("ESH-001", 2)] });

        var saved = await store.GetBasketAsync("visitor");
        Assert.Equal(basket.Revision + 1, saved.Revision);
        Assert.Equal(2, Assert.Single(saved.Items).Quantity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CloudBasketConflictAtTheNextRevisionCanBeRetried(bool alreadyExists)
    {
        var gateway = new CompetingBasketWriteGateway();
        var store = Open(gateway);
        if (alreadyExists)
        {
            await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        }

        var basket = await store.GetBasketAsync("visitor");
        gateway.Arm();
        await Assert.ThrowsAsync<BasketConcurrencyException>(() =>
            store.SaveBasketAsync(basket with { Items = [new BasketItem("ESH-001", 2)] }));

        var current = await store.GetBasketAsync("visitor");
        await store.SaveBasketAsync(current with { Items = current.Items.Append(new BasketItem("ESH-001", 2)).ToArray() });
        var saved = await store.GetBasketAsync("visitor");
        Assert.Equal(current.Revision + 1, saved.Revision);
        Assert.Contains(saved.Items, item => item.Sku == "ESH-001" && item.Quantity == 2);
        Assert.Contains(saved.Items, item => item.Sku == "ESH-002");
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

    private abstract class DelegatingGateway : ITableGateway
    {
        protected InMemoryTableGateway Inner { get; } = new();

        public virtual Task<IReadOnlyList<TableEntity>> QueryAsync(string table, string? partition, CancellationToken cancellationToken) =>
            Inner.QueryAsync(table, partition, cancellationToken);

        public virtual Task<TableEntity?> GetAsync(string table, string partition, string row, CancellationToken cancellationToken) =>
            Inner.GetAsync(table, partition, row, cancellationToken);

        public virtual Task<bool> TryAddAsync(string table, TableEntity entity, CancellationToken cancellationToken) =>
            Inner.TryAddAsync(table, entity, cancellationToken);

        public virtual Task<bool> TryAddBatchAsync(string table, IReadOnlyList<TableEntity> entities, CancellationToken cancellationToken) =>
            Inner.TryAddBatchAsync(table, entities, cancellationToken);

        public virtual Task<bool> TryReplaceAsync(string table, TableEntity entity, ETag ifMatch, CancellationToken cancellationToken) =>
            Inner.TryReplaceAsync(table, entity, ifMatch, cancellationToken);

        public Task UpsertAsync(string table, TableEntity entity, CancellationToken cancellationToken) =>
            Inner.UpsertAsync(table, entity, cancellationToken);
    }

    private sealed class LostPurchaseResponseGateway : DelegatingGateway
    {
        private int _lost;

        public override async Task<bool> TryAddBatchAsync(string table, IReadOnlyList<TableEntity> entities, CancellationToken cancellationToken)
        {
            var committed = await base.TryAddBatchAsync(table, entities, cancellationToken);
            return committed && Interlocked.Exchange(ref _lost, 1) != 0;
        }
    }

    private sealed class LostBasketResponseGateway(bool newerMutation) : DelegatingGateway
    {
        private int _armed;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override async Task<bool> TryAddAsync(string table, TableEntity entity, CancellationToken cancellationToken) =>
            await LoseResponseAfterNewerMutationAsync(table, entity, await base.TryAddAsync(table, entity, cancellationToken), cancellationToken);

        public override async Task<bool> TryReplaceAsync(string table, TableEntity entity, ETag ifMatch, CancellationToken cancellationToken) =>
            await LoseResponseAfterNewerMutationAsync(table, entity, await base.TryReplaceAsync(table, entity, ifMatch, cancellationToken), cancellationToken);

        private async Task<bool> LoseResponseAfterNewerMutationAsync(string table, TableEntity entity, bool committed, CancellationToken cancellationToken)
        {
            if (!committed || table != "baskets" || Interlocked.Exchange(ref _armed, 0) != 1)
            {
                return committed;
            }

            if (newerMutation)
            {
                var basket = TableJson.Deserialize<Basket>(entity);
                var newer = basket with
                {
                    Items = basket.Items.Append(new BasketItem("ESH-002", 1)).ToArray(),
                    Revision = basket.Revision + 1,
                };
                var newerEntity = TableJson.Serialize(entity.PartitionKey, entity.RowKey, newer);
                newerEntity["WriteToken"] = "another-writer";
                await Inner.UpsertAsync(table, newerEntity, cancellationToken);
            }

            return false;
        }
    }

    private sealed class CompetingBasketWriteGateway : DelegatingGateway
    {
        private int _armed;

        public void Arm() => Interlocked.Exchange(ref _armed, 1);

        public override async Task<bool> TryAddAsync(string table, TableEntity entity, CancellationToken cancellationToken)
        {
            await InstallCompetingWriteAsync(table, entity, cancellationToken);
            return await base.TryAddAsync(table, entity, cancellationToken);
        }

        public override async Task<bool> TryReplaceAsync(string table, TableEntity entity, ETag ifMatch, CancellationToken cancellationToken)
        {
            await InstallCompetingWriteAsync(table, entity, cancellationToken);
            return await base.TryReplaceAsync(table, entity, ifMatch, cancellationToken);
        }

        private async Task InstallCompetingWriteAsync(string table, TableEntity entity, CancellationToken cancellationToken)
        {
            if (table != "baskets" || Interlocked.Exchange(ref _armed, 0) != 1)
            {
                return;
            }

            var basket = TableJson.Deserialize<Basket>(entity);
            var competing = TableJson.Serialize(entity.PartitionKey, entity.RowKey,
                basket with { Items = [new BasketItem("ESH-002", 1)] });
            competing["WriteToken"] = "another-writer";
            await Inner.UpsertAsync(table, competing, cancellationToken);
        }
    }

    private sealed class LastSequenceRaceGateway : DelegatingGateway
    {
        private readonly TaskCompletionSource _bothLookups = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _committed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _lookups;
        private int _queries;

        public override async Task<TableEntity?> GetAsync(string table, string partition, string row, CancellationToken cancellationToken)
        {
            var entity = await base.GetAsync(table, partition, row, cancellationToken);
            if (table == "orders" && row.StartsWith("purchase-", StringComparison.Ordinal) && entity is null)
            {
                var lookup = Interlocked.Increment(ref _lookups);
                if (lookup <= 2)
                {
                    if (lookup == 2)
                    {
                        _bothLookups.TrySetResult();
                    }

                    await _bothLookups.Task.WaitAsync(cancellationToken);
                }
            }

            return entity;
        }

        public override async Task<IReadOnlyList<TableEntity>> QueryAsync(string table, string? partition, CancellationToken cancellationToken)
        {
            if (table == "orders" && Interlocked.Increment(ref _queries) == 2)
            {
                await _committed.Task.WaitAsync(cancellationToken);
            }

            return await base.QueryAsync(table, partition, cancellationToken);
        }

        public override async Task<bool> TryAddBatchAsync(string table, IReadOnlyList<TableEntity> entities, CancellationToken cancellationToken)
        {
            var committed = await base.TryAddBatchAsync(table, entities, cancellationToken);
            if (committed)
            {
                _committed.TrySetResult();
            }

            return committed;
        }
    }

    private sealed class FailFirstClearGateway : DelegatingGateway
    {
        private int _committed;
        private int _failed;

        public override async Task<bool> TryAddBatchAsync(string table, IReadOnlyList<TableEntity> entities, CancellationToken cancellationToken)
        {
            var committed = await base.TryAddBatchAsync(table, entities, cancellationToken);
            if (committed)
            {
                Interlocked.Exchange(ref _committed, 1);
            }

            return committed;
        }

        public override Task<TableEntity?> GetAsync(string table, string partition, string row, CancellationToken cancellationToken)
        {
            if (table == "baskets" && Volatile.Read(ref _committed) == 1 && Interlocked.Exchange(ref _failed, 1) == 0)
            {
                throw new IOException("Simulated failure before the basket clear.");
            }

            return base.GetAsync(table, partition, row, cancellationToken);
        }
    }

    private sealed class PausedPurchaseGateway : DelegatingGateway
    {
        public TaskCompletionSource Committed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task<bool> TryAddBatchAsync(string table, IReadOnlyList<TableEntity> entities, CancellationToken cancellationToken)
        {
            var committed = await base.TryAddBatchAsync(table, entities, cancellationToken);
            if (committed)
            {
                Committed.TrySetResult();
                await Continue.Task.WaitAsync(cancellationToken);
            }

            return committed;
        }
    }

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

        public Task<bool> TryAddBatchAsync(string table, IReadOnlyList<TableEntity> entities, CancellationToken cancellationToken) =>
            _inner.TryAddBatchAsync(table, entities, cancellationToken);

        public Task<bool> TryReplaceAsync(string table, TableEntity entity, ETag ifMatch, CancellationToken cancellationToken) =>
            _inner.TryReplaceAsync(table, entity, ifMatch, cancellationToken);

        public Task UpsertAsync(string table, TableEntity entity, CancellationToken cancellationToken) =>
            _inner.UpsertAsync(table, entity, cancellationToken);
    }
}
