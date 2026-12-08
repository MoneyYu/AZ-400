using Northwind.OrderOps.UnitTests.Support;

namespace Northwind.OrderOps.UnitTests.Infrastructure;

public class SampleDataLocatorTests
{
    private static void SeedFolder(Scratch scratch, string folder, bool catalog = true, bool orders = true)
    {
        if (catalog)
        {
            scratch.Write($"{folder}/seed-catalog.json", "[]");
        }

        if (orders)
        {
            scratch.Write($"{folder}/seed-orders.json", "[]");
        }
    }

    [Fact]
    public void The_configured_folder_wins_over_everything_else()
    {
        using var scratch = new Scratch();
        SeedFolder(scratch, "configured");
        SeedFolder(scratch, "bin/sample-data");

        var found = SampleDataLocator.Locate(scratch.Combine("configured"), scratch.Combine("bin"), scratch.Combine("content"));

        Assert.Equal(scratch.Combine("configured"), found);
    }

    [Fact]
    public void A_relative_configured_path_is_taken_from_the_content_root()
    {
        using var scratch = new Scratch();
        SeedFolder(scratch, "content/data/seed");

        var found = SampleDataLocator.Locate(Path.Combine("data", "seed"), scratch.Combine("bin"), scratch.Combine("content"));

        Assert.Equal(scratch.Combine("content", "data", "seed"), found);
    }

    [Fact]
    public void The_folder_next_to_the_binaries_comes_before_the_one_under_the_content_root()
    {
        using var scratch = new Scratch();
        SeedFolder(scratch, "bin/sample-data");
        SeedFolder(scratch, "content/sample-data");

        Assert.Equal(scratch.Combine("bin", "sample-data"), SampleDataLocator.Locate(null, scratch.Combine("bin"), scratch.Combine("content")));
        Assert.Equal(scratch.Combine("content", "sample-data"), SampleDataLocator.Locate("", scratch.Combine("empty"), scratch.Combine("content")));
    }

    [Fact]
    public void A_source_checkout_is_found_by_walking_up_from_the_binaries()
    {
        using var scratch = new Scratch();
        SeedFolder(scratch, "repo/sample-data", catalog: false);
        Directory.CreateDirectory(scratch.Combine("repo", "src", "Web", "bin", "Debug"));

        var found = SampleDataLocator.Locate(null, scratch.Combine("repo", "src", "Web", "bin", "Debug"), scratch.Combine("repo", "src", "Web"));

        Assert.Equal(scratch.Combine("repo", "sample-data"), found);
    }

    [Fact]
    public void A_folder_without_either_seed_file_is_skipped()
    {
        using var scratch = new Scratch();
        Directory.CreateDirectory(scratch.Combine("bin", "sample-data"));
        SeedFolder(scratch, "content/sample-data", catalog: false);

        var found = SampleDataLocator.Locate(null, scratch.Combine("bin"), scratch.Combine("content"));

        Assert.Equal(scratch.Combine("content", "sample-data"), found);
    }

    [Fact]
    public void Nothing_found_means_null()
    {
        var root = Path.GetPathRoot(AppContext.BaseDirectory)!;

        var found = SampleDataLocator.Locate(null, Path.Combine(root, "nw-orderops-missing", "bin"), Path.Combine(root, "nw-orderops-missing", "content"));

        Assert.Null(found);
    }

    [Fact]
    public void A_configured_folder_that_does_not_exist_falls_back_to_the_default_search()
    {
        using var scratch = new Scratch();
        SeedFolder(scratch, "bin/sample-data");

        var found = SampleDataLocator.Locate(scratch.Combine("typo"), scratch.Combine("bin"), scratch.Combine("content"));

        Assert.Equal(scratch.Combine("bin", "sample-data"), found);
    }

    [Fact]
    public void The_locator_exposes_the_files_inside_the_found_folder()
    {
        using var scratch = new Scratch();
        SeedFolder(scratch, "data");
        var locator = new SampleDataLocator(
            new StaticOptionsMonitor<OrderOpsOptions>(new OrderOpsOptions { SampleDataPath = scratch.Combine("data") }),
            new FakeHostEnvironment(scratch.Path));

        Assert.Equal(scratch.Combine("data"), locator.Directory);
        Assert.Equal(scratch.Combine("data", "seed-catalog.json"), locator.CatalogPath);
        Assert.Equal(scratch.Combine("data", "seed-orders.json"), locator.OrdersPath);
        Assert.Equal(scratch.Combine("data", "attachments"), locator.AttachmentsDirectory);
    }
}
