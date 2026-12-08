using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Northwind.OrderOps.UnitTests.Support;
using Northwind.OrderOps.Web.Infrastructure.Local;

namespace Northwind.OrderOps.UnitTests.Infrastructure;

public class LocalDataPathsTests
{
    private static LocalDataPaths Create(string contentRoot, string? dataPath) =>
        new(new StaticOptionsMonitor<OrderOpsOptions>(new OrderOpsOptions { DataPath = dataPath }), new FakeHostEnvironment(contentRoot), NullLogger<LocalDataPaths>.Instance);

    [Fact]
    public void By_default_the_data_lives_in_app_data_under_the_content_root()
    {
        using var scratch = new Scratch();

        var paths = Create(scratch.Path, dataPath: null);

        Assert.Equal(scratch.Combine("App_Data"), paths.Root);
        Assert.Equal(scratch.Combine("App_Data", "orders"), paths.Orders);
        Assert.Equal(scratch.Combine("App_Data", "uploads"), paths.Uploads);
        Assert.Equal(scratch.Combine("App_Data", "keys"), paths.Keys);
        Assert.True(Directory.Exists(paths.Root));
    }

    [Fact]
    public void A_configured_path_is_relative_to_the_content_root_unless_it_is_rooted()
    {
        using var scratch = new Scratch();

        Assert.Equal(scratch.Combine("state", "demo"), Create(scratch.Path, Path.Combine("state", "demo")).Root);
        Assert.Equal(scratch.Combine("elsewhere"), Create(scratch.Combine("content"), scratch.Combine("elsewhere")).Root);
    }

    [Fact]
    public void A_folder_that_cannot_be_written_falls_back_to_the_temp_folder_and_says_so()
    {
        using var scratch = new Scratch();
        var blocker = scratch.Write("blocker", "this is a file, not a folder");
        var logger = new FakeLogger<LocalDataPaths>();

        var paths = new LocalDataPaths(
            new StaticOptionsMonitor<OrderOpsOptions>(new OrderOpsOptions { DataPath = Path.Combine(blocker, "App_Data") }),
            new FakeHostEnvironment(scratch.Path),
            logger);

        Assert.Equal(Path.Combine(Path.GetTempPath(), "northwind-orderops", "App_Data"), paths.Root);
        Assert.Contains(logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning && record.Message.Contains("not writable", StringComparison.Ordinal));
    }
}

public class LocalCatalogRepositoryTests
{
    [Fact]
    public async Task The_catalog_is_ordered_by_category_then_name()
    {
        using var setup = new LocalSetup();
        var repository = new LocalCatalogRepository(setup.Locator, NullLogger<LocalCatalogRepository>.Instance);

        var items = await repository.ListAsync();

        Assert.Equal(["SNS-110", "VLV-615", "VLV-400"], items.Select(item => item.Sku));
        Assert.Equal(10.0m, items.Single(item => item.Sku == "VLV-400").UnitPrice);
    }

    [Fact]
    public async Task An_edited_seed_file_shows_up_without_a_restart_and_a_wrapper_object_is_accepted()
    {
        using var setup = new LocalSetup();
        var repository = new LocalCatalogRepository(setup.Locator, NullLogger<LocalCatalogRepository>.Instance);
        Assert.Equal(3, (await repository.ListAsync()).Count);

        setup.Files.Write("sample-data/seed-catalog.json", """{ "products": [ { "sku": "ONLY-1", "name": "Only item", "category": "Misc", "unitPrice": 1.5 } ] }""");

        var item = Assert.Single(await repository.ListAsync());
        Assert.Equal(("ONLY-1", 1.5m), (item.Sku, item.UnitPrice));
    }

    [Fact]
    public async Task A_seed_folder_without_a_catalog_gives_an_empty_catalog_and_a_warning()
    {
        using var setup = new LocalSetup(catalog: false);
        var logger = new FakeLogger<LocalCatalogRepository>();

        var items = await new LocalCatalogRepository(setup.Locator, logger).ListAsync();

        Assert.Empty(items);
        Assert.Contains(logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning && record.Message.Contains("seed-catalog.json", StringComparison.Ordinal));
    }
}

public class LocalOrderRepositoryTests
{
    private static LocalOrderRepository Create(LocalSetup setup, ILogger<LocalOrderRepository>? logger = null) =>
        new(setup.Locator, setup.Paths, logger ?? NullLogger<LocalOrderRepository>.Instance);

    private static Order NewOrder(string id, string date = "2026-03-02") => Sample.ExistingOrder(id, date, customer: "Brazos Packaging Systems", status: OrderStatuses.Pending) with
    {
        CreatedUtc = new DateTimeOffset(2026, 3, 2, 10, 30, 0, TimeSpan.Zero),
        CreatedBy = "alice",
    };

