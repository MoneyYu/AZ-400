namespace Northwind.OrderOps.IntegrationTests.Api;

public class OrdersApiTests(OrderOpsFactory app) : IClassFixture<OrderOpsFactory>
{
    private const string Newco = """{ "customer": "Newco Valves", "sku": "VLV-400", "quantity": 2 }""";

    public static TheoryData<string, string[]> InvalidOrders => new()
    {
        { "{ }", ["customerName", "lines"] },
        { """{ "customer": "Newco", "lines": [ { "sku": "NOPE-1", "quantity": 1 } ] }""", ["lines[0].sku"] },
        { """{ "customer": "Newco", "lines": [ { "quantity": 1 } ] }""", ["lines[0].sku"] },
        { """{ "customer": "Newco", "lines": [ { "sku": "VLV-400", "quantity": 0 } ] }""", ["lines[0].quantity"] },
        { """{ "customer": "Newco", "lines": [ { "sku": "VLV-400", "quantity": 10001 } ] }""", ["lines[0].quantity"] },
        { """{ "customer": "Newco", "sku": "VLV-400", "quantity": 1, "contact": { "name": "A", "email": "not-an-email" } }""", ["contact.email"] },
        { """{ "customer": "Newco", "sku": "VLV-400", "quantity": 1, "shippingAddress": { "line1": "1 Main", "city": "Waco", "state": "TX", "postalCode": "76705", "country": "USA" } }""", ["shippingAddress.country"] },
        { """{ "customer": "Newco", "sku": "VLV-400", "quantity": 1, "attachmentFile": "missing.pdf" }""", ["attachmentFile"] },
        { """{ "customer": "Newco", "sku": "VLV-400", "quantity": 1, "attachmentFile": "..\\..\\appsettings.json" }""", ["attachmentFile"] },
    };

    private static string[] Ids(JsonElement list) => [.. list.EnumerateArray().Select(order => order.GetProperty("id").GetString()!)];

    [Fact]
    public async Task Orders_are_listed_newest_first_with_a_total_count()
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/orders");

