using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Contoso.eShop.Core;
using Contoso.eShop.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using PublicApiProgram = Contoso.eShop.PublicApi.Program;

namespace Contoso.eShop.IntegrationTests;

public sealed class PublicApiTests
{
    [Fact]
    public async Task HostUsesTheIsolatedWritableStateDirectory()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<PublicApiProgram>();
        using var client = app.CreateClient();
        await using var web = scope.CreateApp<Contoso.eShop.Web.Program>();
        using var webClient = web.CreateClient();

        Assert.Equal(scope.StateDirectory, app.Services.GetRequiredService<EshopDataPaths>().StateDataPath);
        Assert.Equal(scope.StateDirectory, web.Services.GetRequiredService<EshopDataPaths>().StateDataPath);
    }

    [Fact]
    public async Task CatalogReturnsFirstPageAndTotalCount()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<PublicApiProgram>();
        using var client = app.CreateClient();

        using var response = await client.GetAsync("/api/catalog");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("120", response.Headers.GetValues("X-Total-Count").Single());
        using var items = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(24, items.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task CatalogFiltersAndPaginatesDistinctProducts()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<PublicApiProgram>();
        using var client = app.CreateClient();

        using var filtered = await client.GetAsync("/api/catalog?query=travel%20mug&category=Kitchen&brand=CloverMire");
        Assert.Equal("5", filtered.Headers.GetValues("X-Total-Count").Single());
        using var filteredItems = JsonDocument.Parse(await filtered.Content.ReadAsStringAsync());
        Assert.Contains(filteredItems.RootElement.EnumerateArray(), item => item.GetProperty("sku").GetString() == "ESH-001");

        using var first = JsonDocument.Parse(await client.GetStringAsync("/api/catalog?page=1"));
        using var second = JsonDocument.Parse(await client.GetStringAsync("/api/catalog?page=2"));
        var firstSkus = first.RootElement.EnumerateArray().Select(item => item.GetProperty("sku").GetString()).ToHashSet();
        Assert.DoesNotContain(second.RootElement.EnumerateArray(), item => firstSkus.Contains(item.GetProperty("sku").GetString()));
    }

    [Fact]
    public async Task ApiExposesSeededCatalogOrdersAndReviews()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<PublicApiProgram>();
        using var client = app.CreateClient();
        using var product = JsonDocument.Parse(await client.GetStringAsync("/api/catalog/ESH-001"));
        using var brands = JsonDocument.Parse(await client.GetStringAsync("/api/brands"));
        using var types = JsonDocument.Parse(await client.GetStringAsync("/api/types"));
        using var orders = await client.GetAsync("/api/orders");
        using var order = JsonDocument.Parse(await client.GetStringAsync("/api/orders/ORD-ESH-2026-0001"));
        using var reviews = JsonDocument.Parse(await client.GetStringAsync("/api/reviews/ESH-118"));

        Assert.Equal("ESH-001", product.RootElement.GetProperty("sku").GetString());
        Assert.Equal(8, brands.RootElement.GetArrayLength());
        Assert.Equal(6, types.RootElement.GetArrayLength());
        Assert.Equal("250", orders.Headers.GetValues("X-Total-Count").Single());
        Assert.Equal("ORD-ESH-2026-0001", order.RootElement.GetProperty("id").GetString());
        Assert.Equal(3, reviews.RootElement.GetArrayLength());
        Assert.Equal(300, (await app.Services.GetRequiredService<IEshopStore>().GetReviewsAsync()).Count);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/catalog/no-such-sku")).StatusCode);
    }

    [Fact]
    public async Task HealthInfoAndOpenApiAreAvailableWhileDiagnosticsIsDisabled()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<PublicApiProgram>();
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/diagnostics/simulate?fault=http500")).StatusCode);
        using var malformed = new StringContent("{malformed", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/diagnostics/simulate", malformed)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/diagnostics/simulate?delayMs=not-a-number")).StatusCode);
        using var info = JsonDocument.Parse(await client.GetStringAsync("/api/info"));
        Assert.Equal("Contoso eShop", info.RootElement.GetProperty("appName").GetString());
        Assert.Equal("local", info.RootElement.GetProperty("storageMode").GetString());
        Assert.False(info.RootElement.GetProperty("featureFlags").GetProperty("DarkLaunchSimilarItems").GetBoolean());
        Assert.False(info.RootElement.GetProperty("experimentMode").GetProperty("enabled").GetBoolean());
        using var openApi = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        Assert.True(openApi.RootElement.GetProperty("paths").TryGetProperty("/api/catalog", out _));
        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/experiments/summary"));
        Assert.Equal(2, summary.RootElement.GetProperty("variants").GetArrayLength());
    }

    [Fact]
    public async Task EnabledDiagnosticsProducesBoundedFaults()
    {
        using var scope = new EshopTestScope().Configure("Diagnostics:EnableSimulation", "true");
        await using var app = scope.CreateApp<PublicApiProgram>();
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync("/api/diagnostics/simulate?fault=http500")).StatusCode);
        Assert.Equal((HttpStatusCode)429, (await client.GetAsync("/api/diagnostics/simulate?statusCode=429")).StatusCode);
        using var payload = JsonContent.Create(new { statusCode = 503, delayMs = 1 });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsync("/api/diagnostics/simulate", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/diagnostics/simulate?delayMs=-1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task LivenessRemainsHealthyWhenLocalStateIsUnreadable()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<PublicApiProgram>();
        using var client = app.CreateClient();
        Directory.CreateDirectory(scope.StateDirectory);
        await File.WriteAllTextAsync(Path.Combine(scope.StateDirectory, "eshop-state.json"), "{ malformed");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }

    [Fact]
    public async Task ReadinessFailsWhenTheLocalStatePathCannotBeUsedAsADirectory()
    {
        using var scope = new EshopTestScope();
        Directory.CreateDirectory(Path.GetDirectoryName(scope.StateDirectory)!);
        await File.WriteAllTextAsync(scope.StateDirectory, "not a directory");
        await using var app = scope.CreateApp<PublicApiProgram>();
        using var client = app.CreateClient();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
    }
}
