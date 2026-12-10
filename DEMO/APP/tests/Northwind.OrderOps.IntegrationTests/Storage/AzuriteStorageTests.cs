using System.Text;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Mvc.Testing;
using Northwind.OrderOps.Web.Features;
using static Northwind.OrderOps.IntegrationTests.Support.SampleFiles;

namespace Northwind.OrderOps.IntegrationTests.Storage;

/// <summary>
/// The Azure code path on Azurite: the same pages and API with Blob and Table storage behind them, on the real sample data.
/// Each test is skipped, not failed, when Azurite is not running. The tests of this class run one after the other,
/// because they share the fixed Data Protection container.
/// </summary>
public class AzuriteStorageTests
{
    [AzuriteFact]
    public async Task The_catalog_and_the_orders_come_from_the_tables_the_seed_script_fills()
    {
        await using var azure = await AzuriteApp.StartAsync();
        await using var app = azure.StartApp();
        using var client = app.CreateAppClient();
        var parts = Seed("seed-catalog.json");
        var orders = Seed("seed-orders.json");

        var info = await (await client.GetAsync("/api/info")).JsonAsync();
        using var catalogResponse = await client.GetAsync("/api/catalog");
        var catalog = (await catalogResponse.JsonAsync()).EnumerateArray().ToArray();
        var book = (await (await client.GetAsync("/api/orders")).JsonAsync()).EnumerateArray().ToArray();

        Assert.Equal("azure", info.GetProperty("mode").GetProperty("storage").GetString());
        Assert.Equal(parts.Select(part => Text(part, "sku")).Order(), catalog.Select(part => Text(part, "sku")).Order());
        foreach (var part in parts)
        {
            var served = catalog.Single(item => Text(item, "sku") == Text(part, "sku"));
            Assert.Equal(
                (Text(part, "name"), Number(part, "unitPrice"), part.GetProperty("stockOnHand").GetInt32(), part.GetProperty("reorderPoint").GetInt32()),
                (Text(served, "name"), Number(served, "unitPrice"), served.GetProperty("stockOnHand").GetInt32(), served.GetProperty("reorderPoint").GetInt32()));
        }

        Assert.Equal(NewestFirst(orders).Select(order => Text(order, "id")), book.Select(order => Text(order, "id")));
        foreach (var order in orders)
        {
            var served = book.Single(item => Text(item, "id") == Text(order, "id"));
            Assert.Equal(
                (Text(order, "orderDate"), Text(order, "customerName"), Text(order, "status"), Number(order, "subtotal"), Number(order, "discount"), Number(order, "tax"), Number(order, "total")),
                (Text(served, "orderDate"), Text(served, "customerName"), Text(served, "status"), Number(served, "subtotal"), Number(served, "discount"), Number(served, "tax"), Number(served, "total")));
            Assert.Equal(
                Lines(order).Select(line => (Text(line, "sku"), line.GetProperty("quantity").GetInt32())),
                Lines(served).Select(line => (Text(line, "sku"), line.GetProperty("quantity").GetInt32())));
        }
    }

