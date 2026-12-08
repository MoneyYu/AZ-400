namespace Northwind.OrderOps.IntegrationTests.Api;

/// <summary>The <c>BulkDiscountCalculator</c> flag must change what an order costs, live and without a restart.</summary>
public class BulkDiscountTests
{
    private const string BigOrder = """{ "customer": "Newco Valves", "sku": "VLV-400", "quantity": 120 }""";

    private static readonly TestFlags BulkOn = new(Bulk: true);

    private static async Task<JsonElement> QuoteAsync(HttpClient client, int quantity)
    {
        using var response = await client.PostAsync("/api/orders/quote", Http.JsonBody($$"""{ "lines": [ { "sku": "VLV-400", "quantity": {{quantity}} } ] }"""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.JsonAsync();
    }

    private static (decimal Subtotal, decimal Discount, decimal Tax, decimal Total) Totals(JsonElement priced) =>
        (priced.GetProperty("subtotal").GetDecimal(), priced.GetProperty("discount").GetDecimal(), priced.GetProperty("tax").GetDecimal(), priced.GetProperty("total").GetDecimal());

    [Fact]
    public async Task With_the_flag_off_a_big_order_is_priced_at_list()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        var quote = await QuoteAsync(client, 120);

        Assert.False(quote.GetProperty("bulkDiscountEnabled").GetBoolean());
        Assert.False(quote.GetProperty("bulkDiscountApplied").GetBoolean());
        Assert.Equal((1200.00m, 0.00m, 99.00m, 1299.00m), Totals(quote));
    }

    [Fact]
    public async Task With_the_flag_on_the_same_order_gets_the_top_tier_and_costs_less()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = BulkOn });
        using var client = factory.CreateAppClient();

        var quote = await QuoteAsync(client, 120);
        var line = quote.GetProperty("lines")[0];

        Assert.True(quote.GetProperty("bulkDiscountEnabled").GetBoolean());
        Assert.True(quote.GetProperty("bulkDiscountApplied").GetBoolean());
        Assert.Equal((1200.00m, 180.00m, 84.15m, 1104.15m), Totals(quote));
        Assert.Equal((15m, 180.00m, 1020.00m), (line.GetProperty("discountPercent").GetDecimal(), line.GetProperty("discountAmount").GetDecimal(), line.GetProperty("netAmount").GetDecimal()));
    }

    [Theory]
    [InlineData(9, 0, 0.00)]
    [InlineData(10, 3, 3.00)]
    [InlineData(24, 3, 7.20)]
    [InlineData(25, 6, 15.00)]
    [InlineData(49, 6, 29.40)]
    [InlineData(50, 10, 50.00)]
    [InlineData(100, 15, 150.00)]
    public async Task The_discount_follows_the_volume_tiers(int quantity, int percent, double discount)
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = BulkOn });
        using var client = factory.CreateAppClient();

        var quote = await QuoteAsync(client, quantity);

        Assert.Equal((decimal)percent, quote.GetProperty("lines")[0].GetProperty("discountPercent").GetDecimal());
        Assert.Equal((decimal)discount, quote.GetProperty("discount").GetDecimal());
        Assert.Equal(percent > 0, quote.GetProperty("bulkDiscountApplied").GetBoolean());
    }

    [Fact]
    public async Task The_cap_from_the_settings_limits_the_discount()
    {
        var settings = new Dictionary<string, string?> { ["OrderOps:MaxBulkDiscountPercent"] = "12" };
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = BulkOn, Settings = settings });
        using var client = factory.CreateAppClient();

        var quote = await QuoteAsync(client, 120);

        Assert.Equal((1200.00m, 144.00m, 87.12m, 1143.12m), Totals(quote));
        Assert.Equal(12m, quote.GetProperty("lines")[0].GetProperty("discountPercent").GetDecimal());
    }

    [Fact]
    public async Task Switching_the_flag_changes_the_next_quote_without_a_restart()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();
        var configuration = (IConfigurationRoot)factory.Service<IConfiguration>();

        var off = Totals(await QuoteAsync(client, 120));
        configuration["feature_management:feature_flags:0:enabled"] = "true";
        configuration.Reload();
        var on = Totals(await QuoteAsync(client, 120));
        configuration["feature_management:feature_flags:0:enabled"] = "false";
        configuration.Reload();
        var offAgain = Totals(await QuoteAsync(client, 120));

        Assert.Equal(1299.00m, off.Total);
        Assert.Equal(1104.15m, on.Total);
        Assert.Equal(off, offAgain);
    }

    [Fact]
    public async Task A_posted_order_stores_the_discount_and_the_pricing_version_and_is_counted()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = BulkOn });
        using var client = factory.CreateAppClient("beta");
        using var created = factory.Collect<long>("orderops.orders.created");
        using var discount = factory.Collect<double>("orderops.orders.discount");

        using var response = await client.PostAsync("/api/orders", Http.JsonBody(BigOrder));
        var order = await response.JsonAsync();
        var line = order.GetProperty("lineItems")[0];

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(order.GetProperty("bulkDiscountApplied").GetBoolean());
        Assert.Equal((1200.00m, 180.00m, 84.15m, 1104.15m), Totals(order));
        Assert.Equal((15m, 180.00m), (line.GetProperty("discountPercent").GetDecimal(), line.GetProperty("discountAmount").GetDecimal()));
        Assert.Equal(Northwind.Pricing.PricingInfo.Version, order.GetProperty("pricingVersion").GetString());

        var counted = Assert.Single(created.GetMeasurementSnapshot());
        Assert.Equal(1, counted.Value);
        Assert.Equal(("beta", true), ((string)counted.Tags["persona"]!, (bool)counted.Tags["bulk_discount"]!));
        Assert.Equal(180.00, Assert.Single(discount.GetMeasurementSnapshot()).Value);
    }

    [Fact]
    public async Task The_flag_makes_the_stored_total_of_the_same_order_lower_by_the_discount()
    {
        await using var off = new OrderOpsFactory();
        await using var on = new OrderOpsFactory(new FactoryOptions { Flags = BulkOn });
        using var withoutFlag = off.CreateAppClient();
        using var withFlag = on.CreateAppClient();

        var listPrice = Totals(await (await withoutFlag.PostAsync("/api/orders", Http.JsonBody(BigOrder))).JsonAsync());
        var discounted = Totals(await (await withFlag.PostAsync("/api/orders", Http.JsonBody(BigOrder))).JsonAsync());

        Assert.Equal(1299.00m, listPrice.Total);
        Assert.Equal(1104.15m, discounted.Total);
        Assert.Equal(194.85m, listPrice.Total - discounted.Total);
    }

    [Fact]
    public async Task A_small_order_gets_no_discount_even_with_the_flag_on()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = BulkOn });
        using var client = factory.CreateAppClient();

        using var response = await client.PostAsync("/api/orders", Http.JsonBody("""{ "customer": "Newco", "sku": "VLV-400", "quantity": 5 }"""));
        var order = await response.JsonAsync();

        Assert.False(order.GetProperty("bulkDiscountApplied").GetBoolean());
        Assert.Equal((50.00m, 0.00m, 4.13m, 54.13m), Totals(order));
    }
}
