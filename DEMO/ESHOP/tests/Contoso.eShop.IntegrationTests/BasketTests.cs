using System.Net;
using Contoso.eShop.Core;
using Contoso.eShop.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using WebProgram = Contoso.eShop.Web.Program;

namespace Contoso.eShop.IntegrationTests;

public sealed class BasketTests
{
    private static readonly WebApplicationFactoryClientOptions ClientOptions = new() { AllowAutoRedirect = false };

    [Fact]
    public async Task BasketPersistsUpdatesPromoAndRemovalForItsVisitor()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var catalog = await HtmlForms.GetAsync(client, "/Catalog?query=ESH-001");
        using var add = await HtmlForms.PostAsync(client, catalog, "[data-product-sku='ESH-001'] form");
        Assert.Equal(HttpStatusCode.Redirect, add.StatusCode);

        var basket = await HtmlForms.GetAsync(client, "/Basket");
        Assert.Equal("1", basket.QuerySelector("[data-basket-sku='ESH-001']")?.GetAttribute("data-quantity"));
        using var update = await HtmlForms.PostAsync(client, basket, "[data-update-sku='ESH-001']",
            new Dictionary<string, string> { ["quantity"] = "2" });
        Assert.Equal(HttpStatusCode.Redirect, update.StatusCode);

        basket = await HtmlForms.GetAsync(client, "/Basket");
        Assert.Equal("2", basket.QuerySelector("[data-basket-sku='ESH-001']")?.GetAttribute("data-quantity"));
        using var promo = await HtmlForms.PostAsync(client, basket, "#promo-form",
            new Dictionary<string, string> { ["code"] = "FREESHIP10" });
        Assert.Equal(HttpStatusCode.Redirect, promo.StatusCode);
        basket = await HtmlForms.GetAsync(client, "/Basket");
        Assert.Equal("21.65", basket.QuerySelector("[data-discount]")?.GetAttribute("data-discount"));
        Assert.Equal("12.00", basket.QuerySelector("[data-shipping]")?.GetAttribute("data-shipping"));
        Assert.Equal("222.93", basket.QuerySelector("[data-total]")?.GetAttribute("data-total"));

        using var otherClient = app.CreateClient(ClientOptions);
        var otherBasket = await HtmlForms.GetAsync(otherClient, "/Basket");
        Assert.Empty(otherBasket.QuerySelectorAll("[data-basket-sku]"));