    [AzuriteFact]
    public async Task The_pages_show_the_azure_data_and_readiness_names_the_storage_account()
    {
        await using var azure = await AzuriteApp.StartAsync();
        await using var app = azure.StartApp();
        using var client = app.CreateAppClient();
        var orders = Seed("seed-orders.json");
        var open = orders.Count(order => Text(order, "status") is "Pending" or "Processing");

        var dashboard = await client.PageAsync("/");
        var catalog = await client.PageAsync("/catalog");
        var lastCatalog = await client.PageAsync("/catalog?page=5");
        using var ready = await client.GetAsync("/health/ready");
        var report = JsonDocument.Parse(await ready.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(orders.Length.ToString(), dashboard.TextOf("[data-kpi=orders]"));
        Assert.Equal($"{open} open", dashboard.TextOf("[data-kpi=orders] + .kpi__note"));
        var parts = Seed("seed-catalog.json")
            .OrderBy(part => Text(part, "category"), StringComparer.OrdinalIgnoreCase)
            .ThenBy(part => Text(part, "name"), StringComparer.OrdinalIgnoreCase)
            .Select(part => Text(part, "sku"))
            .ToArray();
        Assert.Equal(parts.Take(24), catalog.QuerySelectorAll("ul[data-product-grid] li.product").Select(item => item.GetAttribute("data-sku")));
        Assert.Equal(parts.Skip(96), lastCatalog.QuerySelectorAll("ul[data-product-grid] li.product").Select(item => item.GetAttribute("data-sku")));
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("Healthy", report.GetProperty("status").GetString());
        var storage = report.GetProperty("checks").EnumerateArray().Single(check => check.GetProperty("name").GetString() == "storage");
        Assert.Contains("Azure Storage account devstoreaccount1", storage.GetProperty("description").GetString());
    }

    [AzuriteFact]
    public async Task A_new_order_is_written_to_the_orders_table_and_shows_up_in_the_pages_and_the_api()
    {
        await using var azure = await AzuriteApp.StartAsync();
        await using var app = azure.StartApp();
        using var client = app.CreateAppClient("bob");
        var skus = Seed("seed-catalog.json").Take(2).Select(part => Text(part, "sku")).ToArray();
        var order = $$"""
            {
              "customerName": "Newco Valves",
              "contact": { "name": "Nina Newco", "email": "nina@newco.example" },
              "shippingAddress": { "line1": "12 Plant Road", "city": "Austin", "state": "TX", "postalCode": "78701", "country": "US" },
              "lines": [ { "sku": "{{skus[0]}}", "quantity": 3 }, { "sku": "{{skus[1]}}", "quantity": 2 } ]
            }
            """;

        using var response = await client.PostAsync("/api/orders", Http.JsonBody(order));
        var created = await response.JsonAsync();
        var id = created.GetProperty("id").GetString()!;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entity = (await azure.Orders.GetEntityAsync<TableEntity>("orders", id)).Value;
        Assert.Equal(("Newco Valves", "Pending", "bob", id), (entity.GetString("customerName"), entity.GetString("status"), entity.GetString("createdBy"), entity.GetString("id")));
        Assert.Equal(created.GetProperty("total").GetDecimal(), (decimal)entity.GetDouble("total")!.Value);
        Assert.Equal(new DateTimeOffset(2026, 3, 5, 10, 0, 0, TimeSpan.Zero), entity.GetDateTimeOffset("createdUtc"));
        using var lines = JsonDocument.Parse(entity.GetString("lineItems"));
        Assert.Equal(skus, lines.RootElement.EnumerateArray().Select(line => line.GetProperty("sku").GetString()!));

        using var read = await client.GetAsync($"/api/orders/{id}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var rows = (await client.PageAsync("/orders")).QuerySelectorAll("table[data-orders-table] tr[data-order]").Select(row => row.GetAttribute("data-order")!);
        Assert.Contains(id, rows);
        Assert.Equal((Seed("seed-orders.json").Length + 1).ToString(), (await client.PageAsync("/")).TextOf("[data-kpi=orders]"));
    }

    [AzuriteFact]
    public async Task Attachments_live_in_the_blob_container_next_to_the_sample_files()
    {
        await using var azure = await AzuriteApp.StartAsync();
        await using var app = azure.StartApp();
        using var client = app.CreateAppClient("alice");
        var samples = AttachmentFiles();
        var pdf = Fixtures.Pdf("purchase order 9001");

        using var upload = await client.UploadToApiAsync("PO-9001.pdf", pdf, "application/pdf");
        var stored = (await upload.JsonAsync()).GetProperty("name").GetString()!;

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var blob = azure.Attachments.GetBlobClient(stored);
        var properties = (await blob.GetPropertiesAsync()).Value;
        Assert.Equal("application/pdf", properties.ContentType);
        Assert.Equal("upload", properties.Metadata["source"]);
        Assert.Equal("PO-9001.pdf", Uri.UnescapeDataString(properties.Metadata["originalname"]));
        Assert.Equal(pdf, (await blob.DownloadContentAsync()).Value.Content.ToArray());

        using var download = await client.GetAsync("/api/attachments/" + stored);
        Assert.Equal(pdf, await download.Content.ReadAsByteArrayAsync());
        var list = (await (await client.GetAsync("/api/attachments")).JsonAsync()).EnumerateArray().ToArray();
        Assert.Equal(samples.Append(stored).Order(StringComparer.Ordinal), list.Select(item => item.GetProperty("name").GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal([stored], list.Where(item => !item.GetProperty("isSample").GetBoolean()).Select(item => item.GetProperty("name").GetString()!));

        foreach (var order in Seed("seed-orders.json").Where(order => order.TryGetProperty("attachmentFile", out var file) && file.ValueKind == JsonValueKind.String))
        {
            var name = Text(order, "attachmentFile");
            var page = await client.PageAsync("/orders/" + Text(order, "id"));
            Assert.Equal("/attachments/" + name, page.Find("[data-order-attachment] a.mono").GetAttribute("href"));
            using var sample = await client.GetAsync($"/attachments/{name}/download");
            Assert.Equal(HttpStatusCode.OK, sample.StatusCode);
            Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(RepoPaths.SampleData, "attachments", name)), await sample.Content.ReadAsByteArrayAsync());
        }
    }

    [AzuriteFact]
    public async Task The_antiforgery_key_ring_lives_in_blob_storage_so_a_form_from_one_instance_posts_to_another()
    {
        await using var azure = await AzuriteApp.StartAsync();
        await using var first = azure.StartApp();
        await using var second = azure.StartApp();
        using var one = first.CreateAppClient("alice");

        using var response = await one.GetAsync("/orders/new");
        var cookies = string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(header => header.Split(';')[0]));
        var form = await response.HtmlAsync();

        Assert.Contains(".AspNetCore.Antiforgery.", cookies);
        Assert.Contains("<key ", (await azure.KeyRing.DownloadContentAsync()).Value.Content.ToString());
        var localKeys = Path.Combine(first.DataFolder, "keys");
        Assert.False(Directory.Exists(localKeys) && Directory.EnumerateFileSystemEntries(localKeys).Any(), "The keys went to the local folder instead of the blob.");

        // The second instance has no cookie container of its own to help: it only knows what the first instance sent.
        using var other = second.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        other.DefaultRequestHeaders.Add(DemoPersonas.HeaderName, "alice");
        other.DefaultRequestHeaders.Add("Cookie", cookies);
        var quantity = form.QuerySelectorAll("[data-grid-row] [data-qty]").First().GetAttribute("name")!;
        using var placed = await other.SubmitAsync(form, "form[data-order-form=express]", (quantity, "2"));

        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
        var id = placed.Headers.Location!.OriginalString.Split('/')[^1].Split('?')[0];
        Assert.True((await azure.Orders.GetEntityIfExistsAsync<TableEntity>("orders", id)).HasValue);
    }

    [AzuriteFact]
    public async Task A_rejected_storage_key_turns_readiness_red_while_liveness_stays_green()
    {
        var wrongKey = Convert.ToBase64String(Encoding.UTF8.GetBytes("not-the-key-of-azurite"));
        var connection = $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey={wrongKey};BlobEndpoint=http://127.0.0.1:10000/devstoreaccount1;TableEndpoint=http://127.0.0.1:10002/devstoreaccount1;";
        await using var app = new OrderOpsFactory(new FactoryOptions
        {
            CatalogJson = null,
            OrdersJson = null,
            Settings = AzuriteApp.Settings(connection, "nwit-wrong-key", "nwitwrongkeyorders", "nwitwrongkeyproducts"),
        });
        using var client = app.CreateAppClient();

        using var ready = await client.GetAsync("/health/ready");
        using var live = await client.GetAsync("/health/live");

        var body = await ready.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        var storage = JsonDocument.Parse(body).RootElement.GetProperty("checks").EnumerateArray().Single(check => check.GetProperty("name").GetString() == "storage");
        Assert.Equal("Unhealthy", storage.GetProperty("status").GetString());
        Assert.Contains("HTTP 403", storage.GetProperty("description").GetString());
        Assert.DoesNotContain(wrongKey, body);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }
}
