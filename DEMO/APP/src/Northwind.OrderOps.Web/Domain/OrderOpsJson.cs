using System.Text.Json;
using System.Text.Json.Serialization;

namespace Northwind.OrderOps.Web.Domain;

public static class OrderOpsJson
{
    /// <summary>camelCase, case-insensitive, nulls omitted: the format of the seed files, the REST API and the local order files.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    public static JsonSerializerOptions Indented { get; } = new(Options) { WriteIndented = true };

    /// <summary>
    /// Reads the records of a seed file. The file is normally a top-level array, but a wrapper object with a
    /// <c>products</c>, <c>catalog</c>, <c>orders</c> or <c>items</c> array is accepted as well.
    /// </summary>
    public static IReadOnlyList<T> ReadSeedArray<T>(Stream json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in new[] { "products", "catalog", "orders", "items" })
            {
                if (root.TryGetProperty(name, out var inner) && inner.ValueKind == JsonValueKind.Array)
                {
                    root = inner;
                    break;
                }
            }
        }

        if (root.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("The seed file must contain an array of records.");
        }

        var result = new List<T>(root.GetArrayLength());
        foreach (var element in root.EnumerateArray())
        {
            var record = element.Deserialize<T>(Options);
            if (record is not null)
            {
                result.Add(record);
            }
        }

        return result;
    }
}
