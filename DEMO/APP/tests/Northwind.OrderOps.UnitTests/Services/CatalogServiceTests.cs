using Microsoft.Extensions.Caching.Memory;
using Northwind.OrderOps.UnitTests.Support;

namespace Northwind.OrderOps.UnitTests.Services;

public class CatalogServiceTests
{
    private static CatalogService Create(InMemoryCatalogRepository repository, bool azure = false)
    {
        var settings = azure
            ? new Dictionary<string, string?> { ["OrderOps:Storage:ConnectionString"] = "UseDevelopmentStorage=true" }
            : new Dictionary<string, string?>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        return new CatalogService(repository, new MemoryCache(new MemoryCacheOptions()), OrderOpsSettings.From(configuration));
    }

    private static async Task<string[]> SkusAsync(Task<IReadOnlyList<CatalogItem>> search) => (await search).Select(item => item.Sku).ToArray();

    [Theory]
    [InlineData("vlv", "VLV-400")]
    [InlineData("pressure", "SNS-110")]
    [InlineData("TRANSMITTER", "SNS-110")]
    [InlineData("bearings", "BRG-204")]
    [InlineData("  ball valve  ", "VLV-400")]
    public async Task Search_looks_at_sku_name_description_and_category(string query, string expected)
    {
        var catalog = Create(new InMemoryCatalogRepository(Sample.Catalog()));

        Assert.Equal([expected], await SkusAsync(catalog.SearchAsync(query, null)));
    }

    [Fact]
    public async Task Filters_combine()
    {
        var catalog = Create(new InMemoryCatalogRepository(Sample.Catalog()));

        Assert.Equal(["CTL-560"], await SkusAsync(catalog.SearchAsync(null, "controllers")));
        Assert.Empty(await catalog.SearchAsync(null, "controllers", inStockOnly: true));
        Assert.Equal(3, (await catalog.SearchAsync(null, null, inStockOnly: true)).Count);
        Assert.Equal(4, (await catalog.SearchAsync(" ", " ")).Count);
        Assert.Empty(await catalog.SearchAsync("valve", "Sensors"));
    }

    [Fact]
    public async Task An_item_is_found_by_sku_first_and_then_by_id_in_any_letter_case()
    {
        var catalog = Create(new InMemoryCatalogRepository([Sample.Item("ABC-1", 1m) with { Id = "p-1001" }, Sample.Item("P-1001", 2m)]));

        Assert.Equal("P-1001", (await catalog.FindAsync("p-1001"))?.Sku);
        Assert.Equal("ABC-1", (await catalog.FindAsync(" abc-1 "))?.Sku);
        Assert.Null(await catalog.FindAsync("missing"));
        Assert.Null(await catalog.FindAsync("  "));
        Assert.Null(await catalog.FindAsync(null));
    }

    [Fact]
    public async Task Categories_are_distinct_and_sorted()
    {
        var catalog = Create(new InMemoryCatalogRepository([.. Sample.Catalog(), Sample.Item("VLV-615", 5m, category: "valves")]));

        Assert.Equal(["Bearings", "Controllers", "Sensors", "Valves"], await catalog.CategoriesAsync());
    }

    [Fact]
    public async Task Azure_catalogs_are_cached_briefly_and_local_files_are_read_every_time()
    {
        var local = new InMemoryCatalogRepository(Sample.Catalog());
        var azure = new InMemoryCatalogRepository(Sample.Catalog());
        var localCatalog = Create(local);
        var azureCatalog = Create(azure, azure: true);

        await localCatalog.ListAsync();
        await localCatalog.ListAsync();
        await azureCatalog.ListAsync();
        await azureCatalog.ListAsync();

        Assert.Equal(2, local.Reads);
        Assert.Equal(1, azure.Reads);
    }
}
