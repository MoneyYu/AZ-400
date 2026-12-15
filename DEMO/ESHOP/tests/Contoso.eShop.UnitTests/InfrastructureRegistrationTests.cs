using Contoso.eShop.Core;
using Contoso.eShop.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Contoso.eShop.UnitTests;

public sealed class InfrastructureRegistrationTests
{
    [Fact]
    public async Task MissingStorageConfigurationSelectsLocalAndHonorsStatePath()
    {
        using var scope = new EshopTestScope();
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["EShop:DataPath"] = EshopTestScope.EshopRoot,
            ["EShop:StateDataPath"] = scope.StateDirectory,
        });
        using var provider = new ServiceCollection()
            .AddEshopInfrastructure(configuration, Environment())
            .BuildServiceProvider();
        var store = Assert.IsType<LocalJsonStore>(provider.GetRequiredService<IEshopStore>());

        await store.SaveBasketAsync(new Basket("visitor", [new BasketItem("ESH-001", 1)]));

        Assert.True(File.Exists(Path.Combine(scope.StateDirectory, "eshop-state.json")));
        Assert.Equal(120, (await store.GetProductsAsync()).Count);
    }

    [Fact]
    public void PresentStorageConfigurationSelectsAzureWithoutMakingRequests()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["EShop:DataPath"] = EshopTestScope.EshopRoot,
            ["EShop:Storage:ConnectionString"] = "configured",
        });
        using var provider = new ServiceCollection()
            .AddEshopInfrastructure(configuration, Environment())
            .BuildServiceProvider();

        Assert.IsType<AzureStorageStore>(provider.GetRequiredService<IEshopStore>());
    }

    [Fact]
    public void StateDefaultsToAppDataUnderConfiguredDataRoot()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["EShop:DataPath"] = EshopTestScope.EshopRoot,
        });

        var paths = EshopDataPaths.FromConfiguration(configuration, Environment());

        Assert.Equal(EshopTestScope.SeedDirectory, paths.SeedDirectory);
        Assert.Equal(Path.Combine(EshopTestScope.EshopRoot, "App_Data"), paths.StateDataPath);
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static IHostEnvironment Environment() => new TestEnvironment { ContentRootPath = EshopTestScope.EshopRoot };

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "Contoso.eShop.UnitTests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