        using var remove = await HtmlForms.PostAsync(client, basket, "[data-remove-sku='ESH-001']");
        Assert.Equal(HttpStatusCode.Redirect, remove.StatusCode);
        basket = await HtmlForms.GetAsync(client, "/Basket");
        Assert.Empty(basket.QuerySelectorAll("[data-basket-sku]"));
    }

    [Fact]
    public async Task FreeShippingFlagChangesShippingForQualifyingBasket()
    {
        using var scope = new EshopTestScope().Configure("FeatureFlags:FreeShippingBanner", "true");
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var catalog = await HtmlForms.GetAsync(client, "/Catalog?query=ESH-001");
        using var add = await HtmlForms.PostAsync(client, catalog, "[data-product-sku='ESH-001'] form",
            new Dictionary<string, string> { ["quantity"] = "2" });

        var basket = await HtmlForms.GetAsync(client, "/Basket");
        Assert.Equal("0.00", basket.QuerySelector("[data-shipping]")?.GetAttribute("data-shipping"));
        Assert.Contains("Free shipping", basket.Body!.TextContent);
    }

    [Fact]
    public async Task FlashSaleUsesPricingRulesWithoutStackingTheSamePromo()
    {
        using var scope = new EshopTestScope().Configure("FeatureFlags:FlashSaleDiscount", "true");
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var catalog = await HtmlForms.GetAsync(client, "/Catalog?query=ESH-001");
        using var add = await HtmlForms.PostAsync(client, catalog, "[data-product-sku='ESH-001'] form");
        var basket = await HtmlForms.GetAsync(client, "/Basket");
        Assert.Equal("10.83", basket.QuerySelector("[data-discount]")?.GetAttribute("data-discount"));

        using var promo = await HtmlForms.PostAsync(client, basket, "#promo-form",
            new Dictionary<string, string> { ["code"] = "FREESHIP10" });
        basket = await HtmlForms.GetAsync(client, "/Basket");
        Assert.Equal("10.83", basket.QuerySelector("[data-discount]")?.GetAttribute("data-discount"));
    }

    [Fact]
    public async Task BasketRejectsInvalidQuantityAndRequestsWithoutAntiforgery()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var catalog = await HtmlForms.GetAsync(client, "/Catalog?query=ESH-001");
        using var invalid = await HtmlForms.PostAsync(client, catalog, "[data-product-sku='ESH-001'] form",
            new Dictionary<string, string> { ["quantity"] = "-1" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var withoutAntiforgery = await client.PostAsync("/Basket/Add",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["sku"] = "ESH-001", ["quantity"] = "1" }));
        Assert.Equal(HttpStatusCode.BadRequest, withoutAntiforgery.StatusCode);
        Assert.Empty((await HtmlForms.GetAsync(client, "/Basket")).QuerySelectorAll("[data-basket-sku]"));
    }

    [Fact]
    public async Task ConcurrentAddsForOneVisitorDoNotOverwriteEachOther()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        await HtmlForms.GetAsync(client, "/Basket");
        var catalog = await HtmlForms.GetAsync(client, "/Catalog?query=ESH-001");

        var responses = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => HtmlForms.PostAsync(client, catalog, "[data-product-sku='ESH-001'] form")));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Redirect, response.StatusCode));
            var basket = await HtmlForms.GetAsync(client, "/Basket");
            Assert.Equal("20", basket.QuerySelector("[data-basket-sku='ESH-001']")?.GetAttribute("data-quantity"));
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task AmbiguousBasketWriteReturnsConflictWithoutRetry()
    {
        using var scope = new EshopTestScope();
        var store = new UnknownOutcomeStore(new LocalJsonStore(Path.Combine(EshopTestScope.Root, "sample-data"), scope.StateDirectory));
        await using var app = scope.CreateApp<WebProgram>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IEshopStore>(store)));
        using var client = app.CreateClient(ClientOptions);
        var catalog = await HtmlForms.GetAsync(client, "/Catalog?query=ESH-001");

        using var response = await HtmlForms.PostAsync(client, catalog, "[data-product-sku='ESH-001'] form");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Check it before retrying", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, store.SaveAttempts);
    }

    private sealed class UnknownOutcomeStore(IEshopStore inner) : IEshopStore
    {
        public int SaveAttempts { get; private set; }

        public Task<IReadOnlyList<CatalogItem>> GetProductsAsync(CancellationToken cancellationToken = default) =>
            inner.GetProductsAsync(cancellationToken);
        public Task<CatalogItem?> GetProductAsync(string sku, CancellationToken cancellationToken = default) =>
            inner.GetProductAsync(sku, cancellationToken);
        public Task<IReadOnlyList<Order>> GetOrdersAsync(CancellationToken cancellationToken = default) =>
            inner.GetOrdersAsync(cancellationToken);
        public Task<Order?> GetOrderAsync(string id, CancellationToken cancellationToken = default) =>
            inner.GetOrderAsync(id, cancellationToken);
        public Task<Order> AddOrderAsync(Order order, CancellationToken cancellationToken = default) =>
            inner.AddOrderAsync(order, cancellationToken);
        public Task<Order?> GetOrderByPurchaseKeyAsync(string purchaseKey, CancellationToken cancellationToken = default) =>
            inner.GetOrderByPurchaseKeyAsync(purchaseKey, cancellationToken);
        public Task<PurchaseResult> PlaceOrderOnceAsync(
            Order order, string purchaseKey, string basketId, long basketRevision, CancellationToken cancellationToken = default) =>
            inner.PlaceOrderOnceAsync(order, purchaseKey, basketId, basketRevision, cancellationToken);
        public Task<IReadOnlyList<ProductReview>> GetReviewsAsync(string? productSku = null, CancellationToken cancellationToken = default) =>
            inner.GetReviewsAsync(productSku, cancellationToken);
        public Task<ProductReview> AddReviewAsync(ProductReview review, CancellationToken cancellationToken = default) =>
            inner.AddReviewAsync(review, cancellationToken);
        public Task<Basket> GetBasketAsync(string visitorId, CancellationToken cancellationToken = default) =>
            inner.GetBasketAsync(visitorId, cancellationToken);
        public Task SaveBasketAsync(Basket basket, CancellationToken cancellationToken = default)
        {
            SaveAttempts++;
            throw new BasketWriteOutcomeUnknownException();
        }

        public Task SaveProductAsync(CatalogItem product, CancellationToken cancellationToken = default) =>
            inner.SaveProductAsync(product, cancellationToken);
    }
}
