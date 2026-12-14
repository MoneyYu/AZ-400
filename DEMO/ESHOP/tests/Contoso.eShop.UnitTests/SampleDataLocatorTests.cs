using Contoso.eShop.Infrastructure;

namespace Contoso.eShop.UnitTests;

public sealed class SampleDataLocatorTests
{
    [Fact]
    public void FindsConfiguredAndContentRootSeedData()
    {
        var missingRoot = Path.Combine(EshopTestScope.EshopRoot, ".missing-data-root");

        Assert.Equal(
            EshopTestScope.SeedDirectory,
            SampleDataLocator.Find(EshopTestScope.EshopRoot, missingRoot, missingRoot));
        Assert.Equal(
            EshopTestScope.SeedDirectory,
            SampleDataLocator.Find(null, EshopTestScope.EshopRoot, missingRoot));
    }

    [Fact]
    public void FindsShippedSampleDataBesideBuildOutput()
    {
        var missingRoot = Path.Combine(EshopTestScope.EshopRoot, ".missing-data-root");
        var located = SampleDataLocator.Find(null, missingRoot, AppContext.BaseDirectory);

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "sample-data"), located);
        Assert.True(File.Exists(Path.Combine(located, "catalog.json")));
        Assert.True(File.Exists(Path.Combine(located, "orders.json")));
        Assert.True(File.Exists(Path.Combine(located, "reviews.json")));
    }

    [Fact]
    public void InvalidExplicitDataRootDoesNotSilentlyUseAnotherDataset()
    {
        var missingRoot = Path.Combine(EshopTestScope.EshopRoot, ".missing-data-root");

        Assert.Throws<DirectoryNotFoundException>(() =>
            SampleDataLocator.Find(missingRoot, EshopTestScope.EshopRoot, AppContext.BaseDirectory));
    }
}
