using System.Net;
using System.Text.Json;
using AngleSharp.Dom;
using Microsoft.AspNetCore.Mvc.Testing;
using WebProgram = Contoso.eShop.Web.Program;

namespace Contoso.eShop.IntegrationTests;

public sealed class CheckoutTests
{
    private static readonly WebApplicationFactoryClientOptions ClientOptions = new() { AllowAutoRedirect = false };
    private static readonly Dictionary<string, string> Address = new()
    {
        ["Name"] = "Morgan Example",
        ["Email"] = "morgan@fictional.example",
        ["Phone"] = "+1-202-555-0101",
        ["Line1"] = "42 Demo Street",
        ["City"] = "Copper Glen",
        ["State"] = "TX",
        ["PostalCode"] = "75001",
        ["Country"] = "US",
    };

    [Fact]
    public async Task ClassicCheckoutUsesShippingThenReviewAndCreatesAnOrder()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        await AddItemAsync(client);
        var checkout = await HtmlForms.GetAsync(client, "/Checkout");
        Assert.Equal("VariantA", Variant(checkout));
        Assert.NotNull(checkout.QuerySelector("#shipping-form"));

        using var shipping = await HtmlForms.PostAsync(client, checkout, "#shipping-form", Address);
        var review = await HtmlForms.ReadAsync(shipping);
        Assert.Equal("VariantA", Variant(review));
        Assert.Contains("Morgan Example", review.Body!.TextContent);
        using var place = await HtmlForms.PostAsync(client, review, "#place-order-form");