    [Fact]
    public async Task Seed_orders_and_new_orders_are_listed_together_newest_first()
    {
        using var setup = new LocalSetup();
        var repository = Create(setup);

        Assert.True(await repository.TryAddAsync(NewOrder("ORD-NW-2026-0001")));
        Assert.True(await repository.TryAddAsync(NewOrder("ORD-NW-2026-0002")));

        var ids = (await repository.ListAsync()).Select(order => order.Id);
        Assert.Equal(["ORD-NW-2026-0002", "ORD-NW-2026-0001", "ORD-NW-2025-0102", "ORD-NW-2025-0101"], ids);
        Assert.True(File.Exists(Path.Combine(setup.Paths.Orders, "ORD-NW-2026-0001.json")));
    }

    [Fact]
    public async Task A_new_order_is_read_back_as_it_was_written()
    {
        using var setup = new LocalSetup();
        var repository = Create(setup);
        var order = NewOrder("ORD-NW-2026-0001");

        await repository.TryAddAsync(order);
        var restored = await repository.FindAsync("ORD-NW-2026-0001");

        Assert.NotNull(restored);
        Assert.Equivalent(order, restored, strict: true);
        Assert.True(restored.CreatedByThisApp);
    }

    [Fact]
    public async Task An_id_that_is_taken_is_refused_whether_it_belongs_to_a_file_or_to_the_seed_data()
    {
        using var setup = new LocalSetup();
        var repository = Create(setup);

        Assert.True(await repository.TryAddAsync(NewOrder("ORD-NW-2026-0001")));

        Assert.False(await repository.TryAddAsync(NewOrder("ORD-NW-2026-0001") with { CustomerName = "Somebody else" }));
        Assert.False(await repository.TryAddAsync(NewOrder("ORD-NW-2025-0101")));
        Assert.False(await repository.TryAddAsync(NewOrder("ord-nw-2025-0101")));
        Assert.Equal("Brazos Packaging Systems", (await repository.FindAsync("ORD-NW-2026-0001"))!.CustomerName);
        Assert.Equal(3, (await repository.ListAsync()).Count);
    }

    [Fact]
    public async Task Seed_orders_are_found_in_any_letter_case_and_unknown_or_unsafe_ids_are_not_found()
    {
        using var setup = new LocalSetup();
        var repository = Create(setup);

        Assert.Equal("Cobalt Ridge Waterworks", (await repository.FindAsync("ord-nw-2025-0101"))!.CustomerName);
        Assert.Null(await repository.FindAsync("ORD-NW-2099-0001"));
        Assert.Null(await repository.FindAsync("../seed-orders"));
        Assert.Null(await repository.FindAsync(""));
    }

