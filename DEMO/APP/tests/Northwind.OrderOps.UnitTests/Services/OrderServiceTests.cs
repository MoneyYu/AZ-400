using Northwind.OrderOps.UnitTests.Support;

namespace Northwind.OrderOps.UnitTests.Services;

public class OrderServiceTests
{
    private static async Task<Order> PlaceAsync(TestApp app, OrderRequest request, string persona = "alice")
    {
        using var scope = app.As(persona);
        var result = await scope.Orders.PlaceAsync(request);
        Assert.True(result.Succeeded, string.Join("; ", result.Messages));
        return result.Value!;
    }

    [Fact]
    public async Task The_bulk_discount_flag_changes_the_total_of_the_same_basket()
    {
        var basket = Sample.Request(("VLV-400", 120));

        using var off = TestApp.Create(new TestFlags(Bulk: false));
        var without = await PlaceAsync(off, basket);

        using var on = TestApp.Create(new TestFlags(Bulk: true));
        var with = await PlaceAsync(on, basket);

        Assert.Equal((1200.00m, 0m, 99.00m, 1299.00m), (without.Subtotal, without.Discount, without.Tax, without.Total));
        Assert.False(without.BulkDiscountApplied);

        Assert.Equal((1200.00m, 180.00m, 84.15m, 1104.15m), (with.Subtotal, with.Discount, with.Tax, with.Total));
        Assert.True(with.BulkDiscountApplied);

        var line = Assert.Single(with.LineItems);
        Assert.Equal((120, 1200.00m, 15m, 180.00m), (line.Quantity, line.LineTotal, line.DiscountPercent, line.DiscountAmount));
        Assert.Equal(1299.00m - 1104.15m, without.Total - with.Total);
    }

