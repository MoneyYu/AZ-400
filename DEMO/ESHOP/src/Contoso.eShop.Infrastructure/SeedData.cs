using System.Text.Json;
using Contoso.eShop.Core;

namespace Contoso.eShop.Infrastructure;

internal sealed record SeedData(
    IReadOnlyList<CatalogItem> Products,
    IReadOnlyList<Order> Orders,
    IReadOnlyList<ProductReview> Reviews);

internal sealed class SeedDataLoader
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Lazy<Task<SeedData>> _seed;

    public SeedDataLoader(string seedDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seedDirectory);
        var path = Path.GetFullPath(seedDirectory);
        _seed = new Lazy<Task<SeedData>>(() => LoadAsync(path));
    }

    public Task<SeedData> GetAsync(CancellationToken cancellationToken) => _seed.Value.WaitAsync(cancellationToken);

    private static async Task<SeedData> LoadAsync(string directory)
    {
        var products = ReadAsync<CatalogItem>(Path.Combine(directory, "catalog.json"));
        var orders = ReadAsync<Order>(Path.Combine(directory, "orders.json"));
        var reviews = ReadAsync<ProductReview>(Path.Combine(directory, "reviews.json"));
        await Task.WhenAll(products, orders, reviews).ConfigureAwait(false);
        return new SeedData(await products, await orders, await reviews);
    }

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(string path)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<T>>(stream, JsonOptions).ConfigureAwait(false)
            ?? throw new JsonException($"Seed data must be an array: {path}");
    }
}
