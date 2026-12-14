using System.Text;
using Azure;
using Azure.Data.Tables;
using Contoso.eShop.Infrastructure;

namespace Contoso.eShop.UnitTests;

internal sealed class InMemoryTableGateway : ITableGateway
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Table, string Partition, string Row), TableEntity> _entities = [];
    private long _version;

    public async Task<IReadOnlyList<TableEntity>> QueryAsync(string table, string? partition, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Yield();
        lock (_gate)
        {
            return _entities.Where(pair => pair.Key.Table == table && (partition is null || pair.Key.Partition == partition))
                .Select(pair => Clone(pair.Value)).ToArray();
        }
    }

    public Task<TableEntity?> GetAsync(string table, string partition, string row, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var entity = _entities.GetValueOrDefault((table, partition, row));
            return Task.FromResult(entity is null ? null : Clone(entity));
        }
    }

    public async Task<bool> TryAddAsync(string table, TableEntity entity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateEntity(entity);
        await Task.Yield();
        lock (_gate)
        {
            var key = (table, entity.PartitionKey, entity.RowKey);
            if (_entities.ContainsKey(key))
            {
                return false;
            }

            _entities.Add(key, Versioned(entity));
            return true;
        }
    }

    public async Task<bool> TryAddBatchAsync(string table, IReadOnlyList<TableEntity> entities, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var entity in entities)
        {
            ValidateEntity(entity);
        }

        if (entities.Count == 0 || entities.Select(entity => entity.PartitionKey).Distinct().Count() != 1)
        {
            throw new InvalidOperationException("A transaction must contain entities in one partition.");
        }

        await Task.Yield();
        lock (_gate)
        {
            var keys = entities.Select(entity => (table, entity.PartitionKey, entity.RowKey)).ToArray();
            if (keys.Distinct().Count() != keys.Length || keys.Any(_entities.ContainsKey))
            {
                return false;
            }

            for (var index = 0; index < keys.Length; index++)
            {
                _entities.Add(keys[index], Versioned(entities[index]));
            }

            return true;
        }
    }

    public Task<bool> TryReplaceAsync(string table, TableEntity entity, ETag ifMatch, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateEntity(entity);
        lock (_gate)
        {
            var key = (table, entity.PartitionKey, entity.RowKey);
            if (!_entities.TryGetValue(key, out var current) || !current.ETag.Equals(ifMatch))
            {
                return Task.FromResult(false);
            }

            _entities[key] = Versioned(entity);
            return Task.FromResult(true);
        }
    }

    public Task UpsertAsync(string table, TableEntity entity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateEntity(entity);
        lock (_gate)
        {
            _entities[(table, entity.PartitionKey, entity.RowKey)] = Versioned(entity);
        }

        return Task.CompletedTask;
    }

    private TableEntity Versioned(TableEntity entity)
    {
        var copy = Clone(entity);
        copy.ETag = new ETag($"\"{++_version}\"");
        return copy;
    }

    private static TableEntity Clone(TableEntity entity)
    {
        var copy = new TableEntity(entity.PartitionKey, entity.RowKey) { ETag = entity.ETag };
        foreach (var property in entity)
        {
            copy[property.Key] = property.Value;
        }

        return copy;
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