    [Fact]
    public async Task With_the_flag_on_an_order_below_the_first_tier_is_not_marked_as_discounted()
    {
        using var app = TestApp.Create(new TestFlags(Bulk: true));
        using var created = app.Collect<long>("orderops.orders.created");
        using var scope = app.As("alice");

        var quote = await scope.Orders.QuoteAsync([new OrderLineRequest("VLV-400", 9)], "US-TX");
        var order = await PlaceAsync(app, Sample.Request(("VLV-400", 9)));

        Assert.True(quote.Value!.BulkDiscountEnabled);
        Assert.Equal(0m, quote.Value.Pricing.Discount);
        Assert.False(order.BulkDiscountApplied);
        Assert.Equal(0m, order.Discount);
        Assert.Equal(false, Assert.Single(created.GetMeasurementSnapshot()).Tags["bulk_discount"]);
    }

    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 3)]
    [InlineData(24, 3)]
    [InlineData(25, 6)]
    [InlineData(49, 6)]
    [InlineData(50, 10)]
    [InlineData(99, 10)]
    [InlineData(100, 15)]
    [InlineData(5000, 15)]
    public async Task Volume_tiers_apply_from_their_threshold(int quantity, decimal expectedPercent)
    {
        using var app = TestApp.Create(new TestFlags(Bulk: true));

        var order = await PlaceAsync(app, Sample.Request(("VLV-400", quantity)));

        var line = Assert.Single(order.LineItems);
        Assert.Equal(expectedPercent, line.DiscountPercent ?? 0m);
        Assert.Equal(Math.Round(quantity * 10.00m * expectedPercent / 100m, 2, MidpointRounding.AwayFromZero), order.Discount);
    }

    [Fact]
    public async Task The_configured_maximum_caps_the_discount()
    {
        using var app = TestApp.Create(
            new TestFlags(Bulk: true),
            new Dictionary<string, string?> { ["OrderOps:MaxBulkDiscountPercent"] = "12" });

        var order = await PlaceAsync(app, Sample.Request(("VLV-400", 120)));

        Assert.Equal(144.00m, order.Discount);
        Assert.Equal(12m, Assert.Single(order.LineItems).DiscountPercent);
    }

    [Fact]
    public async Task Tax_follows_the_shipping_region_in_any_letter_case()
    {
        using var app = TestApp.Create();
        var ontario = new ShippingAddress(" 1 King St ", " Toronto ", " on ", " M5H 2N2 ", " ca ");

        var order = await PlaceAsync(app, Sample.Request(ontario, ("VLV-400", 10)));

        Assert.Equal(13.00m, order.Tax);
        Assert.Equal(113.00m, order.Total);
        Assert.Equal(new ShippingAddress("1 King St", "Toronto", "ON", "M5H 2N2", "CA"), order.ShippingAddress);
    }

    [Fact]
    public async Task A_new_order_is_pending_numbered_after_the_highest_one_and_stamped_with_who_and_when()
    {
        using var app = TestApp.Create(orders:
        [
            Sample.ExistingOrder("ORD-NW-2026-0111", "2026-02-20"),
            Sample.ExistingOrder("ORD-NW-2026-0112", "2026-02-21"),
            Sample.ExistingOrder("ORD-NW-2025-0900", "2025-12-01"),
        ]);

        var order = await PlaceAsync(app, Sample.Request(("SNS-110", 2)), persona: "bob");

        Assert.Equal("ORD-NW-2026-0113", order.Id);
        Assert.Equal(OrderStatuses.Pending, order.Status);
        Assert.Equal(new DateOnly(2026, 3, 2), order.OrderDate);
        Assert.Equal("bob", order.CreatedBy);
        Assert.Equal(app.Clock.GetUtcNow(), order.CreatedUtc);
        Assert.True(order.CreatedByThisApp);
        Assert.False(string.IsNullOrWhiteSpace(order.PricingVersion));
        Assert.Contains(order, app.Orders.Stored);
    }

    [Fact]
    public async Task Numbering_starts_again_in_a_new_year()
    {
        using var app = TestApp.Create(orders: [Sample.ExistingOrder("ORD-NW-2025-0104", "2025-12-30")]);

        var order = await PlaceAsync(app, Sample.Request(("VLV-400", 1)));

        Assert.Equal("ORD-NW-2026-0001", order.Id);
    }

    [Fact]
    public async Task An_order_number_lost_to_a_concurrent_writer_is_retried()
    {
        using var app = TestApp.Create(orders: [Sample.ExistingOrder("ORD-NW-2026-0100", "2026-02-01")]);
        app.Orders.Collisions = 2;

        var order = await PlaceAsync(app, Sample.Request(("VLV-400", 1)));

        Assert.Equal("ORD-NW-2026-0103", order.Id);
        Assert.Equal(4, app.Orders.Stored.Count);
    }

    [Fact]
    public async Task Giving_up_on_the_order_number_is_reported_not_thrown()
    {
        using var app = TestApp.Create();
        app.Orders.Collisions = 5;
        using var scope = app.As("alice");

        var result = await scope.Orders.PlaceAsync(Sample.Request(("VLV-400", 1)));

        Assert.False(result.Succeeded);
        Assert.Contains("order", result.Errors.Keys);
    }

    [Fact]
    public async Task The_same_sku_on_several_lines_is_merged_before_pricing()
    {
        using var app = TestApp.Create(new TestFlags(Bulk: true));

        var order = await PlaceAsync(app, Sample.Request(("vlv-400", 6), ("VLV-400", 4), ("SNS-110", 1)));

        Assert.Equal(2, order.LineItems.Count);
        var merged = order.LineItems.Single(line => line.Sku == "VLV-400");
        Assert.Equal((10, 3m), (merged.Quantity, merged.DiscountPercent));
    }

    [Fact]
    public async Task Every_problem_is_reported_against_its_field()
    {
        using var app = TestApp.Create();
        using var scope = app.As("alice");
        var request = new OrderRequest(
            CustomerName: " ",
            Contact: new ContactInfo("", "not-an-email", new string('9', 41)),
            ShippingAddress: new ShippingAddress("", "", "", "", "USA"),
            Lines: [new OrderLineRequest("", 1), new OrderLineRequest("NOPE-1", 1), new OrderLineRequest("VLV-400", 0), new OrderLineRequest("VLV-400", OrderService.MaxQuantity + 1)],
            Notes: new string('n', 501),
            AttachmentFile: "../secret.pdf");

        var result = await scope.Orders.PlaceAsync(request);

        Assert.False(result.Succeeded);
        Assert.Equivalent(
            new[]
            {
                "customerName", "contact.name", "contact.email", "contact.phone",
                "shippingAddress.line1", "shippingAddress.city", "shippingAddress.postalCode", "shippingAddress.country",
                "lines[0].sku", "lines[1].sku", "lines[2].quantity", "lines[3].quantity",
                "notes", "attachmentFile",
            },
            result.Errors.Keys);
        Assert.Empty(app.Orders.Stored);
    }

    [Fact]
    public async Task A_missing_basket_contact_or_address_is_an_error_not_an_exception()
    {
        using var app = TestApp.Create();
        using var scope = app.As("alice");

        var result = await scope.Orders.PlaceAsync(new OrderRequest("Brazos Packaging Systems", null, null, null));

        Assert.Equivalent(new[] { "contact", "shippingAddress", "lines" }, result.Errors.Keys);
    }

    [Fact]
    public async Task An_order_is_limited_to_fifty_lines_and_ten_thousand_units_per_sku()
    {
        using var app = TestApp.Create();
        using var scope = app.As("alice");

        var tooManyLines = Enumerable.Range(0, OrderService.MaxLines + 1).Select(_ => ("VLV-400", 1)).ToArray();
        var lines = await scope.Orders.PlaceAsync(Sample.Request(tooManyLines));
        var combined = await scope.Orders.PlaceAsync(Sample.Request(("VLV-400", 6000), ("vlv-400", 6000)));

        Assert.Contains("lines", lines.Errors.Keys);
        Assert.Contains("lines[1].quantity", combined.Errors.Keys);
    }

    [Fact]
    public async Task An_attachment_must_exist_before_an_order_can_refer_to_it()
    {
        using var app = TestApp.Create();
        app.Attachments.AddSample("INV-1.pdf", Sample.Pdf());
        using var scope = app.As("alice");

        var missing = await scope.Orders.PlaceAsync(Sample.Request(("VLV-400", 1)) with { AttachmentFile = "INV-2.pdf" });
        var present = await scope.Orders.PlaceAsync(Sample.Request(("VLV-400", 1)) with { AttachmentFile = " INV-1.pdf " });

        Assert.Contains("attachmentFile", missing.Errors.Keys);
        Assert.Equal("INV-1.pdf", present.Value!.AttachmentFile);
    }

    [Fact]
    public async Task Optional_fields_are_trimmed_and_blank_ones_dropped()
    {
        using var app = TestApp.Create();
        var request = Sample.Request(("VLV-400", 1)) with
        {
            CustomerName = "  Brazos Packaging Systems ",
            Contact = new ContactInfo(" Dana Reyes ", " dana.reyes@brazos.example ", "  "),
            Notes = "   ",
        };

        var order = await PlaceAsync(app, request);

        Assert.Equal("Brazos Packaging Systems", order.CustomerName);
        Assert.Equal(new ContactInfo("Dana Reyes", "dana.reyes@brazos.example", null), order.Contact);
        Assert.Null(order.Notes);
        Assert.Null(order.AttachmentFile);
    }

    [Fact]
    public async Task Quoting_and_previewing_price_the_basket_without_storing_or_counting_a_feature_use()
    {
        using var app = TestApp.Create(new TestFlags(Bulk: true));
        using var evaluations = app.Collect<long>("orderops.feature.evaluations");
        using var scope = app.As("alice");

        var quote = await scope.Orders.QuoteAsync([new OrderLineRequest("VLV-400", 100)], "US-OK");
        var preview = await scope.Orders.PreviewAsync(Sample.Request(("VLV-400", 100)));

        Assert.True(quote.Succeeded && preview.Succeeded);
        Assert.True(quote.Value!.BulkDiscountEnabled);
        Assert.Equal(1000.00m, quote.Value.Pricing.Subtotal);
        Assert.Equal(150.00m, quote.Value.Pricing.Discount);
        Assert.Equal(38.25m, quote.Value.Pricing.Tax);
        Assert.Equal(0.045m, quote.Value.Pricing.TaxRate);
        Assert.Equal((70.13m, 920.13m), (preview.Value!.Pricing.Tax, preview.Value.Pricing.Total));
        Assert.Equal("Ball valve 2 in", Assert.Single(preview.Value.Lines).Item.Name);

        Assert.Empty(app.Orders.Stored);
        Assert.Empty(evaluations.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Placing_an_order_counts_one_flag_use_and_records_the_order_metrics()
    {
        using var app = TestApp.Create(new TestFlags(Bulk: true));
        using var evaluations = app.Collect<long>("orderops.feature.evaluations");
        using var created = app.Collect<long>("orderops.orders.created");
        using var value = app.Collect<double>("orderops.orders.value");
        using var discount = app.Collect<double>("orderops.orders.discount");

        var order = await PlaceAsync(app, Sample.Request(("VLV-400", 120)), persona: "beta");

        var use = Assert.Single(evaluations.GetMeasurementSnapshot());
        Assert.Equal(FeatureNames.BulkDiscountCalculator, use.Tags["feature"]);

        var count = Assert.Single(created.GetMeasurementSnapshot());
        Assert.Equal(1, count.Value);
        Assert.Equal("beta", count.Tags["persona"]);
        Assert.Equal(true, count.Tags["bulk_discount"]);
        Assert.Equal("local", count.Tags["slot"]);
        Assert.Equal((double)order.Total, Assert.Single(value.GetMeasurementSnapshot()).Value);
        Assert.Equal(180.00, Assert.Single(discount.GetMeasurementSnapshot()).Value);
    }

    [Fact]
    public async Task A_rejected_order_leaves_no_order_metric()
    {
        using var app = TestApp.Create();
        using var created = app.Collect<long>("orderops.orders.created");
        using var scope = app.As("alice");

        await scope.Orders.PlaceAsync(Sample.Request(("NOPE-1", 1)));

        Assert.Empty(created.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Order_ids_are_found_whatever_the_letter_case_even_when_the_store_is_case_sensitive()
    {
        using var app = TestApp.Create(orders:
        [
            Sample.ExistingOrder("ORD-NW-2026-0112", "2026-02-21"),
            Sample.ExistingOrder("ORD-NW-SEED-0001", "2026-02-22"),
        ]);
        using var scope = app.As("alice");

        Assert.NotNull(await scope.Orders.FindAsync("ORD-NW-2026-0112"));
        Assert.NotNull(await scope.Orders.FindAsync("ord-nw-2026-0112"));
        Assert.NotNull(await scope.Orders.FindAsync("ord-nw-seed-0001"));
        Assert.Null(await scope.Orders.FindAsync("ORD-NW-2026-0999"));
        Assert.Null(await scope.Orders.FindAsync("..\\evil"));
    }

    [Fact]
    public async Task Orders_can_be_filtered_by_status_and_customer_and_limited()
    {
        using var app = TestApp.Create(orders:
        [
            Sample.ExistingOrder("ORD-NW-2026-0101", "2026-01-10", "Brazos Packaging Systems", OrderStatuses.Shipped),
            Sample.ExistingOrder("ORD-NW-2026-0102", "2026-01-11", "Cobalt Ridge Waterworks", OrderStatuses.Pending),
            Sample.ExistingOrder("ORD-NW-2026-0103", "2026-01-12", "Brazos Packaging Systems", OrderStatuses.Pending),
        ]);
        using var scope = app.As("alice");

        Assert.Equal(["ORD-NW-2026-0103", "ORD-NW-2026-0102"], (await scope.Orders.ListAsync(status: "pending")).Select(order => order.Id));
        Assert.Equal(["ORD-NW-2026-0103", "ORD-NW-2026-0101"], (await scope.Orders.ListAsync(customer: "brazos")).Select(order => order.Id));
        Assert.Single(await scope.Orders.ListAsync(take: 1));
        Assert.Equal(3, (await scope.Orders.ListAsync(status: " ", customer: "", take: 0)).Count);

        var latest = await scope.Orders.FindLatestForCustomerAsync("COBALT RIDGE WATERWORKS");
        Assert.Equal("ORD-NW-2026-0102", latest?.Id);
        Assert.Null(await scope.Orders.FindLatestForCustomerAsync("Unknown Co"));
    }
}