    [Fact]
    public async Task An_id_that_is_not_a_plain_identifier_is_never_written_to_disk()
    {
        using var setup = new LocalSetup();
        var repository = Create(setup);

        await Assert.ThrowsAsync<ArgumentException>(() => repository.TryAddAsync(NewOrder("..\\evil")));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.TryAddAsync(NewOrder("a/b")));
        Assert.False(Directory.Exists(setup.Paths.Orders) && Directory.EnumerateFileSystemEntries(setup.Paths.Orders).Any());
    }

    [Fact]
    public async Task An_unreadable_order_file_is_skipped_with_a_warning_instead_of_breaking_the_list()
    {
        using var setup = new LocalSetup();
        var logger = new FakeLogger<LocalOrderRepository>();
        var repository = Create(setup, logger);
        setup.Files.Write("App_Data/orders/ORD-NW-2026-0009.json", "{ this is not json");

        var ids = (await repository.ListAsync()).Select(order => order.Id);

        Assert.Equal(["ORD-NW-2025-0102", "ORD-NW-2025-0101"], ids);
        Assert.Null(await repository.FindAsync("ORD-NW-2026-0009"));
        Assert.Contains(logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning && record.Message.Contains("ORD-NW-2026-0009.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_seed_orders_only_the_new_orders_are_listed_and_a_warning_explains_it()
    {
        using var setup = new LocalSetup(orders: false);
        var logger = new FakeLogger<LocalOrderRepository>();
        var repository = Create(setup, logger);

        await repository.TryAddAsync(NewOrder("ORD-NW-2026-0001"));

        Assert.Equal(["ORD-NW-2026-0001"], (await repository.ListAsync()).Select(order => order.Id));
        Assert.Contains(logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning && record.Message.Contains("seed-orders.json", StringComparison.Ordinal));
    }
}

public class LocalAttachmentStoreTests
{
    private static AttachmentUpload Upload(string storedName, byte[] bytes, string originalName = "My scan.png", string contentType = "image/png") =>
        new(storedName, originalName, contentType, new MemoryStream(bytes), "alice");

    private static async Task<byte[]> ReadAllAsync(AttachmentContent content)
    {
        await using (content)
        {
            using var buffer = new MemoryStream();
            await content.Content.CopyToAsync(buffer);
            return buffer.ToArray();
        }
    }

    [Fact]
    public async Task An_upload_keeps_its_bytes_and_the_name_the_user_chose()
    {
        using var setup = new LocalSetup();
        var store = setup.AttachmentStore();

        var saved = await store.SaveAsync(Upload("20260302T103000Z-aaaaaaaa-scan.png", Sample.Png()));
        var opened = await store.OpenAsync(saved.Name);

        Assert.Equal(("20260302T103000Z-aaaaaaaa-scan.png", "image/png", "My scan.png", false, (long)Sample.Png().Length), (saved.Name, saved.ContentType, saved.OriginalName, saved.IsSample, saved.Length));
        Assert.NotNull(opened);
        Assert.Equal("My scan.png", opened.Info.OriginalName);
        Assert.Equal(Sample.Png(), await ReadAllAsync(opened));
        Assert.True(File.Exists(Path.Combine(setup.Paths.Uploads, "20260302T103000Z-aaaaaaaa-scan.png.nwmeta.json")));
    }

    [Fact]
    public async Task The_list_shows_uploads_first_and_then_the_read_only_samples()
    {
        using var setup = new LocalSetup();
        setup.Files.Write("sample-data/attachments/INV-1.pdf", Sample.Pdf());
        setup.Files.Write("sample-data/attachments/inspect-1.png", Sample.Png());
        var store = setup.AttachmentStore();

        await store.SaveAsync(Upload("20260302T103000Z-aaaaaaaa-scan.png", Sample.Png()));
        var list = await store.ListAsync();

        Assert.Equal(["20260302T103000Z-aaaaaaaa-scan.png", "inspect-1.png", "INV-1.pdf"], list.Select(info => info.Name));
        Assert.Equal([false, true, true], list.Select(info => info.IsSample));
        Assert.Equal("application/pdf", list.Single(info => info.Name == "INV-1.pdf").ContentType);

        var sample = await store.OpenAsync("INV-1.pdf");
        Assert.NotNull(sample);
        Assert.True(sample.Info.IsSample);
        await sample.DisposeAsync();
    }

    [Fact]
    public async Task A_stored_name_can_only_be_used_once_and_the_first_file_is_kept()
    {
        using var setup = new LocalSetup();
        var store = setup.AttachmentStore();
        await store.SaveAsync(Upload("20260302T103000Z-aaaaaaaa-scan.png", Sample.Png()));

        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(Upload("20260302T103000Z-aaaaaaaa-scan.png", Sample.Jpeg(), contentType: "image/jpeg")));

        Assert.Equal(Sample.Png(), await ReadAllAsync((await store.OpenAsync("20260302T103000Z-aaaaaaaa-scan.png"))!));
    }

    [Theory]
    [InlineData("../seed-orders.json")]
    [InlineData("..\\seed-orders.json")]
    [InlineData("missing.pdf")]
    [InlineData("")]
    public async Task Unsafe_and_unknown_names_are_not_opened(string name)
    {
        using var setup = new LocalSetup();

        Assert.Null(await setup.AttachmentStore().OpenAsync(name));
    }

    [Fact]
    public async Task A_file_with_an_unsupported_extension_that_nobody_uploaded_is_not_served()
    {
        using var setup = new LocalSetup();
        setup.Files.Write("App_Data/uploads/notes.txt", "hello");
        setup.Files.Write("sample-data/attachments/readme.md", "# samples");
        var store = setup.AttachmentStore();

        Assert.Empty(await store.ListAsync());
        Assert.Null(await store.OpenAsync("notes.txt"));
        Assert.Null(await store.OpenAsync("readme.md"));
    }

    [Fact]
    public async Task A_damaged_sidecar_only_loses_the_original_name()
    {
        using var setup = new LocalSetup();
        var store = setup.AttachmentStore();
        var saved = await store.SaveAsync(Upload("20260302T103000Z-aaaaaaaa-scan.png", Sample.Png()));
        await File.WriteAllTextAsync(Path.Combine(setup.Paths.Uploads, saved.Name + ".nwmeta.json"), "{ nope");

        var opened = await store.OpenAsync(saved.Name);

        Assert.NotNull(opened);
        Assert.Null(opened.Info.OriginalName);
        Assert.Equal("image/png", opened.Info.ContentType);
        await opened.DisposeAsync();
    }

    [Fact]
    public async Task The_probe_reports_the_data_folder_and_whether_seed_data_was_found()
    {
        using var setup = new LocalSetup();

        var check = await new LocalStorageProbe(setup.Paths, setup.Locator).CheckAsync();

        Assert.True(check.IsHealthy);
        Assert.Contains(setup.Paths.Root, check.Message, StringComparison.Ordinal);
        Assert.Contains("seed data found", check.Message, StringComparison.Ordinal);
    }
}
