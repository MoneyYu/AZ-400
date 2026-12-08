namespace Northwind.OrderOps.UnitTests.Support;

/// <summary>Small, hand-computable data. Prices are round so the expected totals can be checked on paper.</summary>
internal static class Sample
{
    public static CatalogItem Item(string sku, decimal price, int stock = 100, string category = "Valves", string? name = null, string description = "") =>
        new(sku.ToLowerInvariant(), sku, name ?? $"{sku} part", category, description, price, stock, ReorderPoint: 10, LeadTimeDays: 5, ImageFile: null);

    public static IReadOnlyList<CatalogItem> Catalog() =>
    [
        Item("VLV-400", 10.00m, 500, "Valves", "Ball valve 2 in", "Stainless steel ball valve"),
        Item("SNS-110", 25.00m, 300, "Sensors", "Pressure sensor", "4-20 mA pressure transmitter"),
        Item("BRG-204", 4.50m, 8, "Bearings", "Deep groove bearing", "Sealed bearing 20 mm"),
        Item("CTL-560", 120.00m, 0, "Controllers", "Motor controller", "Programmable drive controller"),
    ];

    public static ContactInfo Contact { get; } = new("Dana Reyes", "dana.reyes@brazos.example", "512-555-0142");

    public static ShippingAddress Address { get; } = new("100 River Rd", "Waco", "TX", "76701", "US");

    public static OrderRequest Request(params (string Sku, int Quantity)[] lines) => Request(Address, lines);

    public static OrderRequest Request(ShippingAddress address, params (string Sku, int Quantity)[] lines) =>
        new("Brazos Packaging Systems", Contact, address, lines.Select(line => new OrderLineRequest(line.Sku, line.Quantity)).ToList());

    public static Order ExistingOrder(string id, string date, string customer = "Brazos Packaging Systems", string status = OrderStatuses.Shipped, params OrderLine[] lines)
    {
        var items = lines.Length > 0 ? lines : [new OrderLine("VLV-400", 10, 10.00m, 100.00m)];
        var subtotal = items.Sum(line => line.LineTotal);
        return new Order(id, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), customer, status, Contact, Address, items, subtotal, 0m, 0m, subtotal, null);
    }

    public static byte[] Pdf(int extraBytes = 0) => [.. "%PDF-1.4\n%test\n"u8, .. new byte[extraBytes]];

    public static byte[] Png() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];

    public static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];
}
