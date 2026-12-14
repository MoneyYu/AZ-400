using System.Text;
using System.Text.Json;
using Azure.Data.Tables;

namespace Contoso.eShop.Infrastructure;

internal static class TableJson
{
    private const int ChunkLength = 30_000;
    private const int MaximumChunks = 15;

    public static TableEntity Serialize<T>(string partition, string row, T value)
    {
        var json = JsonSerializer.Serialize(value, SeedDataLoader.JsonOptions);
        if (json.Length > ChunkLength * MaximumChunks)
        {
            throw new InvalidOperationException("The JSON value is too large for one Azure Table entity.");
        }

        var entity = new TableEntity(partition, row);
        var offset = 0;
        var count = 0;
        while (offset < json.Length)
        {
            var length = Math.Min(ChunkLength, json.Length - offset);
            if (offset + length < json.Length && char.IsHighSurrogate(json[offset + length - 1]) &&
                char.IsLowSurrogate(json[offset + length]))
            {
                length--;
            }

            entity[$"Json{count:D2}"] = json.Substring(offset, length);
            offset += length;
            count++;
        }

        if (count > MaximumChunks)
        {
            throw new InvalidOperationException("The JSON value is too large for one Azure Table entity.");
        }

        entity["JsonChunkCount"] = count;
        return entity;
    }

    public static T Deserialize<T>(TableEntity entity)
    {
        if (!entity.TryGetValue("JsonChunkCount", out var value) || value is not int count || count is < 1 or > MaximumChunks)
        {
            throw new JsonException("The Azure Table entity has an invalid JSON chunk count.");
        }

        var json = new StringBuilder();
        for (var index = 0; index < count; index++)
        {
            if (!entity.TryGetValue($"Json{index:D2}", out var chunk) || chunk is not string text)
            {
                throw new JsonException("The Azure Table entity is missing a JSON chunk.");
            }

            json.Append(text);
        }

        return JsonSerializer.Deserialize<T>(json.ToString(), SeedDataLoader.JsonOptions)
            ?? throw new JsonException("The Azure Table entity contains a null JSON value.");
    }
}
