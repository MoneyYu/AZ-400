using System.Text;
using Azure.Data.Tables;
using Contoso.eShop.Infrastructure;

namespace Contoso.eShop.UnitTests;

internal sealed class InMemoryTableGateway : ITableGateway
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Table, string Partition, string Row), TableEntity> _entities = [];

    public async Task<IReadOnlyList<TableEntity>> QueryAsync(string table, string? partition, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Yield();
        lock (_gate)
        {
            return _entities.Where(pair => pair.Key.Table == table && (partition is null || pair.Key.Partition == partition))
                .Select(pair => pair.Value).ToArray();
        }
    }

    public Task<TableEntity?> GetAsync(string table, string partition, string row, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_entities.GetValueOrDefault((table, partition, row)));
        }
    }

    public async Task<bool> TryAddAsync(string table, TableEntity entity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateEntity(entity);
        await Task.Yield();
        lock (_gate)
        {
            return _entities.TryAdd((table, entity.PartitionKey, entity.RowKey), entity);
        }
    }

    public Task UpsertAsync(string table, TableEntity entity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateEntity(entity);
        lock (_gate)
        {
            _entities[(table, entity.PartitionKey, entity.RowKey)] = entity;
        }

        return Task.CompletedTask;
    }

    private static void ValidateEntity(TableEntity entity)
    {
        ValidateKey(entity.PartitionKey);
        ValidateKey(entity.RowKey);
        var bytes = 0;
        foreach (var value in entity.Select(pair => pair.Value).OfType<string>())
        {
            var size = Encoding.Unicode.GetByteCount(value);
            if (size > 65536)
            {
                throw new InvalidOperationException("Table string property exceeds 64 KiB.");
            }

            bytes += size;
        }

        if (bytes > 1_048_576)
        {
            throw new InvalidOperationException("Table entity exceeds 1 MiB.");
        }
    }

    private static void ValidateKey(string key)
    {
        if (key.Length > 1024 || key.Any(c => c is '/' or '\\' or '#' or '?' || c <= '\u001f' || c is >= '\u007f' and <= '\u009f'))
        {
            throw new InvalidOperationException("Invalid Azure Table key.");
        }
    }
}
