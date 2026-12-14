using System.Collections.Concurrent;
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
            if (index < 0)
            {
                state.Baskets.Add(basket);
            }
            else
            {
                state.Baskets[index] = basket;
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

    private async Task<T> WriteAsync<T>(Func<SeedData, LocalState, T> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var seed = await _seed.GetAsync(cancellationToken).ConfigureAwait(false);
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

        await using var stream = File.OpenRead(_stateFile);
        var state = await JsonSerializer.DeserializeAsync<LocalState>(stream, StateJsonOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new JsonException($"The eShop state file is invalid: {_stateFile}");
        ValidateState(state, seed);
        return state;
    }

    private void ValidateState(LocalState state, SeedData seed)
    {
        if (state.Products is null || state.Orders is null || state.Reviews is null || state.Baskets is null ||
            state.Products.Any(item => item is null || string.IsNullOrWhiteSpace(item.Sku)) ||
            state.Orders.Any(order => order is null || string.IsNullOrWhiteSpace(order.Id) ||
                order.LineItems.Any(item => item is null || string.IsNullOrWhiteSpace(item.Sku))) ||
            state.Reviews.Any(review => review is null || string.IsNullOrWhiteSpace(review.Id) || string.IsNullOrWhiteSpace(review.ProductSku)) ||
            state.Baskets.Any(basket => basket is null || string.IsNullOrWhiteSpace(basket.Id) ||
                basket.Items.Any(item => item is null || string.IsNullOrWhiteSpace(item.Sku))))
        {
            throw new JsonException($"The eShop state file is invalid: {_stateFile}");
        }

        if (HasDuplicates(state.Products.Select(item => item.Sku), StringComparer.OrdinalIgnoreCase) ||
            HasDuplicates(state.Orders.Select(order => order.Id), StringComparer.OrdinalIgnoreCase) ||
            HasDuplicates(state.Reviews.Select(review => review.Id), StringComparer.OrdinalIgnoreCase) ||
            HasDuplicates(state.Baskets.Select(basket => basket.Id), StringComparer.Ordinal))
        {
            throw new JsonException($"The eShop state file contains duplicate keys: {_stateFile}");
        }

        var seedReviewIds = seed.Reviews.Select(review => review.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (state.Reviews.Any(review => seedReviewIds.Contains(review.Id)))
        {
            throw new JsonException($"The eShop state file contains a review ID already present in seed data: {_stateFile}");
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
            File.Move(nextFile, _stateFile, overwrite: true);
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
    }
}
