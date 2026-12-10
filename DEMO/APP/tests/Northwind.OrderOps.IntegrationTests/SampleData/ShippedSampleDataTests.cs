using System.Text.Json.Nodes;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;
using static Northwind.OrderOps.IntegrationTests.Support.SampleFiles;

namespace Northwind.OrderOps.IntegrationTests.SampleData;

/// <summary>The app on the files of <c>sample-data</c>, with Express checkout on for everybody so every persona can be followed.</summary>
public sealed class ShippedData : IDisposable
{
    internal OrderOpsFactory Factory { get; } = new(new FactoryOptions { RealSampleData = true, Flags = new TestFlags(ExpressPercentage: 100) });

    public void Dispose() => Factory.Dispose();
}

/// <summary>What the sample files say is what the API and the pages must say. Expectations are read from the files, not copied from them.</summary>
public class ShippedSampleDataTests(ShippedData data) : IClassFixture<ShippedData>
{
    private OrderOpsFactory App => data.Factory;

    [Fact]
    public async Task The_api_serves_exactly_the_parts_and_the_orders_of_the_sample_files()
    {
        using var client = App.CreateAppClient();
        var parts = Seed("seed-catalog.json");
        var orders = Seed("seed-orders.json");

        using var catalogResponse = await client.GetAsync("/api/catalog");
        using var ordersResponse = await client.GetAsync("/api/orders");
        var catalog = (await catalogResponse.JsonAsync()).EnumerateArray().ToArray();
        var book = (await ordersResponse.JsonAsync()).EnumerateArray().ToArray();

        Assert.Equal(parts.Length, catalog.Length);
        Assert.Equal(parts.Length.ToString(), catalogResponse.Headers.GetValues("X-Total-Count").Single());
        Assert.Equal(parts.Select(part => Text(part, "sku")).Order(), catalog.Select(part => Text(part, "sku")).Order());
        foreach (var part in parts)
        {
            var served = catalog.Single(item => Text(item, "sku") == Text(part, "sku"));
            Assert.Equal((Text(part, "name"), Number(part, "unitPrice"), part.GetProperty("stockOnHand").GetInt32()), (Text(served, "name"), Number(served, "unitPrice"), served.GetProperty("stockOnHand").GetInt32()));
        }

        Assert.Equal(orders.Length, book.Length);
        Assert.Equal(NewestFirst(orders).Select(order => Text(order, "id")), book.Select(order => Text(order, "id")));
        foreach (var order in orders)
        {
            var served = book.Single(item => Text(item, "id") == Text(order, "id"));
            Assert.Equal(
                (Text(order, "customerName"), Text(order, "status"), Number(order, "total"), Lines(order).Length),
                (Text(served, "customerName"), Text(served, "status"), Number(served, "total"), Lines(served).Length));
        }
    }

    [Fact]
    public async Task The_first_and_last_catalog_and_order_pages_show_the_expected_seed_rows()
    {
        using var client = App.CreateAppClient();
        var catalog = Seed("seed-catalog.json")
            .OrderBy(part => Text(part, "category"), StringComparer.OrdinalIgnoreCase)
            .ThenBy(part => Text(part, "name"), StringComparer.OrdinalIgnoreCase)
            .Select(part => Text(part, "sku"))
            .ToArray();
        var orders = NewestFirst(Seed("seed-orders.json")).Select(order => Text(order, "id")).ToArray();
        Assert.Equal(120, catalog.Length);
        Assert.Equal(240, orders.Length);

        var firstCatalog = await client.PageAsync("/catalog");
        var lastCatalog = await client.PageAsync("/catalog?page=5");
        var firstOrders = await client.PageAsync("/orders");
        var lastOrders = await client.PageAsync("/orders?page=10");

        Assert.Equal(catalog.Take(24), firstCatalog.QuerySelectorAll("[data-product-grid] [data-sku]").Select(row => row.GetAttribute("data-sku")));
        Assert.Equal(catalog.Skip(96), lastCatalog.QuerySelectorAll("[data-product-grid] [data-sku]").Select(row => row.GetAttribute("data-sku")));
        Assert.Equal(orders.Take(25), firstOrders.QuerySelectorAll("[data-orders-table] [data-order]").Select(row => row.GetAttribute("data-order")));
        Assert.Equal(orders.Skip(225), lastOrders.QuerySelectorAll("[data-orders-table] [data-order]").Select(row => row.GetAttribute("data-order")));
        Assert.Contains("5 of 5", lastCatalog.TextOf("[data-page-summary]"));
        Assert.Contains("10 of 10", lastOrders.TextOf("[data-page-summary]"));
    }

