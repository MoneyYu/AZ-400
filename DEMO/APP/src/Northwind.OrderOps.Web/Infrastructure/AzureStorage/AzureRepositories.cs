using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Infrastructure.AzureStorage;

/// <summary>Reads the <c>products</c> table. Any partition is accepted, so a differently keyed seed still loads.</summary>
public sealed class AzureCatalogRepository(AzureStorageContext storage, ILogger<AzureCatalogRepository> logger) : ICatalogRepository
{
    public async Task<IReadOnlyList<CatalogItem>> ListAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<CatalogItem>();

        try
        {
            await foreach (var entity in storage.Products.QueryAsync<TableEntity>(maxPerPage: 1000, cancellationToken: cancellationToken))
            {
                items.Add(TableEntityMapper.ToCatalogItem(entity));
            }
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            logger.LogWarning("The products table does not exist yet; run the seed script. ({ErrorCode})", ex.ErrorCode);
        }

        return items
            .OrderBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>The <c>orders</c> table: the seeded orders plus the orders created by this app (partition <c>orders</c>).</summary>
public sealed class AzureOrderRepository(AzureStorageContext storage, ILogger<AzureOrderRepository> logger) : IOrderRepository
{
    public async Task<IReadOnlyList<Order>> ListAsync(CancellationToken cancellationToken = default)
    {
        var orders = new List<Order>();

        try
        {
            await foreach (var entity in storage.Orders.QueryAsync<TableEntity>(maxPerPage: 1000, cancellationToken: cancellationToken))
            {
                var order = TryMap(entity);
                if (order is not null)
                {
                    orders.Add(order);
                }
            }
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            logger.LogWarning("The orders table does not exist yet; it is created with the first order. ({ErrorCode})", ex.ErrorCode);
        }

        return orders.OrderByDescending(order => order.OrderDate).ThenByDescending(order => order.Id, StringComparer.Ordinal).ToList();
    }

    public async Task<Order?> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        if (!OrderIds.IsValid(id))
        {
            return null;
        }

        try
        {
            var direct = await storage.Orders.GetEntityIfExistsAsync<TableEntity>(TableEntityMapper.OrdersPartition, id, cancellationToken: cancellationToken);
            if (direct.HasValue)
            {
                return TryMap(direct.Value!);
            }

            var filter = TableClient.CreateQueryFilter($"RowKey eq {id}");
            await foreach (var entity in storage.Orders.QueryAsync<TableEntity>(filter, maxPerPage: 1, cancellationToken: cancellationToken))
            {
                return TryMap(entity);
            }
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            // Table not created yet: there is nothing to find.
        }

        return null;
    }

    public async Task<bool> TryAddAsync(Order order, CancellationToken cancellationToken = default)
    {
        if (!OrderIds.IsValid(order.Id))
        {
            throw new ArgumentException($"'{order.Id}' is not a valid order id.", nameof(order));
        }

        var entity = TableEntityMapper.ToEntity(order);
        try
        {
            await storage.Orders.AddEntityAsync(entity, cancellationToken);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            return false;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            await storage.Orders.CreateIfNotExistsAsync(cancellationToken);
            await storage.Orders.AddEntityAsync(entity, cancellationToken);
            return true;
        }
    }

    private Order? TryMap(TableEntity entity)
    {
        try
        {
            return TableEntityMapper.ToOrder(entity);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidCastException or OverflowException)
        {
            logger.LogWarning(ex, "Skipping order row {RowKey} that could not be read.", entity.RowKey);
            return null;
        }
    }
}