        Assert.Equal(["ORD-NW-2026-0104", "ORD-NW-2026-0103", "ORD-NW-2026-0102", "ORD-NW-2025-0101"], Ids(await response.JsonAsync()));
        Assert.Equal("4", response.Headers.GetValues("X-Total-Count").Single());
    }

    [Theory]
    [InlineData("status=pending", new[] { "ORD-NW-2026-0103" })]
    [InlineData("status=Cancelled", new[] { "ORD-NW-2026-0104" })]
    [InlineData("customer=brazos", new[] { "ORD-NW-2026-0103", "ORD-NW-2025-0101" })]
    [InlineData("status=shipped&customer=cobalt", new[] { "ORD-NW-2026-0102" })]
    [InlineData("take=2", new[] { "ORD-NW-2026-0104", "ORD-NW-2026-0103" })]
    [InlineData("customer=nobody", new string[0])]
    public async Task Orders_can_be_filtered(string query, string[] expected)
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/orders?" + query);

        Assert.Equal(expected, Ids(await response.JsonAsync()));
        Assert.Equal(expected.Length.ToString(), response.Headers.GetValues("X-Total-Count").Single());
    }

    [Fact]
    public async Task An_order_has_the_documented_shape()
    {
        using var client = app.CreateAppClient();

        var order = await (await client.GetAsync("/api/orders/ORD-NW-2026-0103")).JsonAsync();

        Assert.Equal("2026-02-28", order.GetProperty("orderDate").GetString());
        Assert.Equal("Brazos Packaging Systems", order.GetProperty("customerName").GetString());
        Assert.Equal("Pending", order.GetProperty("status").GetString());
        Assert.Equal("Tessa Nguyen", order.GetProperty("contact").GetProperty("name").GetString());
        Assert.Equal("Waco, TX 76705", $"{order.GetProperty("shippingAddress").GetProperty("city").GetString()}, {order.GetProperty("shippingAddress").GetProperty("state").GetString()} {order.GetProperty("shippingAddress").GetProperty("postalCode").GetString()}");

        var lines = order.GetProperty("lineItems").EnumerateArray().ToList();
        Assert.Equal(["PMP-330", "BRG-204"], lines.Select(line => line.GetProperty("sku").GetString()));
        Assert.Equal([1, 20], lines.Select(line => line.GetProperty("quantity").GetInt32()));
        Assert.Equal([480.00m, 90.00m], lines.Select(line => line.GetProperty("lineTotal").GetDecimal()));

        Assert.Equal(
            (570.00m, 0.00m, 47.03m, 617.03m, 570.00m),
            (order.GetProperty("subtotal").GetDecimal(), order.GetProperty("discount").GetDecimal(), order.GetProperty("tax").GetDecimal(), order.GetProperty("total").GetDecimal(), order.GetProperty("taxableAmount").GetDecimal()));
        Assert.False(order.TryGetProperty("attachmentFile", out _));
    }

    [Theory]
    [InlineData("ORD-NW-2026-0103")]
    [InlineData("ord-nw-2026-0103")]
    public async Task An_order_is_found_by_its_id_in_any_case(string id)
    {
        using var client = app.CreateAppClient();

        var order = await (await client.GetAsync("/api/orders/" + id)).JsonAsync();

        Assert.Equal("ORD-NW-2026-0103", order.GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("ORD-NW-2026-9999")]
    [InlineData("not%20an%20id")]
    [InlineData("..%2F..%2Fappsettings")]
    public async Task An_unknown_or_malformed_id_is_a_problem_details_404(string id)
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/orders/" + id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_posted_order_is_created_priced_stored_and_listed()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("bob");

        using var response = await client.PostAsync("/api/orders", Http.JsonBody("""
            {
              "customerName": "Newco Valves",
              "contact": { "name": "Nina Newco", "email": "nina@newco.example", "phone": "+1-512-555-0100" },
              "shippingAddress": { "line1": "12 Plant Road", "city": "Austin", "state": "tx", "postalCode": "78701", "country": "us" },
              "lines": [ { "sku": "VLV-400", "quantity": 3 }, { "sku": "SNS-110", "quantity": 2 } ],
              "notes": "  Deliver to dock 2  "
            }
            """));
        var order = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.EndsWith("/api/orders/ORD-NW-2026-0105", response.Headers.Location!.ToString());
        Assert.Equal("ORD-NW-2026-0105", order.GetProperty("id").GetString());
        Assert.Equal("2026-03-05", order.GetProperty("orderDate").GetString());
        Assert.Equal("Pending", order.GetProperty("status").GetString());
        Assert.Equal("bob", order.GetProperty("createdBy").GetString());
        Assert.Equal(factory.Service<TimeProvider>().GetUtcNow(), order.GetProperty("createdUtc").GetDateTimeOffset());
        Assert.Equal(Northwind.Pricing.PricingInfo.Version, order.GetProperty("pricingVersion").GetString());
        Assert.Equal("Deliver to dock 2", order.GetProperty("notes").GetString());
        Assert.Equal("TX", order.GetProperty("shippingAddress").GetProperty("state").GetString());
        Assert.Equal("US", order.GetProperty("shippingAddress").GetProperty("country").GetString());
        Assert.Equal(
            (80.00m, 0.00m, 6.60m, 86.60m, false),
            (order.GetProperty("subtotal").GetDecimal(), order.GetProperty("discount").GetDecimal(), order.GetProperty("tax").GetDecimal(), order.GetProperty("total").GetDecimal(), order.GetProperty("bulkDiscountApplied").GetBoolean()));

        var stored = Path.Combine(factory.DataFolder, "orders", "ORD-NW-2026-0105.json");
        Assert.True(File.Exists(stored), stored);

        var list = await (await client.GetAsync("/api/orders")).JsonAsync();
        Assert.Equal(["ORD-NW-2026-0105", "ORD-NW-2026-0104", "ORD-NW-2026-0103", "ORD-NW-2026-0102", "ORD-NW-2025-0101"], Ids(list));
        Assert.Equal("Newco Valves", (await (await client.GetAsync("/api/orders/ord-nw-2026-0105")).JsonAsync()).GetProperty("customerName").GetString());
    }

    [Fact]
    public async Task A_short_order_takes_contact_and_address_from_the_latest_order_of_a_known_customer()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await client.PostAsync("/api/orders", Http.JsonBody("""{ "customer": "brazos packaging systems", "lines": [ { "productId": "BRG-204", "qty": 10 } ] }"""));
        var order = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("Tessa Nguyen", order.GetProperty("contact").GetProperty("name").GetString());
        Assert.Equal("1640 Corrugator Way", order.GetProperty("shippingAddress").GetProperty("line1").GetString());
        Assert.Equal((45.00m, 3.71m, 48.71m), (order.GetProperty("subtotal").GetDecimal(), order.GetProperty("tax").GetDecimal(), order.GetProperty("total").GetDecimal()));
    }

    [Fact]
    public async Task A_short_order_for_a_new_customer_gets_the_demo_contact_and_address()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await client.PostAsync("/api/orders", Http.JsonBody(Newco.Replace("VLV-400", "vlv-400")));
        var order = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("demo@northwind.example", order.GetProperty("contact").GetProperty("email").GetString());
        Assert.Equal("Austin", order.GetProperty("shippingAddress").GetProperty("city").GetString());
        Assert.Equal("VLV-400", order.GetProperty("lineItems")[0].GetProperty("sku").GetString());
        Assert.Equal((20.00m, 1.65m, 21.65m), (order.GetProperty("subtotal").GetDecimal(), order.GetProperty("tax").GetDecimal(), order.GetProperty("total").GetDecimal()));
    }

    [Fact]
    public async Task Lines_for_the_same_part_are_merged()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await client.PostAsync("/api/orders", Http.JsonBody("""{ "customer": "Newco", "lines": [ { "sku": "VLV-400", "quantity": 3 }, { "sku": "vlv-400", "quantity": 4 } ] }"""));
        var lines = (await response.JsonAsync()).GetProperty("lineItems");

        Assert.Equal(1, lines.GetArrayLength());
        Assert.Equal(7, lines[0].GetProperty("quantity").GetInt32());
        Assert.Equal(70.00m, lines[0].GetProperty("lineTotal").GetDecimal());
    }

    [Theory]
    [MemberData(nameof(InvalidOrders))]
    public async Task An_invalid_order_is_refused_with_the_fields_to_fix_and_nothing_is_stored(string body, string[] fields)
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await client.PostAsync("/api/orders", Http.JsonBody(body));
        var problem = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(fields.Order(StringComparer.Ordinal), problem.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        Assert.All(problem.GetProperty("errors").EnumerateObject(), error => Assert.NotEmpty(error.Value[0].GetString()!));
        Assert.False(Directory.Exists(Path.Combine(factory.DataFolder, "orders")) && Directory.EnumerateFiles(Path.Combine(factory.DataFolder, "orders")).Any());
    }

    [Fact]
    public async Task A_body_that_is_json_null_is_refused()
    {
        using var client = app.CreateAppClient();

        using var response = await client.PostAsync("/api/orders", Http.JsonBody("null"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.JsonAsync()).GetProperty("errors").TryGetProperty("body", out _));
    }

    [Fact]
    public async Task A_body_that_is_not_json_is_refused()
    {
        using var client = app.CreateAppClient();

        using var wrongType = await client.PostAsync("/api/orders", new StringContent("customer=Newco", System.Text.Encoding.UTF8, "text/plain"));
        using var broken = await client.PostAsync("/api/orders", Http.JsonBody("{ not json"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
    }

    [Fact]
    public async Task Order_numbers_continue_the_sequence_and_stay_unique_when_orders_arrive_together()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => client.PostAsync("/api/orders", Http.JsonBody(Newco))));
        var ids = new List<string>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            ids.Add((await response.JsonAsync()).GetProperty("id").GetString()!);
            response.Dispose();
        }

        Assert.Equal(["ORD-NW-2026-0105", "ORD-NW-2026-0106", "ORD-NW-2026-0107", "ORD-NW-2026-0108"], ids.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_new_year_starts_a_new_sequence()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Now = new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero) });
        using var client = factory.CreateAppClient();

        using var response = await client.PostAsync("/api/orders", Http.JsonBody(Newco));
        var order = await response.JsonAsync();

        Assert.Equal("ORD-NW-2027-0001", order.GetProperty("id").GetString());
        Assert.Equal("2027-01-04", order.GetProperty("orderDate").GetString());
        Assert.Equal("ORD-NW-2027-0001", Ids(await (await client.GetAsync("/api/orders?take=1")).JsonAsync()).Single());
    }

    [Fact]
    public async Task The_quote_endpoint_prices_a_basket_without_storing_anything()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await client.PostAsync("/api/orders/quote", Http.JsonBody("""{ "lines": [ { "sku": "PMP-330", "quantity": 2 }, { "sku": "BRG-204", "qty": 10 } ], "taxRegion": "GB" }"""));
        var quote = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("GB", quote.GetProperty("taxRegion").GetString());
        Assert.Equal(0.20m, quote.GetProperty("taxRate").GetDecimal());
        Assert.Equal((1005.00m, 0.00m, 201.00m, 1206.00m), (quote.GetProperty("subtotal").GetDecimal(), quote.GetProperty("discount").GetDecimal(), quote.GetProperty("tax").GetDecimal(), quote.GetProperty("total").GetDecimal()));
        Assert.Equal(["PMP-330", "BRG-204"], quote.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("sku").GetString()));
        Assert.Equal(Northwind.Pricing.PricingInfo.Version, quote.GetProperty("pricingVersion").GetString());
        Assert.False(Directory.Exists(Path.Combine(factory.DataFolder, "orders")));
    }

    [Fact]
    public async Task A_quote_without_lines_names_the_problem()
    {
        using var client = app.CreateAppClient();

        using var response = await client.PostAsync("/api/orders/quote", Http.JsonBody("""{ "lines": [] }"""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.JsonAsync()).GetProperty("errors").TryGetProperty("lines", out _));
    }
}
