using Microsoft.AspNetCore.WebUtilities;

namespace Northwind.OrderOps.IntegrationTests.Pages;

public class PaginationTests(OrderOpsFactory app) : IClassFixture<OrderOpsFactory>
{
    [Theory]
    [InlineData("page=2&pageSize=2", 2, 2, 3, 6, new[] { "PMP-330", "SNS-110" })]
    [InlineData("page=0&pageSize=2", 1, 2, 3, 6, new[] { "BRG-204", "CTL-560" })]
    [InlineData("page=-3&pageSize=2", 1, 2, 3, 6, new[] { "BRG-204", "CTL-560" })]
    [InlineData("page=999&pageSize=2", 3, 2, 3, 6, new[] { "VLV-615", "VLV-400" })]
    [InlineData("page=999999999999999999999999&pageSize=1", 6, 1, 6, 6, new[] { "VLV-400" })]
    [InlineData("page=2&pageSize=1&q=valve&category=Valves&inStock=true", 2, 1, 2, 2, new[] { "VLV-400" })]
    [InlineData("page=5&pageSize=999", 1, 96, 1, 6, new[] { "BRG-204", "CTL-560", "PMP-330", "SNS-110", "VLV-615", "VLV-400" })]
    [InlineData("page=wrong&pageSize=0", 1, 24, 1, 6, new[] { "BRG-204", "CTL-560", "PMP-330", "SNS-110", "VLV-615", "VLV-400" })]
    [InlineData("page=7&pageSize=2&q=no-such-part", 1, 2, 1, 0, new string[0])]
    public async Task Catalog_api_pages_after_filtering_and_reports_the_full_match_count(
        string query, int page, int pageSize, int totalPages, int total, string[] expected)
    {
        using var client = app.CreateAppClient();
        using var response = await client.GetAsync("/api/catalog?" + query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, (await response.JsonAsync()).EnumerateArray().Select(item => item.GetProperty("sku").GetString()));
        AssertPaging(response, page, pageSize, totalPages, total);
    }

    [Theory]
    [InlineData("page=2&pageSize=1&take=4", 2, 1, 4, 4, new[] { "ORD-NW-2026-0103" })]
    [InlineData("page=2&pageSize=1&take=not-a-number", 2, 1, 4, 4, new[] { "ORD-NW-2026-0103" })]
    [InlineData("page=-4&pageSize=2&take=1", 1, 2, 2, 4, new[] { "ORD-NW-2026-0104", "ORD-NW-2026-0103" })]
    [InlineData("page=99&pageSize=3", 2, 3, 2, 4, new[] { "ORD-NW-2025-0101" })]
    [InlineData("page=1&pageSize=1&customer=brazos", 1, 1, 2, 2, new[] { "ORD-NW-2026-0103" })]
    [InlineData("page=2&pageSize=500", 1, 100, 1, 4, new[] { "ORD-NW-2026-0104", "ORD-NW-2026-0103", "ORD-NW-2026-0102", "ORD-NW-2025-0101" })]
    [InlineData("page=wrong&pageSize=-1", 1, 25, 1, 4, new[] { "ORD-NW-2026-0104", "ORD-NW-2026-0103", "ORD-NW-2026-0102", "ORD-NW-2025-0101" })]
    [InlineData("page=3&pageSize=2&customer=nobody", 1, 2, 1, 0, new string[0])]
    public async Task Orders_api_pages_after_filtering_and_page_overrides_take(
        string query, int page, int pageSize, int totalPages, int total, string[] expected)
    {
        using var client = app.CreateAppClient();
        using var response = await client.GetAsync("/api/orders?" + query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, (await response.JsonAsync()).EnumerateArray().Select(order => order.GetProperty("id").GetString()));
        AssertPaging(response, page, pageSize, totalPages, total);
    }

    [Fact]
    public async Task Orders_take_without_page_keeps_the_legacy_shape_and_returned_count()
    {
        using var client = app.CreateAppClient();
        using var response = await client.GetAsync("/api/orders?take=2");

        Assert.Equal(["ORD-NW-2026-0104", "ORD-NW-2026-0103"], (await response.JsonAsync()).EnumerateArray().Select(order => order.GetProperty("id").GetString()));
        Assert.Equal("2", response.Headers.GetValues("X-Total-Count").Single());
        Assert.False(response.Headers.Contains("X-Page"));
        Assert.False(response.Headers.Contains("X-Page-Size"));
        Assert.False(response.Headers.Contains("X-Total-Pages"));
    }

    [Fact]
    public async Task Without_page_pageSize_does_not_change_the_legacy_catalog_or_orders_response()
    {
        using var client = app.CreateAppClient();
        using var catalog = await client.GetAsync("/api/catalog?pageSize=1");
        using var orders = await client.GetAsync("/api/orders?take=2&pageSize=1");

        Assert.Equal(6, (await catalog.JsonAsync()).GetArrayLength());
        Assert.Equal("6", catalog.Headers.GetValues("X-Total-Count").Single());
        Assert.False(catalog.Headers.Contains("X-Page"));
        Assert.Equal(2, (await orders.JsonAsync()).GetArrayLength());
        Assert.Equal("2", orders.Headers.GetValues("X-Total-Count").Single());
        Assert.False(orders.Headers.Contains("X-Page"));
    }

