using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Contoso.eShop.Core;

namespace Contoso.eShop.Infrastructure;

public sealed class LocalJsonStore : IEshopStore
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> StateLocks = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private static readonly JsonSerializerOptions StateJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
    };
    private readonly SeedDataLoader _seed;
    private readonly string _stateFile;
    private readonly SemaphoreSlim _gate;

    public LocalJsonStore(string seedDirectory, string stateDataPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDataPath);
        _seed = new SeedDataLoader(seedDirectory);
        _stateFile = Path.Combine(Path.GetFullPath(stateDataPath), "eshop-state.json");
        _gate = StateLocks.GetOrAdd(_stateFile, static _ => new SemaphoreSlim(1, 1));
    }

    public Task<IReadOnlyList<CatalogItem>> GetProductsAsync(CancellationToken cancellationToken = default) =>
        ReadAsync<IReadOnlyList<CatalogItem>>((seed, state) => StoreData.Merge(seed.Products, state.Products, item => item.Sku), cancellationToken);

    public Task<CatalogItem?> GetProductAsync(string sku, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        return ReadAsync((seed, state) =>
            StoreData.Merge(seed.Products, state.Products, item => item.Sku).FirstOrDefault(item =>
                string.Equals(item.Sku, sku, StringComparison.OrdinalIgnoreCase)), cancellationToken);
    }

    public Task<IReadOnlyList<Order>> GetOrdersAsync(CancellationToken cancellationToken = default) =>
        ReadAsync<IReadOnlyList<Order>>((seed, state) => StoreData.Merge(seed.Orders, state.Orders, order => order.Id), cancellationToken);

    public Task<Order?> GetOrderAsync(string id, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return ReadAsync((seed, state) =>
            StoreData.Merge(seed.Orders, state.Orders, order => order.Id).FirstOrDefault(order =>
                string.Equals(order.Id, id, StringComparison.OrdinalIgnoreCase)), cancellationToken);
    }

    public Task<Order> AddOrderAsync(Order order, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        return WriteAsync((seed, state) =>
        {
            var id = OrderIds.Next(order.OrderDate, seed.Orders.Concat(state.Orders));
            var added = order with { Id = id };
            state.Orders.Add(added);
            return added;
        }, cancellationToken);
    }

    public Task<Order?> GetOrderByPurchaseKeyAsync(string purchaseKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purchaseKey);
        return ReadAsync((_, state) =>
        {
            var purchase = state.Purchases.FirstOrDefault(item => string.Equals(item.Key, purchaseKey, StringComparison.Ordinal));
            return purchase is null ? null : state.Orders.Single(order =>
                string.Equals(order.Id, purchase.OrderId, StringComparison.OrdinalIgnoreCase));
        }, cancellationToken);
    }

    public Task<PurchaseResult> PlaceOrderOnceAsync(
        Order order, string purchaseKey, string basketId, long basketRevision, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentException.ThrowIfNullOrWhiteSpace(purchaseKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(basketId);
        ArgumentOutOfRangeException.ThrowIfNegative(basketRevision);
        return WriteAsync((seed, state) =>
        {
            var purchase = state.Purchases.FirstOrDefault(item => string.Equals(item.Key, purchaseKey, StringComparison.Ordinal));
            if (purchase is not null)
            {
                var existing = state.Orders.Single(item =>
                    string.Equals(item.Id, purchase.OrderId, StringComparison.OrdinalIgnoreCase));
                return new PurchaseResult(existing, false, false);
            }

            var added = order with { Id = OrderIds.Next(order.OrderDate, seed.Orders.Concat(state.Orders)) };
            state.Orders.Add(added);
            state.Purchases.Add(new PurchaseMarker(purchaseKey, added.Id));
            var index = state.Baskets.FindIndex(item => string.Equals(item.Id, basketId, StringComparison.Ordinal));
            var cleared = index >= 0 && state.Baskets[index].Revision == basketRevision;
            if (cleared)
            {
                state.Baskets[index] = state.Baskets[index] with
                {
                    Items = [],
                    Revision = checked(basketRevision + 1),
                };
            }

            return new PurchaseResult(added, true, cleared);
        }, cancellationToken);
    }

    public Task<IReadOnlyList<ProductReview>> GetReviewsAsync(string? productSku = null, CancellationToken cancellationToken = default) =>
        ReadAsync<IReadOnlyList<ProductReview>>((seed, state) =>
            seed.Reviews.Concat(state.Reviews)
                .Where(review => productSku is null || string.Equals(review.ProductSku, productSku, StringComparison.OrdinalIgnoreCase))
                .ToArray(), cancellationToken);

    public Task<ProductReview> AddReviewAsync(ProductReview review, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(review);
        ArgumentException.ThrowIfNullOrWhiteSpace(review.ProductSku);
        return WriteAsync((seed, state) =>
        {
            var added = string.IsNullOrWhiteSpace(review.Id)
                ? review with { Id = $"REV-ESH-{Guid.NewGuid():N}" }
                : review;
            if (seed.Reviews.Concat(state.Reviews).Any(existing =>
                string.Equals(existing.Id, added.Id, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"A review with ID '{added.Id}' already exists.");
            }

            state.Reviews.Add(added);
            return added;
        }, cancellationToken);
    }

    public Task<Basket> GetBasketAsync(string visitorId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(visitorId);
        return ReadAsync((_, state) =>
            state.Baskets.FirstOrDefault(basket => string.Equals(basket.Id, visitorId, StringComparison.Ordinal))
            ?? new Basket(visitorId, []), cancellationToken);
    }

    public async Task SaveBasketAsync(Basket basket, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(basket);
        ArgumentException.ThrowIfNullOrWhiteSpace(basket.Id);
        await WriteAsync((_, state) =>
        {
            var index = state.Baskets.FindIndex(existing => string.Equals(existing.Id, basket.Id, StringComparison.Ordinal));
            var currentRevision = index < 0 ? 0 : state.Baskets[index].Revision;
            if (basket.Revision != currentRevision)
            {
                throw new BasketConcurrencyException();
            }

            var updated = basket with { Revision = checked(currentRevision + 1) };
            if (index < 0)
            {
                state.Baskets.Add(updated);
            }
            else
            {
                state.Baskets[index] = updated;
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveProductAsync(CatalogItem product, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentException.ThrowIfNullOrWhiteSpace(product.Sku);
        await WriteAsync((_, state) =>
        {
            var index = state.Products.FindIndex(existing => string.Equals(existing.Sku, product.Sku, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                state.Products.Add(product);
            }
            else
            {
                state.Products[index] = product;
            }

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> ReadAsync<T>(Func<SeedData, LocalState, T> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var seed = await _seed.GetAsync(cancellationToken).ConfigureAwait(false);
            var state = await ReadStateAsync(seed, cancellationToken).ConfigureAwait(false);
            return action(seed, state);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<FileStream> AcquireStateLockAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_stateFile) ?? throw new InvalidOperationException("The state path has no parent directory.");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, ".eshop-state.lock");
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<T> WriteAsync<T>(Func<SeedData, LocalState, T> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var seed = await _seed.GetAsync(cancellationToken).ConfigureAwait(false);
            await using var processLock = await AcquireStateLockAsync(cancellationToken).ConfigureAwait(false);
            var state = await ReadStateAsync(seed, cancellationToken).ConfigureAwait(false);
            var result = action(seed, state);
            ValidateState(state, seed);
            await WriteStateAsync(state, cancellationToken).ConfigureAwait(false);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<LocalState> ReadStateAsync(SeedData seed, CancellationToken cancellationToken)
    {
        if (!File.Exists(_stateFile))
        {
            return new LocalState();
        }

        await using var stream = OpenStateReadStream(_stateFile);
        var state = await JsonSerializer.DeserializeAsync<LocalState>(stream, StateJsonOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new JsonException($"The eShop state file is invalid: {_stateFile}");
        ValidateState(state, seed);
        return state;
    }

    internal static FileStream OpenStateReadStream(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

    private void ValidateState(LocalState state, SeedData seed)
    {
        if (state.Products is null || state.Orders is null || state.Reviews is null || state.Baskets is null || state.Purchases is null ||
            state.Products.Any(item => item is null || string.IsNullOrWhiteSpace(item.Sku)) ||
            state.Orders.Any(order => order is null || string.IsNullOrWhiteSpace(order.Id) ||
                order.LineItems.Any(item => item is null || string.IsNullOrWhiteSpace(item.Sku))) ||
            state.Reviews.Any(review => review is null || string.IsNullOrWhiteSpace(review.Id) || string.IsNullOrWhiteSpace(review.ProductSku)) ||
            state.Baskets.Any(basket => basket is null || string.IsNullOrWhiteSpace(basket.Id) ||
                basket.Revision < 0 || basket.Items.Any(item => item is null || string.IsNullOrWhiteSpace(item.Sku))) ||
            state.Purchases.Any(purchase => purchase is null || string.IsNullOrWhiteSpace(purchase.Key) || string.IsNullOrWhiteSpace(purchase.OrderId)))
        {
            throw new JsonException($"The eShop state file is invalid: {_stateFile}");
        }

        if (HasDuplicates(state.Products.Select(item => item.Sku), StringComparer.OrdinalIgnoreCase) ||
            HasDuplicates(state.Orders.Select(order => order.Id), StringComparer.OrdinalIgnoreCase) ||
            HasDuplicates(state.Reviews.Select(review => review.Id), StringComparer.OrdinalIgnoreCase) ||
            HasDuplicates(state.Baskets.Select(basket => basket.Id), StringComparer.Ordinal) ||
            HasDuplicates(state.Purchases.Select(purchase => purchase.Key), StringComparer.Ordinal))
        {
            throw new JsonException($"The eShop state file contains duplicate keys: {_stateFile}");
        }

        var seedReviewIds = seed.Reviews.Select(review => review.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (state.Reviews.Any(review => seedReviewIds.Contains(review.Id)))
        {
            throw new JsonException($"The eShop state file contains a review ID already present in seed data: {_stateFile}");
        }

        var orderIds = state.Orders.Select(order => order.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (state.Purchases.Any(purchase => !orderIds.Contains(purchase.OrderId)))
        {
            throw new JsonException($"The eShop state file contains a purchase without its order: {_stateFile}");
        }
    }

    private static bool HasDuplicates(IEnumerable<string> keys, StringComparer comparer)
    {
        var seen = new HashSet<string>(comparer);
        return keys.Any(key => !seen.Add(key));
    }

    private async Task WriteStateAsync(LocalState state, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_stateFile) ?? throw new InvalidOperationException("The state path has no parent directory.");
        Directory.CreateDirectory(directory);
        var nextFile = Path.Combine(directory, $".eshop-state-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(nextFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, state, StateJsonOptions, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(_stateFile))
            {
                File.Replace(nextFile, _stateFile, destinationBackupFileName: null);
            }
            else
            {
                File.Move(nextFile, _stateFile);
            }
        }
        finally
        {
            if (File.Exists(nextFile))
            {
                File.Delete(nextFile);
            }
        }
    }

    private sealed class LocalState
    {
        [JsonRequired]
        public List<CatalogItem> Products { get; set; } = [];
        [JsonRequired]
        public List<Order> Orders { get; set; } = [];
        [JsonRequired]
        public List<ProductReview> Reviews { get; set; } = [];
        [JsonRequired]
        public List<Basket> Baskets { get; set; } = [];
        public List<PurchaseMarker> Purchases { get; set; } = [];
    }

    private sealed record PurchaseMarker(string Key, string OrderId);
}
