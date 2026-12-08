using Microsoft.Extensions.Logging.Abstractions;
using Northwind.OrderOps.Web.Infrastructure.Local;

namespace Northwind.OrderOps.UnitTests.Support;

/// <summary>A sample-data folder and an App_Data folder in a scratch directory, wired the way the app wires them.</summary>
internal sealed class LocalSetup : IDisposable
{
    public const string CatalogJson = """
        [
          { "id": "vlv-400", "sku": "VLV-400", "name": "Ball valve 2 in", "category": "Valves", "description": "", "unitPrice": 10.0, "stockOnHand": 5, "reorderPoint": 2, "leadTimeDays": 3 },
          { "id": "sns-110", "sku": "SNS-110", "name": "Pressure sensor", "category": "Sensors", "description": "", "unitPrice": 25.0, "stockOnHand": 5, "reorderPoint": 2, "leadTimeDays": 3 },
          { "id": "vlv-615", "sku": "VLV-615", "name": "Angle valve 1 in", "category": "Valves", "description": "", "unitPrice": 12.0, "stockOnHand": 5, "reorderPoint": 2, "leadTimeDays": 3 }
        ]
        """;

    public const string OrdersJson = """
        [
          {
            "id": "ORD-NW-2025-0101", "orderDate": "2025-09-09", "customerName": "Cobalt Ridge Waterworks", "status": "Delivered",
            "contact": { "name": "Mia Chen", "email": "mia.chen@cobalt.example" },
            "shippingAddress": { "line1": "9 Pump Ln", "city": "Dallas", "state": "TX", "postalCode": "75201", "country": "US" },
            "lineItems": [ { "sku": "VLV-400", "quantity": 10, "unitPrice": 10.0, "lineTotal": 100.0 } ],
            "subtotal": 100.0, "discount": 0, "tax": 8.25, "total": 108.25, "attachmentFile": null
          },
          {
            "id": "ORD-NW-2025-0102", "orderDate": "2025-10-01", "customerName": "Harbor Flint Controls", "status": "Shipped",
            "contact": { "name": "Sam Ortiz", "email": "sam.ortiz@harbor.example" },
            "shippingAddress": { "line1": "4 Dock Rd", "city": "Houston", "state": "TX", "postalCode": "77002", "country": "US" },
            "lineItems": [ { "sku": "SNS-110", "quantity": 2, "unitPrice": 25.0, "lineTotal": 50.0 } ],
            "subtotal": 50.0, "discount": 0, "tax": 4.13, "total": 54.13, "attachmentFile": null
          }
        ]
        """;

    private readonly Scratch _scratch = new();

    public LocalSetup(bool catalog = true, bool orders = true)
    {
        if (catalog)
        {
            _scratch.Write("sample-data/seed-catalog.json", CatalogJson);
        }

        if (orders)
        {
            _scratch.Write("sample-data/seed-orders.json", OrdersJson);
        }

        var options = new StaticOptionsMonitor<OrderOpsOptions>(new OrderOpsOptions
        {
            SampleDataPath = SampleDataFolder,
            DataPath = DataFolder,
        });
        var environment = new FakeHostEnvironment(_scratch.Path);

        Locator = new SampleDataLocator(options, environment);
        Paths = new LocalDataPaths(options, environment, NullLogger<LocalDataPaths>.Instance);
    }

    public string SampleDataFolder => _scratch.Combine("sample-data");

    public string DataFolder => _scratch.Combine("App_Data");

    public SampleDataLocator Locator { get; }

    public LocalDataPaths Paths { get; }

    public Scratch Files => _scratch;

    public LocalAttachmentStore AttachmentStore() => new(Locator, Paths);

    public void Dispose() => _scratch.Dispose();
}