    [Fact]
    public async Task Invalid_take_without_page_still_returns_the_original_validation_error()
    {
        using var client = app.CreateAppClient();
        using var response = await client.GetAsync("/api/orders?take=not-a-number");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.JsonAsync();
        Assert.Equal("The value 'not-a-number' is not valid.", problem.GetProperty("errors").GetProperty("take")[0].GetString());
    }

    [Fact]
    public async Task Catalog_navigation_keeps_all_filters_and_clamps_to_the_last_page()
    {
        using var client = app.CreateAppClient();
        var first = await client.PageAsync("/catalog?q=valve&category=Valves&inStock=true&pageSize=1");

        Assert.Equal(["VLV-615"], first.QuerySelectorAll("[data-product-grid] [data-sku]").Select(row => row.GetAttribute("data-sku")));
        Assert.Contains("2 parts", first.TextOf("[data-match-count]"));
        Assert.Contains("1 of 2", first.TextOf("[data-page-summary]"));
        var next = first.Find("[data-page-next]").GetAttribute("href")!;
        AssertQuery(next, ("q", "valve"), ("category", "Valves"), ("inStock", "true"), ("pageSize", "1"), ("page", "2"));
        var numbered = first.Find("[data-page='2']").GetAttribute("href")!;
        AssertQuery(numbered, ("q", "valve"), ("category", "Valves"), ("inStock", "true"), ("pageSize", "1"), ("page", "2"));

        var last = await client.PageAsync(next);
        Assert.Equal(["VLV-400"], last.QuerySelectorAll("[data-product-grid] [data-sku]").Select(row => row.GetAttribute("data-sku")));
        var numberedPage = await client.PageAsync(numbered);
        Assert.Equal(["VLV-400"], numberedPage.QuerySelectorAll("[data-product-grid] [data-sku]").Select(row => row.GetAttribute("data-sku")));
        Assert.Contains("2 of 2", last.TextOf("[data-page-summary]"));
        var previous = last.Find("[data-page-previous]").GetAttribute("href")!;
        AssertQuery(previous, ("q", "valve"), ("category", "Valves"), ("inStock", "true"), ("pageSize", "1"), ("page", "1"));
        var returned = await client.PageAsync(previous);
        Assert.Equal(["VLV-615"], returned.QuerySelectorAll("[data-product-grid] [data-sku]").Select(row => row.GetAttribute("data-sku")));
        Assert.Null(last.QuerySelector("[data-page-next]"));
        var clamped = await client.PageAsync("/catalog?q=valve&category=Valves&inStock=true&pageSize=1&page=200");
        Assert.Contains("2 of 2", clamped.TextOf("[data-page-summary]"));
    }

    [Fact]
    public async Task Order_navigation_keeps_all_filters_including_mine()
    {
        var twoPending = Fixtures.OrdersJson.Replace("\"status\": \"Delivered\"", "\"status\": \"Pending\"");
        await using var factory = new OrderOpsFactory(new FactoryOptions { OrdersJson = twoPending });
        using var client = factory.CreateAppClient("alice");
        var first = await client.PageAsync("/orders?status=Pending&customer=brazos&mine=true&pageSize=1");

        Assert.Equal(["ORD-NW-2026-0103"], first.QuerySelectorAll("[data-orders-table] [data-order]").Select(row => row.GetAttribute("data-order")));
        Assert.Contains("2 orders", first.TextOf("[data-match-count]"));
        var next = first.Find("[data-page-next]").GetAttribute("href")!;
        AssertQuery(next, ("status", "Pending"), ("customer", "brazos"), ("mine", "true"), ("pageSize", "1"), ("page", "2"));
        var last = await client.PageAsync(next);
        Assert.Equal(["ORD-NW-2025-0101"], last.QuerySelectorAll("[data-orders-table] [data-order]").Select(row => row.GetAttribute("data-order")));
        Assert.Contains("2 of 2", last.TextOf("[data-page-summary]"));
    }

    [Theory]
    [InlineData("/catalog")]
    [InlineData("/orders")]
    [InlineData("/catalog?q=no-such-part")]
    [InlineData("/orders?customer=nobody")]
    public async Task Each_index_renders_one_page_navigation_outside_the_rows_even_when_no_results_match(string url)
    {
        using var client = app.CreateAppClient();
        var page = await client.PageAsync(url);

        Assert.Single(page.QuerySelectorAll("[data-pagination]"));
        Assert.Empty(page.QuerySelectorAll("[data-product-grid] [data-pagination], [data-orders-table] [data-pagination]"));
        Assert.Contains("1 of 1", page.TextOf("[data-page-summary]"));
    }

    private static void AssertPaging(HttpResponseMessage response, int page, int pageSize, int totalPages, int total)
    {
        Assert.Equal(page.ToString(), response.Headers.GetValues("X-Page").Single());
        Assert.Equal(pageSize.ToString(), response.Headers.GetValues("X-Page-Size").Single());
        Assert.Equal(totalPages.ToString(), response.Headers.GetValues("X-Total-Pages").Single());
        Assert.Equal(total.ToString(), response.Headers.GetValues("X-Total-Count").Single());
    }

    private static void AssertQuery(string path, params (string Name, string Value)[] expected)
    {
        var query = QueryHelpers.ParseQuery(new Uri(new Uri("http://localhost"), path).Query);
        Assert.All(expected, pair => Assert.Equal(pair.Value, query[pair.Name].ToString()));
    }
}
