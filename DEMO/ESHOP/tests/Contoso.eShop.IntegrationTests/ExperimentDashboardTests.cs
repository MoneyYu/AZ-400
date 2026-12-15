using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using WebProgram = Contoso.eShop.Web.Program;

namespace Contoso.eShop.IntegrationTests;

public sealed class ExperimentDashboardTests
{
    private static readonly WebApplicationFactoryClientOptions ClientOptions = new() { AllowAutoRedirect = false };

    [Fact]
    public async Task DashboardShowsBothVariantsFlagsAndPreviewLinks()
    {
        using var scope = new EshopTestScope().Configure("CheckoutExperiment:Enabled", "true");
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var page = await HtmlForms.GetAsync(client, "/Experiments");

        Assert.NotNull(page.QuerySelector("[data-variant='VariantA']"));
        Assert.NotNull(page.QuerySelector("[data-variant='VariantB']"));
        foreach (var flag in new[] { "FreeShippingBanner", "FlashSaleDiscount", "CheckoutV2Experiment", "DarkLaunchSimilarItems" })
        {
            Assert.NotNull(page.QuerySelector($"[data-feature='{flag}']"));
        }

        Assert.NotNull(page.QuerySelector("a[href='/Checkout?variant=A']"));
        Assert.NotNull(page.QuerySelector("a[href='/Checkout?variant=B']"));
    }

    [Fact]
    public async Task InfoReflectsTheSelectedPersonaTargeting()
    {
        using var scope = new EshopTestScope();
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient(ClientOptions);
        var page = await HtmlForms.GetAsync(client, "/Experiments");
        using var switched = await HtmlForms.PostAsync(client, page, "#persona-form",
            new Dictionary<string, string> { ["persona"] = "beta" });
        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);

        using var info = JsonDocument.Parse(await client.GetStringAsync("/api/info"));
        Assert.True(info.RootElement.GetProperty("featureFlags").GetProperty("CheckoutV2Experiment").GetBoolean());
    }
}
