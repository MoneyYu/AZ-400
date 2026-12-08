using System.Text.Json;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Infrastructure.Local;

/// <summary>Reads <c>seed-catalog.json</c>. The file is read on every call, so an edit shows up without a restart.</summary>
public sealed class LocalCatalogRepository(SampleDataLocator sampleData, ILogger<LocalCatalogRepository> logger) : ICatalogRepository
{
    public async Task<IReadOnlyList<CatalogItem>> ListAsync(CancellationToken cancellationToken = default)
    {
        var path = sampleData.CatalogPath;
        if (path is null || !File.Exists(path))
        {
            logger.LogWarning("seed-catalog.json was not found; the catalog is empty. Set OrderOps:SampleDataPath.");
            return [];
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
        var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;

        return OrderOpsJson.ReadSeedArray<CatalogItem>(buffer)
            .OrderBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>Seed orders (read-only) plus the orders created here, stored one JSON file per order under <c>App_Data\orders</c>.</summary>
public sealed class LocalOrderRepository(SampleDataLocator sampleData, LocalDataPaths paths, ILogger<LocalOrderRepository> logger) : IOrderRepository
{
    private readonly Lazy<IReadOnlyList<Order>> _seed = new(() => LoadSeed(sampleData, logger));

    public async Task<IReadOnlyList<Order>> ListAsync(CancellationToken cancellationToken = default)
    {
        var orders = new List<Order>(_seed.Value);
        var known = new HashSet<string>(orders.Select(order => order.Id), StringComparer.OrdinalIgnoreCase);

        if (Directory.Exists(paths.Orders))
        {
            foreach (var file in Directory.EnumerateFiles(paths.Orders, "*.json"))
            {
                var order = await ReadAsync(file, cancellationToken);
                if (order is not null && known.Add(order.Id))
                {
                    orders.Add(order);
                }
            }
        }

        return orders.OrderByDescending(order => order.OrderDate).ThenByDescending(order => order.Id, StringComparer.Ordinal).ToList();
    }

    public async Task<Order?> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!OrderIds.IsValid(id))
        {
            return null;
        }

        var path = Path.Combine(paths.Orders, id + ".json");
        if (File.Exists(path))
        {
            return await ReadAsync(path, cancellationToken);
        }

        return _seed.Value.FirstOrDefault(order => string.Equals(order.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> TryAddAsync(Order order, CancellationToken cancellationToken = default)
    {
        if (!OrderIds.IsValid(order.Id))
        {
            throw new ArgumentException($"'{order.Id}' is not a valid order id.", nameof(order));
        }

        if (_seed.Value.Any(seed => string.Equals(seed.Id, order.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        Directory.CreateDirectory(paths.Orders);
        var path = Path.Combine(paths.Orders, order.Id + ".json");
        try
        {
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true);
            await JsonSerializer.SerializeAsync(stream, order, OrderOpsJson.Indented, cancellationToken);
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            return false;
        }
    }

    private async Task<Order?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
            return await JsonSerializer.DeserializeAsync<Order>(stream, OrderOpsJson.Options, cancellationToken);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            logger.LogWarning(ex, "Skipping unreadable order file {File}.", Path.GetFileName(path));
            return null;
        }
    }

    private static IReadOnlyList<Order> LoadSeed(SampleDataLocator sampleData, ILogger logger)
    {
        var path = sampleData.OrdersPath;
        if (path is null || !File.Exists(path))
        {
            logger.LogWarning("seed-orders.json was not found; only orders created here will be listed. Set OrderOps:SampleDataPath.");
            return [];
        }

        using var stream = File.OpenRead(path);
        return OrderOpsJson.ReadSeedArray<Order>(stream);
    }
}
