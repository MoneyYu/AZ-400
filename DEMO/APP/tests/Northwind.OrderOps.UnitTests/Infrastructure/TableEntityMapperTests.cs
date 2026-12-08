using Azure.Data.Tables;
using Northwind.OrderOps.UnitTests.Support;
using Northwind.OrderOps.Web.Infrastructure.AzureStorage;

namespace Northwind.OrderOps.UnitTests.Infrastructure;

public class TableEntityMapperTests
{
    private static Order FullOrder() => new(
        "ORD-NW-2026-0112",
        new DateOnly(2026, 3, 2),
        "Brazos Packaging Systems",
        OrderStatuses.Pending,
        Sample.Contact,
        Sample.Address,
        [new OrderLine("VLV-400", 120, 10.00m, 1200.00m, 15m, 180.00m)],
        Subtotal: 1200.00m,
        Discount: 180.00m,
        Tax: 84.15m,
        Total: 1104.15m,
        AttachmentFile: "INV-NW-2026-0101.pdf",
        CreatedUtc: new DateTimeOffset(2026, 3, 2, 10, 30, 0, TimeSpan.Zero),
        CreatedBy: "alice",
        BulkDiscountApplied: true,
        PricingVersion: "1.0.0",
        Notes: "Rush order");

    [Fact]
    public void An_order_survives_a_round_trip_through_a_table_entity()
    {
        var order = FullOrder();

        var restored = TableEntityMapper.ToOrder(TableEntityMapper.ToEntity(order));

        Assert.Equivalent(order, restored, strict: true);
    }

    [Fact]
    public void The_entity_follows_the_layout_the_seed_script_writes()
    {
        var entity = TableEntityMapper.ToEntity(FullOrder() with { AttachmentFile = null, CreatedBy = null, PricingVersion = " ", Notes = null, CreatedUtc = null });

        Assert.Equal(("orders", "ORD-NW-2026-0112"), (entity.PartitionKey, entity.RowKey));
        Assert.Equal("2026-03-02", entity["orderDate"]);
        Assert.Equal(1104.15d, entity["total"]);
        Assert.Equal(true, entity["bulkDiscountApplied"]);
        Assert.Contains("\"name\":\"Dana Reyes\"", (string)entity["contact"], StringComparison.Ordinal);
        Assert.StartsWith("[{\"sku\":\"VLV-400\"", (string)entity["lineItems"], StringComparison.Ordinal);
        Assert.All(new[] { "attachmentFile", "createdBy", "pricingVersion", "notes", "createdUtc" }, column => Assert.False(entity.ContainsKey(column), column));
    }

    [Theory]
    [InlineData(-660)]
    [InlineData(-480)]
    [InlineData(0)]
    [InlineData(330)]
    [InlineData(480)]
    [InlineData(570)]
    [InlineData(720)]
    public void A_date_that_powershell_turned_into_local_midnight_is_still_the_same_calendar_day(int offsetMinutes)
    {
        var localMidnight = new DateTimeOffset(2025, 9, 9, 0, 0, 0, TimeSpan.FromMinutes(offsetMinutes));

        var asOffset = new TableEntity("orders", "A") { ["orderDate"] = localMidnight.ToUniversalTime() };
        var asDateTime = new TableEntity("orders", "A") { ["orderDate"] = localMidnight.UtcDateTime };
        var asText = new TableEntity("orders", "A") { ["orderDate"] = localMidnight.UtcDateTime.ToString("o", System.Globalization.CultureInfo.InvariantCulture) };

        var expected = new DateOnly(2025, 9, 9);
        Assert.Equal(expected, TableEntityMapper.ToOrder(asOffset).OrderDate);
        Assert.Equal(expected, TableEntityMapper.ToOrder(asDateTime).OrderDate);
        Assert.Equal(expected, TableEntityMapper.ToOrder(asText).OrderDate);
    }

    [Fact]
    public void A_plain_date_string_is_taken_as_written()
    {
        var entity = new TableEntity("orders", "A") { ["orderDate"] = "2026-03-02" };

        Assert.Equal(new DateOnly(2026, 3, 2), TableEntityMapper.ToOrder(entity).OrderDate);
    }

