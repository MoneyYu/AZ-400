namespace Northwind.OrderOps.IntegrationTests.Support;

/// <summary>
/// Small, round-numbered sample data so a test can say exactly what a total must be. The real sample data is tested
/// separately, in <c>RealSampleDataTests</c>.
/// </summary>
internal static class Fixtures
{
    public const string CatalogJson = """
        [
          { "id": "CAT-001", "sku": "VLV-400", "name": "Ball valve 2 in", "category": "Valves", "description": "Fixture part with a round price.", "unitPrice": 10.00, "stockOnHand": 500, "reorderPoint": 50, "leadTimeDays": 3, "imageFile": "catalog-placeholder.svg" },
          { "id": "CAT-002", "sku": "VLV-615", "name": "Angle valve 1 in", "category": "Valves", "description": "Fixture part that is low on stock.", "unitPrice": 12.50, "stockOnHand": 20, "reorderPoint": 20, "leadTimeDays": 5, "imageFile": "catalog-placeholder.svg" },
          { "id": "CAT-003", "sku": "SNS-110", "name": "Pressure sensor", "category": "Sensors", "description": "Fixture sensor.", "unitPrice": 25.00, "stockOnHand": 300, "reorderPoint": 40, "leadTimeDays": 4, "imageFile": "catalog-placeholder.svg" },
          { "id": "CAT-004", "sku": "PMP-330", "name": "Centrifugal pump", "category": "Pumps", "description": "Fixture pump.", "unitPrice": 480.00, "stockOnHand": 12, "reorderPoint": 5, "leadTimeDays": 14, "imageFile": "catalog-placeholder.svg" },
          { "id": "CAT-005", "sku": "CTL-560", "name": "Safety controller", "category": "Controllers", "description": "Fixture part that is out of stock.", "unitPrice": 120.00, "stockOnHand": 0, "reorderPoint": 10, "leadTimeDays": 30, "imageFile": "catalog-placeholder.svg" },
          { "id": "CAT-006", "sku": "BRG-204", "name": "Roller bearing", "category": "Bearings", "description": "Fixture bearing.", "unitPrice": 4.50, "stockOnHand": 1000, "reorderPoint": 100, "leadTimeDays": 2, "imageFile": "catalog-placeholder.svg" }
        ]
        """;

    public const string OrdersJson = """
        [
          {
            "id": "ORD-NW-2025-0101", "orderDate": "2025-09-09", "customerName": "Brazos Packaging Systems", "status": "Delivered",
            "contact": { "name": "Tessa Nguyen", "email": "tessa.nguyen@brazos.example", "phone": "+1-254-555-0104" },
            "shippingAddress": { "line1": "1640 Corrugator Way", "city": "Waco", "state": "TX", "postalCode": "76705", "country": "US" },
            "lineItems": [ { "sku": "VLV-400", "quantity": 10, "unitPrice": 10.00, "lineTotal": 100.00 } ],
            "subtotal": 100.00, "discount": 0.00, "tax": 8.25, "total": 108.25, "attachmentFile": "INV-FIXTURE-0101.pdf"
          },
          {
            "id": "ORD-NW-2026-0102", "orderDate": "2026-02-10", "customerName": "Cobalt Ridge Waterworks", "status": "Shipped",
            "contact": { "name": "Marco Alvarez", "email": "marco.alvarez@cobalt.example" },
            "shippingAddress": { "line1": "790 Clarifier Bend", "city": "Round Rock", "state": "TX", "postalCode": "78665", "country": "US" },
            "lineItems": [ { "sku": "SNS-110", "quantity": 4, "unitPrice": 25.00, "lineTotal": 100.00 } ],
            "subtotal": 100.00, "discount": 0.00, "tax": 8.25, "total": 108.25, "attachmentFile": null
          },
          {
            "id": "ORD-NW-2026-0103", "orderDate": "2026-02-28", "customerName": "Brazos Packaging Systems", "status": "Pending",
            "contact": { "name": "Tessa Nguyen", "email": "tessa.nguyen@brazos.example", "phone": "+1-254-555-0104" },
            "shippingAddress": { "line1": "1640 Corrugator Way", "city": "Waco", "state": "TX", "postalCode": "76705", "country": "US" },
            "lineItems": [ { "sku": "PMP-330", "quantity": 1, "unitPrice": 480.00, "lineTotal": 480.00 }, { "sku": "BRG-204", "quantity": 20, "unitPrice": 4.50, "lineTotal": 90.00 } ],
            "subtotal": 570.00, "discount": 0.00, "tax": 47.03, "total": 617.03, "attachmentFile": null
          },
          {
            "id": "ORD-NW-2026-0104", "orderDate": "2026-03-01", "customerName": "Trinity Foundry Automation", "status": "Cancelled",
            "contact": { "name": "Lena Park", "email": "lena.park@trinity.example" },
            "shippingAddress": { "line1": "55 Smelter Row", "city": "Fort Worth", "state": "TX", "postalCode": "76102", "country": "US" },
            "lineItems": [ { "sku": "CTL-560", "quantity": 2, "unitPrice": 120.00, "lineTotal": 240.00 } ],
            "subtotal": 240.00, "discount": 0.00, "tax": 19.80, "total": 259.80, "attachmentFile": null
          }
        ]
        """;

    /// <summary>The orders above that are not cancelled: 108.25 + 108.25 + 617.03.</summary>
    public const decimal FixtureRevenue = 833.53m;

    public const string SampleAttachmentName = "INV-FIXTURE-0101.pdf";

    public static byte[] Pdf(string text = "fixture") =>
        System.Text.Encoding.ASCII.GetBytes($"%PDF-1.4\n% {text}\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    public static byte[] Png() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01];

    public static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00];
}
