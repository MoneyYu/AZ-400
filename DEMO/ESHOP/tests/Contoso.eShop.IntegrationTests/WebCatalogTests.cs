using System.Globalization;
using System.Net;
using Contoso.eShop.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using WebProgram = Contoso.eShop.Web.Program;

namespace Contoso.eShop.IntegrationTests;

public sealed class WebCatalogTests
{
    private static readonly WebApplicationFactoryClientOptions ClientOptions = new() { AllowAutoRedirect = false };

    [Fact]
    public async Task CatalogRendersNavigationFiltersAndWorkingPagination()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);

        var first = await HtmlForms.GetAsync(client, "/");
        Assert.Equal(24, first.QuerySelectorAll("[data-product-sku]").Length);
        Assert.Contains("Q4 Release Announcement", first.Body!.TextContent);
        foreach (var path in new[] { "/Catalog", "/Basket", "/Orders", "/Experiments", "/Admin/Catalog" })
        {
            Assert.NotNull(first.QuerySelector($"nav a[href='{path}']"));
        }

        var next = first.QuerySelector("a[rel='next']")?.GetAttribute("href");
        Assert.NotNull(next);
        var second = await HtmlForms.GetAsync(client, next);
        Assert.Equal(24, second.QuerySelectorAll("[data-product-sku]").Length);
        var firstSkus = first.QuerySelectorAll("[data-product-sku]").Select(element => element.GetAttribute("data-product-sku")).ToHashSet();
        Assert.DoesNotContain(second.QuerySelectorAll("[data-product-sku]"), element => firstSkus.Contains(element.GetAttribute("data-product-sku")));

        var filtered = await HtmlForms.GetAsync(client, "/Catalog?query=travel%20mug&category=Kitchen&brand=CloverMire");
        Assert.Equal(5, filtered.QuerySelectorAll("[data-product-sku]").Length);
        Assert.NotNull(filtered.QuerySelector("[data-product-sku='ESH-001']"));
    }

    [Fact]
    public async Task CatalogPricesUseUsdRegardlessOfServerCulture()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new JapaneseCultureFilter())));
        using var client = app.CreateClient(ClientOptions);
        var product = await app.Services.GetRequiredService<IEshopStore>().GetProductAsync("ESH-001");

        var page = await HtmlForms.GetAsync(client, "/Catalog?query=ESH-001");

        Assert.Equal(product!.UnitPrice.ToString("C", CultureInfo.GetCultureInfo("en-US")),
            page.QuerySelector("[data-product-sku='ESH-001'] strong")!.TextContent);
    }

    [Fact]
    public async Task ReviewsAreValidatedEncodedAndPaged()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var details = await HtmlForms.GetAsync(client, "/Catalog/Details/ESH-118");
        Assert.Equal("3", details.QuerySelector("[data-review-count]")?.GetAttribute("data-review-count"));

        var review = new Dictionary<string, string>
        {
            ["ReviewerName"] = "Example Reviewer",
            ["Rating"] = "5",
            ["Title"] = "Useful",
            ["Body"] = "<script>alert(1)</script>",
        };
        for (var index = 0; index < 8; index++)
        {
            using var response = await HtmlForms.PostAsync(client, details, "#review-form", review);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }

        var firstPage = await HtmlForms.GetAsync(client, "/Catalog/Details/ESH-118");
        Assert.Equal("11", firstPage.QuerySelector("[data-review-count]")?.GetAttribute("data-review-count"));
        Assert.Equal(10, firstPage.QuerySelectorAll("[data-review-id]").Length);
        Assert.DoesNotContain(firstPage.QuerySelectorAll("script"), element => element.TextContent.Contains("alert(1)", StringComparison.Ordinal));
        var secondPage = await HtmlForms.GetAsync(client, "/Catalog/Details/ESH-118?page=2");
        Assert.Single(secondPage.QuerySelectorAll("[data-review-id]"));

        review["Rating"] = "0";
        using var invalid = await HtmlForms.PostAsync(client, details, "#review-form", review);
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        var afterInvalid = await HtmlForms.GetAsync(client, "/Catalog/Details/ESH-118");
        Assert.Equal("11", afterInvalid.QuerySelector("[data-review-count]")?.GetAttribute("data-review-count"));

        using var withoutAntiforgery = await client.PostAsync("/Catalog/Details/ESH-118/Review", new FormUrlEncodedContent(review));
        Assert.Equal(HttpStatusCode.BadRequest, withoutAntiforgery.StatusCode);
    }

    [Fact]
    public async Task PersonaCanBeSwitchedWithAnAntiforgeryProtectedForm()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var page = await HtmlForms.GetAsync(client, "/");

        using var response = await HtmlForms.PostAsync(client, page, "#persona-form",
            new Dictionary<string, string> { ["persona"] = "beta" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var updated = await HtmlForms.GetAsync(client, "/");
        Assert.Equal("beta", updated.QuerySelector("[data-persona]")?.GetAttribute("data-persona"));
    }

    private sealed class JapaneseCultureFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                var previous = CultureInfo.CurrentCulture;
                try
                {
                    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ja-JP");
                    await nextMiddleware();
                }
                finally
                {
                    CultureInfo.CurrentCulture = previous;
                }
            });
            next(app);
        };
    }
}
