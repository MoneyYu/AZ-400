using System.Globalization;
using System.Net.Sockets;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using static Northwind.OrderOps.IntegrationTests.Support.SampleFiles;

namespace Northwind.OrderOps.IntegrationTests.Storage;

/// <summary>Skips the test unless Azurite, the Azure Storage emulator, listens on its default Blob and Table ports.</summary>
public sealed class AzuriteFactAttribute : FactAttribute
{
    public AzuriteFactAttribute()
    {
        if (!Azurite.IsRunning)
        {
            Skip = "Azurite is not listening on 127.0.0.1:10000 (Blob) and :10002 (Table). Start it with 'azurite --silent --skipApiVersionCheck' to run this test.";
        }
    }
}

internal static class Azurite
{
    public const string ConnectionString = "UseDevelopmentStorage=true";

    public static bool IsRunning { get; } = Listens(10000) && Listens(10002);

    private static bool Listens(int port)
    {
        using var client = new TcpClient();
        try
        {
            return client.ConnectAsync(IPAddress.Loopback, port).Wait(TimeSpan.FromMilliseconds(500));
        }
        catch (AggregateException)
        {
            return false;
        }
    }
}

/// <summary>
/// A private Blob container and two private Tables in Azurite, filled the way <c>01-seed-data-plane.ps1</c> fills Azure
/// (partitions <c>catalog</c> and <c>orders</c>, nested values as JSON text, the sample files as flat blobs), and apps started on them.
/// </summary>
internal sealed class AzuriteApp : IAsyncDisposable
{
    private readonly BlobServiceClient _blobs = new(Azurite.ConnectionString);

    private AzuriteApp()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        Container = $"nwit-{suffix}";
        OrdersTable = $"nwit{suffix}orders";
        ProductsTable = $"nwit{suffix}products";

        var tables = new TableServiceClient(Azurite.ConnectionString);
        Attachments = _blobs.GetBlobContainerClient(Container);
        Orders = tables.GetTableClient(OrdersTable);
        Products = tables.GetTableClient(ProductsTable);
    }

    public string Container { get; }

    public string OrdersTable { get; }

    public string ProductsTable { get; }

    public BlobContainerClient Attachments { get; }

    public TableClient Orders { get; }

    public TableClient Products { get; }

    /// <summary>The shared Data Protection key ring; its container name is fixed by the app.</summary>
    public BlobClient KeyRing => _blobs.GetBlobContainerClient("dataprotection").GetBlobClient("keys.xml");

    public static async Task<AzuriteApp> StartAsync()
    {
        var azure = new AzuriteApp();
        await azure.SeedAsync();
        return azure;
    }

    /// <summary>An app on this storage. Start several to get the instances of one App Service plan (or the two slots of a swap).</summary>
    public OrderOpsFactory StartApp() =>
        new(new FactoryOptions { CatalogJson = null, OrdersJson = null, Settings = Settings(Azurite.ConnectionString, Container, OrdersTable, ProductsTable) });

    public static Dictionary<string, string?> Settings(string connectionString, string container, string ordersTable, string productsTable) => new()
    {
        ["OrderOps:Storage:ConnectionString"] = connectionString,
        ["OrderOps:BlobContainer"] = container,
        ["OrderOps:OrdersTable"] = ordersTable,
        ["OrderOps:ProductsTable"] = productsTable,
    };

    public async ValueTask DisposeAsync()
    {
        await Attachments.DeleteIfExistsAsync();
        await Orders.DeleteAsync();
        await Products.DeleteAsync();
    }

    private async Task SeedAsync()
    {
        await Attachments.CreateIfNotExistsAsync();
        await Orders.CreateIfNotExistsAsync();
        await Products.CreateIfNotExistsAsync();

        foreach (var part in Seed("seed-catalog.json"))
        {
            await Products.UpsertEntityAsync(ToEntity("catalog", Text(part, "sku"), part));
        }

        foreach (var order in Seed("seed-orders.json"))
        {
            await Orders.UpsertEntityAsync(ToEntity("orders", Text(order, "id"), order));
        }

        foreach (var name in AttachmentFiles())
        {
            var contentType = name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "image/png";
            await Attachments.GetBlobClient(name).UploadAsync(
                Path.Combine(RepoPaths.SampleData, "attachments", name),
                new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } });
        }
    }

    // PowerShell turns an ISO date into a DateTime column; the app has to read that as the same calendar day.
    private static TableEntity ToEntity(string partition, string rowKey, JsonElement item)
    {
        var entity = new TableEntity(partition, rowKey);

        foreach (var property in item.EnumerateObject())
        {
            switch (property.Value.ValueKind)
            {
                case JsonValueKind.String when property.Name == "orderDate":
                    entity[property.Name] = DateTime.SpecifyKind(DateTime.ParseExact(property.Value.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTimeKind.Utc);
                    break;
                case JsonValueKind.String:
                    entity[property.Name] = property.Value.GetString();
                    break;
                case JsonValueKind.Number when property.Value.TryGetInt32(out var whole):
                    entity[property.Name] = whole;
                    break;
                case JsonValueKind.Number:
                    entity[property.Name] = property.Value.GetDouble();
                    break;
                case JsonValueKind.True or JsonValueKind.False:
                    entity[property.Name] = property.Value.GetBoolean();
                    break;
                case JsonValueKind.Object or JsonValueKind.Array:
                    entity[property.Name] = JsonSerializer.Serialize(property.Value);
                    break;
            }
        }

        return entity;
    }
}
