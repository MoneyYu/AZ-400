using System.Text.Json;
using WebProgram = Contoso.eShop.Web.Program;

namespace Contoso.eShop.IntegrationTests;

public sealed class FeatureReloadTests
{
    [Fact]
    public async Task LocalFlagsReloadWhenTheirConfiguredFileChanges()
    {
        using var scope = new EshopTestScope();
        Directory.CreateDirectory(scope.StateDirectory);
        var path = Path.Combine(scope.StateDirectory, "featureflags.json");
        await File.WriteAllTextAsync(path, """{"FeatureFlags":{"FreeShippingBanner":false}}""");
        scope.Configure("EShop:FeatureFlagsFile", path);
        await using var app = scope.CreateApp<WebProgram>();
        using var client = app.CreateClient();

        Assert.False(await IsFreeShippingEnabledAsync(client));
        await File.WriteAllTextAsync(path, """{"FeatureFlags":{"FreeShippingBanner":true}}""");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!await IsFreeShippingEnabledAsync(client) && !timeout.IsCancellationRequested)
        {
            await Task.Delay(50);
        }

        Assert.False(timeout.IsCancellationRequested, "The changed local flag was not reloaded.");
        Assert.True(await IsFreeShippingEnabledAsync(client));
    }

    private static async Task<bool> IsFreeShippingEnabledAsync(HttpClient client)
    {
        using var info = JsonDocument.Parse(await client.GetStringAsync("/api/info"));
        return info.RootElement.GetProperty("featureFlags").GetProperty("FreeShippingBanner").GetBoolean();
    }
}
