using System.Diagnostics;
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
    public async Task AtomicStateReplacementSucceedsWhileAReaderIsOpen()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        await store.SaveProductAsync(product);
        var statePath = Path.Combine(scope.StateDirectory, "eshop-state.json");
        await using var reader = LocalJsonStore.OpenStateReadStream(statePath);

        await Open(scope).SaveProductAsync(product with { Name = "Updated with reader open" });

        Assert.Equal("Updated with reader open", (await Open(scope).GetProductAsync(product.Sku))?.Name);
        using var oldState = await JsonDocument.ParseAsync(reader);
        var oldProduct = Assert.Single(oldState.RootElement.GetProperty("products").EnumerateArray());
        Assert.Equal(product.Name, oldProduct.GetProperty("name").GetString());
        Assert.Empty(Directory.GetFiles(scope.StateDirectory, ".eshop-state-*.bak"));
        Assert.Empty(Directory.GetFiles(scope.StateDirectory, ".eshop-state-*.tmp"));
    }

    [Fact]
    public async Task FailedReplacementBeforeBackupKeepsOriginalAndStagedRecovery()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        await store.SaveProductAsync(product with { Name = "Previously saved" });
        var failing = new LocalJsonStore(EshopTestScope.SeedDirectory, scope.StateDirectory,
            static (_, _, _) => throw new IOException("Simulated failure before moving the original."));

        await Assert.ThrowsAsync<IOException>(() => failing.SaveProductAsync(product with { Name = "Unconfirmed update" }));

        Assert.Equal("Previously saved", (await Open(scope).GetProductAsync(product.Sku))?.Name);
        Assert.Single(Directory.GetFiles(scope.StateDirectory, ".eshop-state-*.tmp"));
        Assert.Empty(Directory.GetFiles(scope.StateDirectory, ".eshop-state-*.bak"));
    }

    [Fact]
    public async Task FailedReplacementRestoresOriginalStateAndRetainsStagedRecovery()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        await store.SaveProductAsync(product with { Name = "Previously saved" });
        var failing = new LocalJsonStore(EshopTestScope.SeedDirectory, scope.StateDirectory, static (_, destination, backup) =>
        {
            File.Move(destination, backup);
            throw new IOException("Simulated failed replacement after moving the original.");
        });

        await Assert.ThrowsAsync<IOException>(() => failing.SaveProductAsync(product with { Name = "Unconfirmed update" }));

        Assert.Equal("Previously saved", (await Open(scope).GetProductAsync(product.Sku))?.Name);
        var staged = Assert.Single(Directory.GetFiles(scope.StateDirectory, ".eshop-state-*.tmp"));
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(staged));
        var stagedProduct = Assert.Single(json.RootElement.GetProperty("products").EnumerateArray());
        Assert.Equal("Unconfirmed update", stagedProduct.GetProperty("name").GetString());
    }

    [Fact]
    public async Task MissingStateWithRecoveryFilesFailsClosedWhenRestoreCannotComplete()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        await store.SaveProductAsync(product with { Name = "Previously saved" });
        var statePath = Path.Combine(scope.StateDirectory, "eshop-state.json");
        var failing = new LocalJsonStore(EshopTestScope.SeedDirectory, scope.StateDirectory, static (_, destination, backup) =>
        {
            File.Move(destination, backup);
            Directory.CreateDirectory(destination);
            throw new IOException("Simulated failed replacement and blocked restoration.");
        });

        await Assert.ThrowsAsync<IOException>(() => failing.SaveProductAsync(product with { Name = "Unconfirmed update" }));
        Directory.Delete(statePath);
        var backup = Assert.Single(Directory.GetFiles(scope.StateDirectory, ".eshop-state-*.bak"));
        Assert.Single(Directory.GetFiles(scope.StateDirectory, ".eshop-state-*.tmp"));
        var error = await Assert.ThrowsAsync<IOException>(() => Open(scope).GetProductAsync(product.Sku));
        Assert.Contains("recovery", error.Message.ToLowerInvariant());

        File.Move(backup, statePath);
        Assert.Equal("Previously saved", (await Open(scope).GetProductAsync(product.Sku))?.Name);
    }

    [Theory]
    [InlineData(".bak")]
    [InlineData(".tmp")]
    public async Task MissingStateWithOnlyARecoveryFileDoesNotReturnAnEmptyStore(string extension)
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        await store.SaveProductAsync(product with { Name = "Previously saved" });
        var statePath = Path.Combine(scope.StateDirectory, "eshop-state.json");
        var recoveryPath = Path.Combine(scope.StateDirectory, $".eshop-state-recovery{extension}");
        File.Move(statePath, recoveryPath);

        await Assert.ThrowsAsync<IOException>(() => Open(scope).GetProductAsync(product.Sku));

        File.Move(recoveryPath, statePath);
        Assert.Equal("Previously saved", (await Open(scope).GetProductAsync(product.Sku))?.Name);
    }

    [Theory]
    [InlineData(".tmp")]
    [InlineData(".pending")]
    public async Task ReaderWaitsForAnActiveWriterWhenStateIsTemporarilyMissing(string extension)
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        await store.SaveProductAsync(product with { Name = "Previously saved" });
        var observer = Open(scope);
        await observer.GetProductAsync(product.Sku);
        var statePath = Path.Combine(scope.StateDirectory, "eshop-state.json");
        var staged = Path.Combine(scope.StateDirectory, $".eshop-state-in-progress{extension}");
        using var heldLock = new FileStream(Path.Combine(scope.StateDirectory, ".eshop-state.lock"),
            FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        File.Move(statePath, staged);

        var read = observer.GetProductAsync(product.Sku);
        try
        {
            await Task.Delay(300);
            Assert.False(read.IsCompleted);
            File.Move(staged, statePath);
        }
        finally
        {
            heldLock.Dispose();
        }

        Assert.Equal("Previously saved", (await read)?.Name);
    }

    [Fact]
    public async Task WindowsStateReplacementSucceedsWhileAnotherProcessReads()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var scope = new EshopTestScope();
        var store = Open(scope);
        var product = Assert.IsType<CatalogItem>(await store.GetProductAsync("ESH-001"));
        await store.SaveProductAsync(product);
        var statePath = Path.Combine(scope.StateDirectory, "eshop-state.json");
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(
            "$reader = [IO.FileStream]::new($env:ESHOP_STATE_FILE, [IO.FileMode]::Open, [IO.FileAccess]::Read, " +
            "([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)); [Console]::WriteLine('ready'); " +
            "[Console]::In.ReadLine() | Out-Null; $reader.Dispose()");
        start.Environment["ESHOP_STATE_FILE"] = statePath;
        using var reader = Process.Start(start) ?? throw new InvalidOperationException("Could not start the reader process.");
        try
        {
            Assert.Equal("ready", await reader.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15)));

            await Open(scope).SaveProductAsync(product with { Name = "Updated with another process reading" });

            Assert.Equal("Updated with another process reading", (await store.GetProductAsync(product.Sku))?.Name);
        }
        finally
        {
            if (!reader.HasExited)
            {
                await reader.StandardInput.WriteLineAsync("stop");
                try
                {
                    await reader.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (TimeoutException)
                {
                    reader.Kill(entireProcessTree: true);
                    await reader.WaitForExitAsync();
                }
            }
        }
    }

    [Fact]
    public async Task WindowsWriterWaitsForAnotherProcessHoldingTheStateLock()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var scope = new EshopTestScope();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var store = Open(scope);
        await store.GetProductsAsync(cancellation.Token);
        Directory.CreateDirectory(scope.StateDirectory);
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(
            "$lock = [IO.FileStream]::new($env:ESHOP_LOCK_FILE, [IO.FileMode]::OpenOrCreate, " +
            "[IO.FileAccess]::ReadWrite, [IO.FileShare]::None); [Console]::WriteLine('ready'); " +
            "[Console]::In.ReadLine() | Out-Null; $lock.Dispose()");
        start.Environment["ESHOP_LOCK_FILE"] = Path.Combine(scope.StateDirectory, ".eshop-state.lock");
        using var holder = Process.Start(start) ?? throw new InvalidOperationException("Could not start the lock holder.");
        try
        {
            Assert.Equal("ready", await holder.StandardOutput.ReadLineAsync().WaitAsync(cancellation.Token));
            var write = store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]), cancellation.Token);
            await Task.Delay(500, cancellation.Token);
            Assert.False(write.IsCompleted);

            await holder.StandardInput.WriteLineAsync("release");
            await holder.WaitForExitAsync(cancellation.Token);
            await write.WaitAsync(cancellation.Token);

            Assert.Single((await store.GetBasketAsync("visitor", cancellation.Token)).Items);
        }
        finally
        {
            if (!holder.HasExited)
            {
                holder.Kill(entireProcessTree: true);
                await holder.WaitForExitAsync();
            }
        }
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
    public async Task LegacyBasketWithoutRevisionCanStillBeReadAndUpdated()
    {
        using var scope = new EshopTestScope();
        Directory.CreateDirectory(scope.StateDirectory);
        var path = Path.Combine(scope.StateDirectory, "eshop-state.json");
        await File.WriteAllTextAsync(path,
            """{"products":[],"orders":[],"reviews":[],"baskets":[{"id":"visitor","items":[{"sku":"ESH-001","quantity":1}]}]}""");
        var store = Open(scope);
        var oldBasket = await store.GetBasketAsync("visitor");

        await store.SaveBasketAsync(oldBasket with { Items = [new BasketItem("ESH-001", 2)] });

        var updated = await store.GetBasketAsync("visitor");
        Assert.Equal(0, oldBasket.Revision);
        Assert.Equal(1, updated.Revision);
        Assert.Equal(2, Assert.Single(updated.Items).Quantity);
    }

    [Fact]
    public async Task StaleBasketSaveCannotOverwriteANewerMutation()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        var stale = await store.GetBasketAsync("visitor");
        await store.SaveBasketAsync(stale with { Items = [new BasketItem("ESH-001", 1)] });

        await Assert.ThrowsAsync<BasketConcurrencyException>(() =>
            Open(scope).SaveBasketAsync(stale with { Items = [new BasketItem("ESH-002", 1)] }));

        var saved = await store.GetBasketAsync("visitor");
        Assert.Equal(1, saved.Revision);
        Assert.Equal("ESH-001", Assert.Single(saved.Items).Sku);
    }

    [Fact]
    public async Task ConcurrentStoresReturnOneOrderForTheSamePurchaseKey()
    {
        using var scope = new EshopTestScope();
        var first = Open(scope);
        await first.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        var basket = await first.GetBasketAsync("visitor");
        var order = Assert.IsType<Order>(await first.GetOrderAsync("ORD-ESH-2026-0001"));

        var results = await Task.WhenAll(
            first.PlaceOrderOnceAsync(order, "purchase-one", basket.Id, basket.Revision),
            Open(scope).PlaceOrderOnceAsync(order, "purchase-one", basket.Id, basket.Revision));

        Assert.Single(results.Select(result => result.Order.Id).Distinct());
        Assert.Single(results, result => result.Created);
        var reloaded = Open(scope);
        Assert.Equal(251, (await reloaded.GetOrdersAsync()).Count);
        Assert.Equal(results[0].Order.Id, (await reloaded.GetOrderByPurchaseKeyAsync("purchase-one"))?.Id);
        var cleared = await reloaded.GetBasketAsync(basket.Id);
        Assert.Empty(cleared.Items);
        Assert.Equal(basket.Revision + 1, cleared.Revision);
    }

    [Fact]
    public async Task PurchaseDoesNotClearABasketWithANewerRevision()
    {
        using var scope = new EshopTestScope();
        var store = Open(scope);
        await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));
        var purchasedBasket = await store.GetBasketAsync("visitor");
        await store.SaveBasketAsync(purchasedBasket with { Items = [new BasketItem("ESH-002", 2)] });
        var order = Assert.IsType<Order>(await store.GetOrderAsync("ORD-ESH-2026-0001"));

        var result = await store.PlaceOrderOnceAsync(order, "older-purchase", purchasedBasket.Id, purchasedBasket.Revision);
        var current = await store.GetBasketAsync("visitor");

        Assert.True(result.Created);
        Assert.False(result.BasketCleared);
        Assert.Equal(purchasedBasket.Revision + 1, current.Revision);
        Assert.Equal(new BasketItem("ESH-002", 2), Assert.Single(current.Items));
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
