using Azure;
using Azure.Data.Tables;

namespace Contoso.eShop.Infrastructure;

internal sealed class AzureTableGateway : ITableGateway
{
    private readonly Lazy<TableServiceClient> _service;

    public AzureTableGateway(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _service = new Lazy<TableServiceClient>(() => new TableServiceClient(connectionString));
    }

    internal AzureTableGateway(TableServiceClient service)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = new Lazy<TableServiceClient>(() => service);
    }

    public async Task<IReadOnlyList<TableEntity>> QueryAsync(string table, string? partition, CancellationToken cancellationToken)
    {
        var client = await OpenAsync(table, cancellationToken).ConfigureAwait(false);
        var filter = partition is null ? null : TableClient.CreateQueryFilter($"PartitionKey eq {partition}");
        var entities = new List<TableEntity>();
        await foreach (var entity in client.QueryAsync<TableEntity>(filter: filter, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            entities.Add(entity);
        }

        return entities;
    }

    public async Task<TableEntity?> GetAsync(string table, string partition, string row, CancellationToken cancellationToken)
    {
        var client = await OpenAsync(table, cancellationToken).ConfigureAwait(false);
        var response = await client.GetEntityIfExistsAsync<TableEntity>(partition, row, cancellationToken: cancellationToken).ConfigureAwait(false);
        return response.HasValue ? response.Value : null;
    }

    public async Task<bool> TryAddAsync(string table, TableEntity entity, CancellationToken cancellationToken)
    {
        var client = await OpenAsync(table, cancellationToken).ConfigureAwait(false);
        try
        {
            await client.AddEntityAsync(entity, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException exception) when (
            exception.Status == 409 && string.Equals(exception.ErrorCode, "EntityAlreadyExists", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
    }

    public async Task<bool> TryAddBatchAsync(string table, IReadOnlyList<TableEntity> entities, CancellationToken cancellationToken)
    {
        var client = await OpenAsync(table, cancellationToken).ConfigureAwait(false);
        try
        {
            var actions = entities.Select(entity => new TableTransactionAction(TableTransactionActionType.Add, entity));
            await client.SubmitTransactionAsync(actions, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException exception) when (
            exception.Status == 409 && string.Equals(exception.ErrorCode, "EntityAlreadyExists", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
    }

    public async Task<bool> TryReplaceAsync(string table, TableEntity entity, ETag ifMatch, CancellationToken cancellationToken)
    {
        var client = await OpenAsync(table, cancellationToken).ConfigureAwait(false);
        try
        {
            await client.UpdateEntityAsync(entity, ifMatch, TableUpdateMode.Replace, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (RequestFailedException exception) when (exception.Status == 412 ||
            (exception.Status == 404 &&
                (string.Equals(exception.ErrorCode, "EntityNotFound", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(exception.ErrorCode, "ResourceNotFound", StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }
    }

    public async Task UpsertAsync(string table, TableEntity entity, CancellationToken cancellationToken)
    {
        var client = await OpenAsync(table, cancellationToken).ConfigureAwait(false);
        await client.UpsertEntityAsync(entity, TableUpdateMode.Replace, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TableClient> OpenAsync(string table, CancellationToken cancellationToken)
    {
        var client = _service.Value.GetTableClient(table);
        await client.CreateIfNotExistsAsync(cancellationToken).ConfigureAwait(false);
        return client;
    }
}