        Assert.Equal(HttpStatusCode.Redirect, place.StatusCode);
        using var order = await GetOrderAsync(client, place);
        Assert.Equal("VariantA", order.RootElement.GetProperty("variant").GetString());
        Assert.Equal("Morgan Example", order.RootElement.GetProperty("customerName").GetString());
        Assert.Equal(129.18m, order.RootElement.GetProperty("total").GetDecimal());
        Assert.Empty((await HtmlForms.GetAsync(client, "/Basket")).QuerySelectorAll("[data-basket-sku]"));
    }

    [Fact]
    public async Task BetaPersonaUsesExpressCheckoutWithOnePost()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var catalog = await HtmlForms.GetAsync(client, "/Catalog");
        using var persona = await HtmlForms.PostAsync(client, catalog, "#persona-form",
            new Dictionary<string, string> { ["persona"] = "beta" });
        await AddItemAsync(client);
        var checkout = await HtmlForms.GetAsync(client, "/Checkout");
        Assert.Equal("VariantB", Variant(checkout));

        using var place = await HtmlForms.PostAsync(client, checkout, "#express-form", Address);

        Assert.Equal(HttpStatusCode.Redirect, place.StatusCode);
        using var order = await GetOrderAsync(client, place);
        Assert.Equal("VariantB", order.RootElement.GetProperty("variant").GetString());
        Assert.Equal("42 Demo Street", order.RootElement.GetProperty("shippingAddress").GetProperty("line1").GetString());
    }

    [Theory]
    [InlineData("A", "VariantA")]
    [InlineData("B", "VariantB")]
    public async Task PreviewOrdersDoNotEnterExperimentMetrics(string preview, string expectedVariant)
    {
        using var scope = new EshopTestScope().Configure("CheckoutExperiment:Enabled", "true");
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        await AddItemAsync(client);
        var checkout = await HtmlForms.GetAsync(client, $"/Checkout?variant={preview}");
        Assert.Equal(expectedVariant, Variant(checkout));
        using var place = await CompleteCheckoutAsync(client, checkout);
        Assert.Equal(HttpStatusCode.Redirect, place.StatusCode);
        using var order = await GetOrderAsync(client, place);
        Assert.Equal(expectedVariant, order.RootElement.GetProperty("variant").GetString());

        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/experiments/summary"));
        Assert.All(summary.RootElement.GetProperty("variants").EnumerateArray(), variant =>
        {
            Assert.Equal(0, variant.GetProperty("impressions").GetInt32());
            Assert.Equal(0, variant.GetProperty("conversions").GetInt32());
        });
    }

    [Fact]
    public async Task LiveAssignmentStaysStableAcrossGetAndPostAndCountsOnce()
    {
        using var scope = new EshopTestScope().Configure("CheckoutExperiment:Enabled", "true");
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        await AddItemAsync(client);
        var checkout = await HtmlForms.GetAsync(client, "/Checkout");
        var variant = Variant(checkout);
        Assert.Contains(variant, new[] { "VariantA", "VariantB" });
        Assert.Equal(variant, Variant(await HtmlForms.GetAsync(client, "/Checkout")));

        using var place = await CompleteCheckoutAsync(client, checkout);
        using var order = await GetOrderAsync(client, place);
        Assert.Equal(variant, order.RootElement.GetProperty("variant").GetString());
        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/experiments/summary"));
        var row = summary.RootElement.GetProperty("variants").EnumerateArray()
            .Single(item => item.GetProperty("variant").GetString() == variant);
        Assert.Equal(1, row.GetProperty("impressions").GetInt32());
        Assert.Equal(1, row.GetProperty("conversions").GetInt32());
        Assert.Equal(129.18m, row.GetProperty("totalOrderValue").GetDecimal());
        Assert.Equal(129.18m, row.GetProperty("averageOrderValue").GetDecimal());
        Assert.NotEqual(JsonValueKind.Null, row.GetProperty("p95CheckoutDurationMs").ValueKind);
    }

    [Fact]
    public async Task ClassicReviewCannotPlaceAnOrderAfterBasketChanges()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        await AddItemAsync(client);
        var checkout = await HtmlForms.GetAsync(client, "/Checkout");
        using var shipping = await HtmlForms.PostAsync(client, checkout, "#shipping-form", Address);
        var review = await HtmlForms.ReadAsync(shipping);
        var basket = await HtmlForms.GetAsync(client, "/Basket");
        using var update = await HtmlForms.PostAsync(client, basket, "[data-update-sku='ESH-001']",
            new Dictionary<string, string> { ["quantity"] = "2" });

        using var place = await HtmlForms.PostAsync(client, review, "#place-order-form");

        Assert.Equal(HttpStatusCode.Conflict, place.StatusCode);
        using var orders = await client.GetAsync("/api/orders");
        Assert.Equal("250", orders.Headers.GetValues("X-Total-Count").Single());
    }

    [Fact]
    public async Task CheckoutTicketCannotBeUsedByAnotherVisitor()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var first = app.CreateClient(ClientOptions);
        using var second = app.CreateClient(ClientOptions);
        await AddItemAsync(first);
        await AddItemAsync(second);
        var firstCheckout = await HtmlForms.GetAsync(first, "/Checkout");
        var secondCheckout = await HtmlForms.GetAsync(second, "/Checkout");
        var stolenTicket = firstCheckout.QuerySelector("#shipping-form input[name='ticket']")!.GetAttribute("value")!;
        var fields = new Dictionary<string, string>(Address) { ["ticket"] = stolenTicket };

        using var response = await HtmlForms.PostAsync(second, secondCheckout, "#shipping-form", fields);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ConcurrentDuplicateCheckoutSubmissionsCreateOnlyOneOrder()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var catalog = await HtmlForms.GetAsync(client, "/Catalog");
        using var persona = await HtmlForms.PostAsync(client, catalog, "#persona-form",
            new Dictionary<string, string> { ["persona"] = "beta" });
        await AddItemAsync(client);
        var checkout = await HtmlForms.GetAsync(client, "/Checkout");

        var responses = await Task.WhenAll(
            HtmlForms.PostAsync(client, checkout, "#express-form", Address),
            HtmlForms.PostAsync(client, checkout, "#express-form", Address));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Redirect);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            using var orders = await client.GetAsync("/api/orders");
            Assert.Equal("251", orders.Headers.GetValues("X-Total-Count").Single());
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    internal static async Task AddItemAsync(HttpClient client)
    {
        var catalog = await HtmlForms.GetAsync(client, "/Catalog?query=ESH-001");
        using var response = await HtmlForms.PostAsync(client, catalog, "[data-product-sku='ESH-001'] form");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    internal static string? Variant(IDocument page) =>
        page.QuerySelector("[data-checkout-variant]")?.GetAttribute("data-checkout-variant");

    internal static async Task<HttpResponseMessage> CompleteCheckoutAsync(HttpClient client, IDocument checkout)
    {
        if (Variant(checkout) == "VariantB")
        {
            return await HtmlForms.PostAsync(client, checkout, "#express-form", Address);
        }

        using var shipping = await HtmlForms.PostAsync(client, checkout, "#shipping-form", Address);
        var review = await HtmlForms.ReadAsync(shipping);
        return await HtmlForms.PostAsync(client, review, "#place-order-form");
    }

    private static async Task<JsonDocument> GetOrderAsync(HttpClient client, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var id = response.Headers.Location?.OriginalString.Split('/').Last();
        Assert.False(string.IsNullOrWhiteSpace(id));
        return JsonDocument.Parse(await client.GetStringAsync($"/api/orders/{id}"));
    }
}