    [Fact]
    public async Task A_reused_store_keeps_existing_orders_and_generated_seed_orders_consistent()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { RealSampleData = true });
        var seeds = Seed("seed-orders.json");
        string[] oldIds = ["ORD-NW-2026-0201", "ORD-NW-2026-0425"];
        var directory = Directory.CreateDirectory(Path.Combine(factory.DataFolder, "orders")).FullName;
        foreach (var id in oldIds)
        {
            var oldOrder = JsonNode.Parse(Fixtures.OrdersJson)![0]!.AsObject();
            oldOrder["id"] = id;
            oldOrder["customerName"] = $"Existing customer {id}";
            await File.WriteAllTextAsync(Path.Combine(directory, id + ".json"), oldOrder.ToJsonString());
        }

        using var client = factory.CreateAppClient();
        using var listResponse = await client.GetAsync("/api/orders");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listed = (await listResponse.JsonAsync()).EnumerateArray().ToArray();
        Assert.Equal(seeds.Length + oldIds.Length, listed.Length);
        var byId = listed.ToDictionary(order => Text(order, "id"), StringComparer.OrdinalIgnoreCase);

        var generatedIds = seeds.Skip(15).Select(order => Text(order, "id")).ToArray();
        Assert.Equal(225, generatedIds.Length);
        Assert.All(generatedIds, id =>
        {
            Assert.StartsWith("ORD-NW-SEED-", id);
            Assert.True(OrderIds.IsValid(id), id);
            Assert.Equal(id, OrderIds.Canonical(id.ToLowerInvariant()));
        });
        Assert.Empty(generatedIds.Intersect(Enumerable.Range(201, 225).Select(number => OrderIds.Format(2026, number)), StringComparer.OrdinalIgnoreCase));

        foreach (var seed in seeds)
        {
            var id = Text(seed, "id");
            Assert.True(byId.TryGetValue(id, out var fromList), id);
            using var response = await client.GetAsync("/api/orders/" + id);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var detail = await response.JsonAsync();
            Assert.Equal((Text(seed, "customerName"), Number(seed, "total")), (Text(fromList, "customerName"), Number(fromList, "total")));
            Assert.Equal((Text(seed, "customerName"), Number(seed, "total")), (Text(detail, "customerName"), Number(detail, "total")));
        }

        foreach (var id in oldIds)
        {
            using var response = await client.GetAsync("/api/orders/" + id);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var detail = await response.JsonAsync();
            Assert.Equal($"Existing customer {id}", Text(byId[id], "customerName"));
            Assert.Equal($"Existing customer {id}", Text(detail, "customerName"));
        }

        Assert.Equal("ORD-NW-2026-0426", OrderIds.Next(byId.Keys, 2026));
        using var createdResponse = await client.PostAsJsonAsync("/api/orders", new
        {
            customer = "A new fictional buyer",
            sku = Text(Lines(seeds[0])[0], "sku"),
            quantity = 1,
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        Assert.Equal("ORD-NW-2026-0426", Text(await createdResponse.JsonAsync(), "id"));
    }

    [Fact]
    public void The_sample_orders_refer_to_parts_of_the_catalog_and_their_totals_add_up()
    {
        var skus = Seed("seed-catalog.json").Select(part => Text(part, "sku")).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var order in Seed("seed-orders.json"))
        {
            var id = Text(order, "id");
            Assert.True(Lines(order).Length > 0, $"{id} has no lines.");
            Assert.All(Lines(order), line =>
            {
                Assert.True(skus.Contains(Text(line, "sku")), $"{id} orders {Text(line, "sku")}, which is not in the catalog.");
                Assert.True(Number(line, "quantity") * Number(line, "unitPrice") == Number(line, "lineTotal"), $"{id}: {Text(line, "sku")} line total is not quantity x unit price.");
            });
            Assert.True(Lines(order).Sum(line => Number(line, "lineTotal")) == Number(order, "subtotal"), $"{id}: the subtotal is not the sum of the lines.");
            Assert.True(Number(order, "subtotal") - Number(order, "discount") + Number(order, "tax") == Number(order, "total"), $"{id}: the total is not subtotal - discount + tax.");
        }
    }

    [Fact]
    public async Task Every_part_and_every_order_has_a_page_that_renders_and_every_catalog_image_loads()
    {
        using var client = App.CreateAppClient();

        foreach (var part in Seed("seed-catalog.json"))
        {
            var page = await client.PageAsync("/catalog/" + Uri.EscapeDataString(Text(part, "sku")));
            Assert.Equal(Text(part, "name"), page.TextOf("h1"));
        }

        foreach (var order in Seed("seed-orders.json"))
        {
            var page = await client.PageAsync("/orders/" + Text(order, "id"));
            Assert.Equal(Text(order, "id"), page.TextOf("h1"));
            Assert.Equal(Lines(order).Length, page.QuerySelectorAll("[data-order-lines] tbody tr").Length);
            Assert.Equal(Display.Money(Number(order, "total")), page.TextOf("[data-total=total]"));
        }

        var catalog = await client.PageAsync("/catalog");
        var images = catalog.QuerySelectorAll("li.product img").Select(image => image.GetAttribute("src")!).Distinct().ToArray();
        Assert.NotEmpty(images);
        foreach (var image in images)
        {
            using var response = await client.GetAsync(image);
            Assert.True(response.IsSuccessStatusCode, $"{image} answered {(int)response.StatusCode}.");
            Assert.StartsWith("image/", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task The_sample_attachments_are_listed_previewed_and_downloaded_byte_for_byte()
    {
        using var client = App.CreateAppClient();
        var files = AttachmentFiles();
        Assert.NotEmpty(files);

        var list = (await (await client.GetAsync("/api/attachments")).JsonAsync()).EnumerateArray().ToArray();
        Assert.Equal(files, list.Select(item => Text(item, "name")).Order(StringComparer.Ordinal));
        Assert.All(list, item => Assert.True(item.GetProperty("isSample").GetBoolean()));

        foreach (var file in files)
        {
            var expected = await File.ReadAllBytesAsync(Path.Combine(RepoPaths.SampleData, "attachments", file));
            using var download = await client.GetAsync("/api/attachments/" + file);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal(Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "image/png", download.Content.Headers.ContentType?.MediaType);
            Assert.Equal(expected, await download.Content.ReadAsByteArrayAsync());

            var preview = await client.PageAsync("/attachments/" + file);
            Assert.Equal(file, preview.TextOf("h1"));
            Assert.NotNull(preview.QuerySelector(".preview"));
        }

        var attachments = await client.PageAsync("/attachments");
        Assert.Equal(files, attachments.QuerySelectorAll("tr[data-attachment]").Select(row => row.GetAttribute("data-attachment")!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_order_with_an_attachment_links_to_a_file_that_exists()
    {
        using var client = App.CreateAppClient();
        var withFile = Seed("seed-orders.json").Where(order => order.TryGetProperty("attachmentFile", out var file) && file.ValueKind == JsonValueKind.String).ToArray();
        Assert.NotEmpty(withFile);

        foreach (var order in withFile)
        {
            var name = Text(order, "attachmentFile");
            var page = await client.PageAsync("/orders/" + Text(order, "id"));

            Assert.Equal("/attachments/" + name, page.Find("[data-order-attachment] a.mono").GetAttribute("href"));
            using var download = await client.GetAsync($"/attachments/{name}/download");
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        }
    }

    [Fact]
    public async Task The_dashboard_adds_up_what_the_files_say()
    {
        using var client = App.CreateAppClient();
        var parts = Seed("seed-catalog.json");
        var orders = Seed("seed-orders.json");
        var open = orders.Count(order => Text(order, "status") is "Pending" or "Processing");
        var revenue = orders.Where(order => Text(order, "status") != "Cancelled").Sum(order => Number(order, "total"));
        var low = parts.Count(part => part.GetProperty("stockOnHand").GetInt32() <= part.GetProperty("reorderPoint").GetInt32());

        var page = await client.PageAsync("/");

        Assert.Equal(orders.Length.ToString(), page.TextOf("[data-kpi=orders]"));
        Assert.Equal($"{open} open", page.TextOf("[data-kpi=orders] + .kpi__note"));
        Assert.Equal(Display.Money(revenue), page.TextOf("[data-kpi=revenue]"));
        Assert.Equal(parts.Length.ToString(), page.TextOf("[data-kpi=catalog]"));
        Assert.Equal($"{Display.Plural(low, "part")} low or out of stock", page.TextOf("[data-kpi=catalog] + .kpi__note"));
    }

    [Theory]
    [InlineData("alice")]
    [InlineData("bob")]
    [InlineData("beta")]
    public async Task Each_persona_finds_the_latest_order_of_its_customer_in_the_sample_data_to_start_an_express_order_from(string id)
    {
        var persona = DemoPersonas.Find(id)!;
        var theirs = NewestFirst(Seed("seed-orders.json").Where(order => Text(order, "customerName") == persona.CustomerName)).ToArray();
        Assert.True(theirs.Length > 0, $"No sample order belongs to {persona.CustomerName}, the customer of {id}.");
        var latest = theirs[0];
        using var client = App.CreateAppClient(id);

        var page = await client.PageAsync("/orders/new");

        var fields = page.FormFields("form[data-order-form=express]").ToDictionary(field => field.Key, field => field.Value);
        var contact = latest.GetProperty("contact");
        var address = latest.GetProperty("shippingAddress");
        Assert.Equal(
            (persona.CustomerName, Text(contact, "name"), Text(contact, "email"), Text(address, "line1"), Text(address, "city"), Text(address, "postalCode")),
            (fields["CustomerName"], fields["ContactName"], fields["ContactEmail"], fields["AddressLine1"], fields["City"], fields["PostalCode"]));

        var displayed = new List<string>();
        string? next = "/orders?mine=true";
        while (next is not null)
        {
            var mine = await client.PageAsync(next);
            displayed.AddRange(mine.QuerySelectorAll("table[data-orders-table] tr[data-order]").Select(row => row.GetAttribute("data-order")!));
            next = mine.QuerySelector("[data-page-next]")?.GetAttribute("href");
        }

        Assert.Equal(theirs.Select(order => Text(order, "id")), displayed);
    }
}
