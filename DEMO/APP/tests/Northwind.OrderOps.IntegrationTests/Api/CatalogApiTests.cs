namespace Northwind.OrderOps.IntegrationTests.Api;

public class CatalogApiTests(OrderOpsFactory app) : IClassFixture<OrderOpsFactory>
{
    private static readonly string[] AllSkus = ["BRG-204", "CTL-560", "PMP-330", "SNS-110", "VLV-615", "VLV-400"];

    private static string[] Skus(JsonElement list) => [.. list.EnumerateArray().Select(item => item.GetProperty("sku").GetString()!)];

    [Fact]
    public async Task The_catalog_lists_every_part_sorted_by_category_then_name_and_reports_the_count()
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/catalog");
        var list = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AllSkus, Skus(list));
        Assert.Equal("6", response.Headers.GetValues("X-Total-Count").Single());
    }

    [Fact]
    public async Task A_part_has_the_documented_shape_with_a_computed_stock_level()
    {
        using var client = app.CreateAppClient();

        var list = await (await client.GetAsync("/api/catalog")).JsonAsync();
        var parts = list.EnumerateArray().ToDictionary(item => item.GetProperty("sku").GetString()!);

        var valve = parts["VLV-400"];
        Assert.Equal("CAT-001", valve.GetProperty("id").GetString());
        Assert.Equal("Ball valve 2 in", valve.GetProperty("name").GetString());
        Assert.Equal("Valves", valve.GetProperty("category").GetString());
        Assert.Equal(10.00m, valve.GetProperty("unitPrice").GetDecimal());
        Assert.Equal(500, valve.GetProperty("stockOnHand").GetInt32());
        Assert.Equal(50, valve.GetProperty("reorderPoint").GetInt32());
        Assert.Equal(3, valve.GetProperty("leadTimeDays").GetInt32());
        Assert.Equal("catalog-placeholder.svg", valve.GetProperty("imageFile").GetString());

        Assert.Equal("InStock", valve.GetProperty("stock").GetString());
        Assert.Equal("Low", parts["VLV-615"].GetProperty("stock").GetString());
        Assert.Equal("OutOfStock", parts["CTL-560"].GetProperty("stock").GetString());
    }

    [Fact]
    public async Task Products_is_an_alias_of_catalog()
    {
        using var client = app.CreateAppClient();

        var catalog = await client.GetStringAsync("/api/catalog");
        var products = await client.GetStringAsync("/api/products");
        var one = await (await client.GetAsync("/api/products/PMP-330")).JsonAsync();

        Assert.Equal(catalog, products);
        Assert.Equal("Centrifugal pump", one.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("q=valve", new[] { "VLV-615", "VLV-400" })]
    [InlineData("q=VLV-4", new[] { "VLV-400" })]
    [InlineData("q=low%20on%20stock", new[] { "VLV-615" })]
    [InlineData("category=pumps", new[] { "PMP-330" })]
    [InlineData("inStock=true", new[] { "BRG-204", "PMP-330", "SNS-110", "VLV-615", "VLV-400" })]
    [InlineData("category=Valves&inStock=true&q=ball", new[] { "VLV-400" })]
    [InlineData("q=no-such-part", new string[0])]
    public async Task The_catalog_can_be_filtered(string query, string[] expected)
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/catalog?" + query);
        var list = await response.JsonAsync();

        Assert.Equal(expected, Skus(list));
        Assert.Equal(expected.Length.ToString(), response.Headers.GetValues("X-Total-Count").Single());
    }

    [Theory]
    [InlineData("VLV-400")]
    [InlineData("vlv-400")]
    [InlineData("CAT-001")]
    public async Task A_part_is_found_by_sku_ignoring_case_or_by_id(string key)
    {
        using var client = app.CreateAppClient();

        var part = await (await client.GetAsync("/api/catalog/" + key)).JsonAsync();

        Assert.Equal("VLV-400", part.GetProperty("sku").GetString());
    }

    [Fact]
    public async Task An_unknown_part_is_a_problem_details_404()
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/catalog/NOPE-1");
        var problem = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Product not found", problem.GetProperty("title").GetString());
        Assert.Equal(404, problem.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task The_catalog_follows_an_edit_of_the_seed_file_without_a_restart()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();
        Assert.Equal(6, (await (await client.GetAsync("/api/catalog")).JsonAsync()).GetArrayLength());

        var path = Path.Combine(factory.SampleDataFolder, "seed-catalog.json");
        await File.WriteAllTextAsync(path, Fixtures.CatalogJson.Replace("\"unitPrice\": 10.00", "\"unitPrice\": 11.00"));

        var valve = await (await client.GetAsync("/api/catalog/VLV-400")).JsonAsync();
        Assert.Equal(11.00m, valve.GetProperty("unitPrice").GetDecimal());
    }
}