    [Fact]
    public void A_seed_script_row_is_read_with_its_nested_json_columns()
    {
        var entity = new TableEntity("orders", "ORD-NW-2025-0102")
        {
            ["id"] = "ORD-NW-2025-0102",
            ["orderDate"] = new DateTimeOffset(2025, 9, 8, 16, 0, 0, TimeSpan.Zero),
            ["customerName"] = "Cobalt Ridge Waterworks",
            ["status"] = "Delivered",
            ["contact"] = """{"name":"Mia Chen","email":"mia.chen@cobalt.example","phone":"214-555-0111"}""",
            ["shippingAddress"] = """{"line1":"9 Pump Ln","city":"Dallas","state":"TX","postalCode":"75201","country":"US"}""",
            ["lineItems"] = """{"sku":"VLV-400","quantity":10,"unitPrice":10.0,"lineTotal":100.0}""",
            ["subtotal"] = 100.0d,
            ["discount"] = 0d,
            ["tax"] = 8.25d,
            ["total"] = 108.25d,
            ["attachmentFile"] = "INV-NW-2026-0101.pdf",
        };

        var order = TableEntityMapper.ToOrder(entity);

        Assert.Equal(new DateOnly(2025, 9, 9), order.OrderDate);
        Assert.Equal("Mia Chen", order.Contact.Name);
        Assert.Equal("US-TX", order.ShippingAddress.TaxRegion);
        var line = Assert.Single(order.LineItems);
        Assert.Equal(("VLV-400", 10, 100.00m), (line.Sku, line.Quantity, line.LineTotal));
        Assert.Equal(108.25m, order.Total);
        Assert.False(order.CreatedByThisApp);
    }

    [Fact]
    public void Column_names_ignore_case_and_numbers_may_arrive_in_any_numeric_type()
    {
        var entity = new TableEntity("orders", "ORD-NW-2025-0103")
        {
            ["CUSTOMERNAME"] = "Harbor Flint Controls",
            ["Subtotal"] = 200L,
            ["discount"] = 5,
            ["TAX"] = "16.50",
            ["total"] = 211.5d,
            ["lineItems"] = """[{"sku":"SNS-110","quantity":8,"unitPrice":25,"lineTotal":200}]""",
        };

        var order = TableEntityMapper.ToOrder(entity);

        Assert.Equal("Harbor Flint Controls", order.CustomerName);
        Assert.Equal((200m, 5m, 16.50m, 211.5m), (order.Subtotal, order.Discount, order.Tax, order.Total));
        Assert.Equal(200m, Assert.Single(order.LineItems).LineTotal);
    }

    [Fact]
    public void Missing_columns_fall_back_to_the_keys_and_the_table_timestamp()
    {
        var entity = new TableEntity("orders", "ORD-NW-2026-0200") { Timestamp = new DateTimeOffset(2026, 1, 15, 23, 0, 0, TimeSpan.Zero) };

        var order = TableEntityMapper.ToOrder(entity);

        Assert.Equal("ORD-NW-2026-0200", order.Id);
        Assert.Equal(new DateOnly(2026, 1, 15), order.OrderDate);
        Assert.Equal(OrderStatuses.Pending, order.Status);
        Assert.Empty(order.LineItems);
        Assert.Equal(0m, order.Total);
    }

    [Fact]
    public void Damaged_json_columns_do_not_break_the_list()
    {
        var entity = new TableEntity("orders", "ORD-NW-2026-0201")
        {
            ["contact"] = "{not json",
            ["shippingAddress"] = "[]",
            ["lineItems"] = "oops",
        };

        var order = TableEntityMapper.ToOrder(entity);

        Assert.Equal(string.Empty, order.Contact.Name);
        Assert.Empty(order.LineItems);
    }

    [Fact]
    public void A_catalog_row_from_the_seed_script_is_read_with_typed_columns()
    {
        var entity = new TableEntity("catalog", "VLV-400")
        {
            ["id"] = "vlv-400",
            ["sku"] = "VLV-400",
            ["name"] = "Ball valve 2 in",
            ["category"] = "Valves",
            ["description"] = "Stainless steel ball valve",
            ["unitPrice"] = 84.5d,
            ["stockOnHand"] = 240,
            ["reorderPoint"] = 60L,
            ["leadTimeDays"] = 5,
            ["imageFile"] = "valve-400.png",
        };

        var item = TableEntityMapper.ToCatalogItem(entity);

        Assert.Equal(("vlv-400", "VLV-400", "Ball valve 2 in", "Valves"), (item.Id, item.Sku, item.Name, item.Category));
        Assert.Equal((84.5m, 240, 60, 5, "valve-400.png"), (item.UnitPrice, item.StockOnHand, item.ReorderPoint, item.LeadTimeDays, item.ImageFile));
    }

    [Fact]
    public void A_catalog_row_with_only_keys_is_still_usable()
    {
        var item = TableEntityMapper.ToCatalogItem(new TableEntity("catalog", "ZZZ-1"));

        Assert.Equal(("ZZZ-1", "ZZZ-1", "ZZZ-1", "Uncategorized"), (item.Id, item.Sku, item.Name, item.Category));
        Assert.Equal(0m, item.UnitPrice);
        Assert.Null(item.ImageFile);
    }
}
