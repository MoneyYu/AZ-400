using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using PublicApiProgram = Contoso.eShop.PublicApi.Program;
using WebProgram = Contoso.eShop.Web.Program;

namespace Contoso.eShop.IntegrationTests;

public sealed class OrdersAndAdminTests
{
    private static readonly WebApplicationFactoryClientOptions ClientOptions = new() { AllowAutoRedirect = false };

    [Fact]
    public async Task OrdersSupportPagingCustomerStatusAndDetail()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);

        var first = await HtmlForms.GetAsync(client, "/Orders");
        Assert.Equal("250", first.QuerySelector("[data-total-count]")?.GetAttribute("data-total-count"));
        Assert.Equal(25, first.QuerySelectorAll("[data-order-id]").Length);
        var next = first.QuerySelector("a[rel='next']")?.GetAttribute("href");
        Assert.NotNull(next);
        var second = await HtmlForms.GetAsync(client, next);
        var firstIds = first.QuerySelectorAll("[data-order-id]").Select(item => item.GetAttribute("data-order-id")).ToHashSet();
        Assert.DoesNotContain(second.QuerySelectorAll("[data-order-id]"), item => firstIds.Contains(item.GetAttribute("data-order-id")));

        var filtered = await HtmlForms.GetAsync(client, "/Orders?query=Ari%20Ashby&status=Pending");
        Assert.Equal("1", filtered.QuerySelector("[data-total-count]")?.GetAttribute("data-total-count"));
        Assert.Single(filtered.QuerySelectorAll("[data-order-id]"));
        var detail = await HtmlForms.GetAsync(client, "/Orders/ORD-ESH-2026-0001");
        Assert.Contains("Ari Ashby", detail.Body!.TextContent);
        Assert.Contains("101 Lantern Loop", detail.Body.TextContent);
        Assert.Contains("VariantA", detail.Body.TextContent);
        Assert.NotNull(detail.QuerySelector("[data-line-sku='ESH-032']"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/Orders/no-such-order")).StatusCode);
    }

    [Fact]
    public async Task AdminEditsPersistAcrossHostsAndReload()
    {
        using var scope = new EshopTestScope();
        await using (var app = scope.CreateApp<WebProgram>())
        {
            using var client = app.CreateClient(ClientOptions);
            var edit = await HtmlForms.GetAsync(client, "/Admin/Catalog/Edit/ESH-001");
            using var save = await HtmlForms.PostAsync(client, edit, "#product-form", new Dictionary<string, string>
            {
                ["Name"] = "Workshop Mug",
                ["UnitPrice"] = "42.50",
                ["StockOnHand"] = "7",
                ["ReorderPoint"] = "2",
                ["LeadTimeDays"] = "9",
            });
            Assert.Equal(HttpStatusCode.Redirect, save.StatusCode);

            await using var api = scope.CreateApp<PublicApiProgram>();
            using var apiClient = api.CreateClient();
            using var product = JsonDocument.Parse(await apiClient.GetStringAsync("/api/catalog/ESH-001"));
            Assert.Equal("Workshop Mug", product.RootElement.GetProperty("name").GetString());
            Assert.Equal(42.50m, product.RootElement.GetProperty("unitPrice").GetDecimal());
            Assert.Equal(7, product.RootElement.GetProperty("stockOnHand").GetInt32());
        }

        await using var reloaded = scope.CreateApp<WebProgram>();
        using var reloadedClient = reloaded.CreateClient(ClientOptions);
        var page = await HtmlForms.GetAsync(reloadedClient, "/Admin/Catalog/Edit/ESH-001");
        Assert.Equal("Workshop Mug", page.QuerySelector("input[name='Name']")?.GetAttribute("value"));
        Assert.Equal("2", page.QuerySelector("input[name='ReorderPoint']")?.GetAttribute("value"));
        Assert.Equal("9", page.QuerySelector("input[name='LeadTimeDays']")?.GetAttribute("value"));
    }

    [Fact]
    public async Task AdminCreatesProductAndRejectsDuplicateSkuAndMissingAntiforgery()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var create = await HtmlForms.GetAsync(client, "/Admin/Catalog/Create");
        var fields = new Dictionary<string, string>
        {
            ["Sku"] = "ESH-NEW",
            ["Name"] = "Workshop Notebook",
            ["Brand"] = "Contoso",
            ["Category"] = "Office",
            ["Description"] = "A fictional notebook.",
            ["UnitPrice"] = "12.50",
            ["StockOnHand"] = "10",
            ["ReorderPoint"] = "2",
            ["LeadTimeDays"] = "5",
        };
        using var added = await HtmlForms.PostAsync(client, create, "#product-form", fields);
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        using var catalog = await client.GetAsync("/api/catalog");
        Assert.Equal("121", catalog.Headers.GetValues("X-Total-Count").Single());
        using var duplicate = await HtmlForms.PostAsync(client, create, "#product-form", fields);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        using var missingToken = await client.PostAsync("/Admin/Catalog/Create", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        using var unchanged = await client.GetAsync("/api/catalog");
        Assert.Equal("121", unchanged.Headers.GetValues("X-Total-Count").Single());
    }
}
