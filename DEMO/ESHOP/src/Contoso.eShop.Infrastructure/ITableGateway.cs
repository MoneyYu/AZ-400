using Azure.Data.Tables;

namespace Contoso.eShop.Infrastructure;

internal interface ITableGateway
{
    Task<IReadOnlyList<TableEntity>> QueryAsync(string table, string? partition, CancellationToken cancellationToken);
    Task<TableEntity?> GetAsync(string table, string partition, string row, CancellationToken cancellationToken);
    Task<bool> TryAddAsync(string table, TableEntity entity, CancellationToken cancellationToken);
    Task UpsertAsync(string table, TableEntity entity, CancellationToken cancellationToken);
}
