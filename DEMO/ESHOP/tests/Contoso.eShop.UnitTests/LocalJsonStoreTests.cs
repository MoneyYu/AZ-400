using System.Text.Json;
using Contoso.eShop.Core;
using Contoso.eShop.Infrastructure;

namespace Contoso.eShop.UnitTests;

public sealed class LocalJsonStoreTests
{
    [Fact]
    public async Task LoadsRealSeedDataWithoutMutatingIt()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var products = await store.GetProductsAsync();
        var orders = await store.GetOrdersAsync();
        var reviews = await store.GetReviewsAsync();

        Assert.Equal(120, products.Count);
        Assert.Equal(250, orders.Count);
        Assert.Equal(300, reviews.Count);
        Assert.Equal("CloverMire", products[0].Brand);
        Assert.Equal(108.25m, products[0].UnitPrice);
        Assert.Equal(new DateOnly(2026, 1, 8), orders[0].OrderDate);
        Assert.Equal("buyer001@fictional.example", orders[0].Contact.Email);
        Assert.Equal("ESH-118", reviews[0].ProductSku);
        Assert.Equal(new DateOnly(2026, 2, 4), reviews[0].ReviewDate);
        Assert.False(Directory.Exists(scope.StateDirectory));
    }

    [Fact]
    public async Task ProductEditsAndNewOrdersMergeWithoutDuplicates()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        var seedOrder = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));

        await store.SaveProductAsync(product with { Name = "Updated name", StockOnHand = 7 });
        var added = await store.AddOrderAsync(seedOrder);
        var reloaded = Open(scope);
        var products = await reloaded.GetProductsAsync();
        var orders = await reloaded.GetOrdersAsync();

        Assert.Equal(120, products.Count);
        Assert.Single(products, p => p.Sku == "ESH-001");
        Assert.Equal("Updated name", (await reloaded.GetProductAsync("esh-001"))?.Name);
        Assert.Equal("ORD-ESH-2026-0251", added.Id);
        Assert.Equal(251, orders.Count);
        Assert.Equal(251, orders.Select(o => o.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var saved = Assert.IsType<Order>(await reloaded.GetOrderAsync(added.Id));
        Assert.Equal(added.Id, saved.Id);
        Assert.Equal(added.CustomerName, saved.CustomerName);
        Assert.Equal(added.LineItems, saved.LineItems);
        Assert.Equal("CloverMire Slate Travel Mug", (await OpenNewState().GetProductAsync("ESH-001"))?.Name);

        LocalJsonStore OpenNewState() => new(EshopTestScope.SeedDirectory, Path.Combine(scope.StateDirectory, "unused"));
    }

    [Fact]
    public async Task NewOrderSequencesContinuePastSeedDataAcrossYears()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var seedOrder = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));

        var laterYear = await store.AddOrderAsync(seedOrder with { OrderDate = new DateOnly(2027, 1, 1) });
        var seedYear = await store.AddOrderAsync(seedOrder);

        Assert.Equal("ORD-ESH-2027-0251", laterYear.Id);
        Assert.Equal("ORD-ESH-2026-0252", seedYear.Id);
    }

    [Fact]
    public async Task BasketPersistsByVisitorAndDoesNotShareMutableInput()
    {
        using var scope = new EshopTestScope();
        var items = new List<BasketItem> { new("ESH-001", 2) };
        var basket = new Basket("visitor/42", items);
        items.Add(new BasketItem("ESH-002", 3));

        await Open(scope).SaveBasketAsync(basket);
        var saved = await Open(scope).GetBasketAsync("visitor/42");
        var other = await Open(scope).GetBasketAsync("visitor/other");

        Assert.Equal("visitor/42", saved.Id);
        Assert.Equal(new BasketItem("ESH-001", 2), Assert.Single(saved.Items));
        Assert.Empty(other.Items);
        Assert.Equal("visitor/other", other.Id);
    }

    [Fact]
    public async Task NewReviewsAreSavedAndFilteredByProduct()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var seedReview = (await store.GetReviewsAsync("ESH-118"))[0];
        var added = await store.AddReviewAsync(seedReview with { Id = "", Title = "Classroom review" });
        var reloaded = Open(scope);

        Assert.False(string.IsNullOrWhiteSpace(added.Id));
        Assert.Contains(await reloaded.GetReviewsAsync("ESH-118"), review => review.Id == added.Id && review.Title == "Classroom review");
        Assert.DoesNotContain(await reloaded.GetReviewsAsync("ESH-001"), review => review.Id == added.Id);
        Assert.Equal(301, (await reloaded.GetReviewsAsync()).Count);
    }

    [Theory]
    [InlineData("{ broken json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"products\":null}")]
    [InlineData("{\"products\":[],\"orders\":[],\"reviews\":[],\"baskets\":null}")]
    [InlineData("{\"products\":[null],\"orders\":[],\"reviews\":[],\"baskets\":[]}")]
    [InlineData("{\"products\":[{}],\"orders\":[],\"reviews\":[],\"baskets\":[]}")]
    public async Task MalformedStateFailsWithoutOverwritingIt(string contents)
    {
        using var scope = new EshopTestScope();
        Directory.CreateDirectory(scope.StateDirectory);
        var path = Path.Combine(scope.StateDirectory, "eshop-state.json");
        await File.WriteAllTextAsync(path, contents);
        var store = Open(scope);

        await Assert.ThrowsAsync<JsonException>(() => store.GetProductsAsync());
        await Assert.ThrowsAsync<JsonException>(() => store.SaveBasketAsync(new Basket("visitor", [])));
        Assert.Equal(contents, await File.ReadAllTextAsync(path));
        Assert.Equal(120, (await OpenNewState().GetProductsAsync()).Count);

        LocalJsonStore OpenNewState() => new(EshopTestScope.SeedDirectory, Path.Combine(scope.StateDirectory, "unused"));
    }

    [Fact]
    public async Task DuplicateStateKeysAreRejectedBeforeAnyWrite()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        var contents = JsonSerializer.Serialize(new
        {
            products = new[] { product, product },
            orders = Array.Empty<Order>(),
            reviews = Array.Empty<ProductReview>(),
            baskets = Array.Empty<Basket>(),
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Directory.CreateDirectory(scope.StateDirectory);
        var path = Path.Combine(scope.StateDirectory, "eshop-state.json");
        await File.WriteAllTextAsync(path, contents);

        await Assert.ThrowsAsync<JsonException>(() => store.SaveBasketAsync(new Basket("visitor", [])));
        Assert.Equal(contents, await File.ReadAllTextAsync(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StateReviewIdsCannotDuplicateSeedReviewIds(bool changeCase)
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var seedReview = (await store.GetReviewsAsync())[0];
        var seedPath = Path.Combine(EshopTestScope.SeedDirectory, "reviews.json");
        var originalSeed = await File.ReadAllTextAsync(seedPath);
        var duplicate = seedReview with { Id = changeCase ? seedReview.Id.ToLowerInvariant() : seedReview.Id };
        var contents = JsonSerializer.Serialize(new
        {
            products = Array.Empty<CatalogItem>(),
            orders = Array.Empty<Order>(),
            reviews = new[] { duplicate },
            baskets = Array.Empty<Basket>(),
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Directory.CreateDirectory(scope.StateDirectory);
        var statePath = Path.Combine(scope.StateDirectory, "eshop-state.json");
        await File.WriteAllTextAsync(statePath, contents);

        await Assert.ThrowsAsync<JsonException>(() => store.GetReviewsAsync());
        await Assert.ThrowsAsync<JsonException>(() => store.SaveBasketAsync(new Basket("visitor", [])));
        Assert.Equal(contents, await File.ReadAllTextAsync(statePath));
        Assert.Equal(originalSeed, await File.ReadAllTextAsync(seedPath));
    }

    [Theory]
    [InlineData("products")]
    [InlineData("Products")]
    public async Task DuplicateJsonPropertiesCannotSilentlyDiscardSavedState(string duplicateProperty)
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        await store.SaveProductAsync(product with { Name = "Saved edit" });
        var path = Path.Combine(scope.StateDirectory, "eshop-state.json");
        var original = await File.ReadAllTextAsync(path);
        var contents = original.Insert(original.LastIndexOf('}'), $",\"{duplicateProperty}\":[]");
        await File.WriteAllTextAsync(path, contents);

        await Assert.ThrowsAsync<JsonException>(() => store.GetProductsAsync());
        await Assert.ThrowsAsync<JsonException>(() => store.SaveBasketAsync(new Basket("visitor", [])));
        Assert.Equal(contents, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task InvalidNestedItemsCannotMakeSavedStateUnreadable()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));
        await store.SaveProductAsync(product with { Name = "Saved edit" });
        var path = Path.Combine(scope.StateDirectory, "eshop-state.json");
        var original = await File.ReadAllTextAsync(path);

        await Assert.ThrowsAsync<JsonException>(() =>
            store.SaveBasketAsync(new Basket("visitor", [new BasketItem("", 1)])));
        await Assert.ThrowsAsync<JsonException>(() =>
            store.AddOrderAsync(order with { LineItems = [null!] }));

        Assert.Equal(original, await File.ReadAllTextAsync(path));
        Assert.Equal("Saved edit", (await Open(scope).GetProductAsync("ESH-001"))?.Name);
    }

    [Fact]
    public async Task ConcurrentStoresRetainAllOrdersAndReviews()
    {
        using var scope = new EshopTestScope();
        var initial = Open(scope);
        var order = Assert.IsType<Order>(await initial.GetOrderAsync("ORD-ESH-2026-0001"));
        var review = (await initial.GetReviewsAsync("ESH-118"))[0];
        var orderTasks = Enumerable.Range(0, 20)
            .Select(_ => Open(scope).AddOrderAsync(order))
            .ToArray();
        var reviewTasks = Enumerable.Range(0, 20)
            .Select(i => Open(scope).AddReviewAsync(review with { Id = "", Title = $"Review {i}" }))
            .ToArray();

        var addedOrders = await Task.WhenAll(orderTasks);
        var addedReviews = await Task.WhenAll(reviewTasks);
        var reloaded = Open(scope);

        Assert.Equal(20, addedOrders.Select(o => o.Id).Distinct().Count());
        Assert.Equal(20, addedReviews.Select(r => r.Id).Distinct().Count());
        var savedOrders = await reloaded.GetOrdersAsync();
        var savedReviews = await reloaded.GetReviewsAsync();
        Assert.Equal(270, savedOrders.Count);
        Assert.Equal(320, savedReviews.Count);
        Assert.All(addedOrders, added => Assert.Contains(savedOrders, saved => saved.Id == added.Id));
        Assert.All(addedReviews, added => Assert.Contains(savedReviews, saved => saved.Id == added.Id));
    }

    private static LocalJsonStore Open(EshopTestScope scope) =>
        new(EshopTestScope.SeedDirectory, scope.StateDirectory);
}
