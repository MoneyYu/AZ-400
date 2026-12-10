using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.IntegrationTests.Flows;

/// <summary>The journeys a trainer clicks through: classic and express checkout, uploads, and mistakes in the forms.</summary>
public partial class OrderFlowTests
{
    private const string FirstNewOrder = "ORD-NW-2026-0105";

    private static (string Name, string? Value)[] CobaltRidge(params (string Name, string? Value)[] more) =>
    [
        ("CustomerName", "Cobalt Ridge Waterworks"),
        ("ContactName", "Marco Alvarez"),
        ("ContactEmail", "marco.alvarez@cobalt.example"),
        ("ContactPhone", "+1-512-555-0132"),
        ("AddressLine1", "790 Clarifier Bend"),
        ("City", "Round Rock"),
        ("State", "TX"),
        ("PostalCode", "78665"),
        ("Country", "US"),
        .. more,
    ];

    private static string[] StoredOrders(OrderOpsFactory factory)
    {
        var folder = Path.Combine(factory.DataFolder, "orders");
        return Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder).Select(path => new FileInfo(path).Name).Order()] : [];
    }

    private static string CardText(IParentNode page, string heading) =>
        Http.Squash(page.QuerySelectorAll("section.card").Single(card => card.QuerySelector("h2")?.TextContent == heading).TextContent);

    private static string[] ShipTo(IParentNode page) =>
        [.. page.QuerySelectorAll("section.card").Single(card => card.QuerySelector("h2")?.TextContent == "Ship to").Find("p").ChildNodes.OfType<IText>().Select(line => line.Data.Trim())];

    [GeneratedRegex(@"^/attachments/(?<name>[^/?]+)\?uploaded=True$")]
    private static partial Regex UploadedLocation();

    [Theory]
    [InlineData(false, "$1,200.00", null, "$99.00", "$1,299.00", "at list price", "No bulk discount (flag off or quantities too small).")]
    [InlineData(true, "$1,200.00", "-$180.00", "$84.15", "$1,104.15", "after the bulk discount", "Bulk discount applied.")]
    public async Task The_classic_checkout_reviews_the_quote_and_then_places_the_order(bool bulk, string subtotal, string? discount, string tax, string total, string ending, string pricingNote)
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(Bulk: bulk) });
        using var client = factory.CreateAppClient("bob");

        var form = await client.PageAsync("/orders/new");
        using var reviewed = await client.SubmitAsync(form, "form[data-order-form=classic]", CobaltRidge(("Lines[0].Sku", "VLV-400"), ("Lines[0].Quantity", "120"), ("Notes", "Deliver to the dock")));

        Assert.Equal(HttpStatusCode.OK, reviewed.StatusCode);
        var review = await reviewed.HtmlAsync();
        Assert.Equal("Review the quote", review.TextOf("h1"));
        Assert.Equal(subtotal, review.TextOf("[data-total=subtotal]"));
        Assert.Equal(discount, review.QuerySelector("[data-total=discount]") is { } discountRow ? Http.Squash(discountRow.TextContent) : null);
        Assert.Equal(tax, review.TextOf("[data-total=tax]"));
        Assert.Equal(total, review.TextOf("[data-total=total]"));
        Assert.Equal(!bulk, review.QuerySelector("[data-bulk-off]") is not null);
        Assert.Equal(bulk, review.QuerySelectorAll("[data-review-lines] thead th").Any(column => Http.Squash(column.TextContent) == "Discount"));
        Assert.Empty(StoredOrders(factory));

        using var placed = await client.SubmitAsync(review, "form[data-order-form=review]");

        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
        Assert.Equal($"/orders/{FirstNewOrder}?placed=True", placed.Headers.Location!.OriginalString);
        var details = await client.PageAsync(placed.Headers.Location.OriginalString);
        Assert.Equal(FirstNewOrder, details.TextOf("h1"));
        Assert.Equal($"Order {FirstNewOrder} placed. Total {total} {ending}.", details.TextOf("[data-order-placed]"));
        Assert.Equal(subtotal, details.TextOf("[data-total=subtotal]"));
        Assert.Equal(tax, details.TextOf("[data-total=tax]"));
        Assert.Equal(total, details.TextOf("[data-total=total]"));
        Assert.Contains(pricingNote, CardText(details, "Pricing"));
        Assert.Contains("Placed as bob.", CardText(details, "Pricing"));
        Assert.Contains("Deliver to the dock", CardText(details, "Notes"));
        Assert.Equal([$"{FirstNewOrder}.json"], StoredOrders(factory));
    }

    [Fact]
    public async Task A_new_order_shows_up_in_the_order_book_on_the_dashboard_and_in_the_api()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("bob");
        var form = await client.PageAsync("/orders/new");
        using var reviewed = await client.SubmitAsync(form, "form[data-order-form=classic]", CobaltRidge(("Lines[0].Sku", "SNS-110"), ("Lines[0].Quantity", "2")));
        using var placed = await client.SubmitAsync(await reviewed.HtmlAsync(), "form[data-order-form=review]");
        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);

        var orders = await client.PageAsync("/orders");
        var dashboard = await client.PageAsync("/");
        using var api = await client.GetAsync($"/api/orders/{FirstNewOrder}");

        Assert.Equal(FirstNewOrder, orders.Find("table[data-orders-table] tr[data-order]").GetAttribute("data-order"));
        Assert.Equal("5", dashboard.TextOf("[data-kpi=orders]"));
        Assert.Equal("$887.66", dashboard.TextOf("[data-kpi=revenue]"));
        Assert.Contains(FirstNewOrder, dashboard.Body!.TextContent);
        Assert.Equal(HttpStatusCode.OK, api.StatusCode);
        var order = await api.JsonAsync();
        Assert.Equal(("Cobalt Ridge Waterworks", "Pending", "bob"), (order.GetProperty("customerName").GetString(), order.GetProperty("status").GetString(), order.GetProperty("createdBy").GetString()));
        Assert.Equal(54.13m, order.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Express_checkout_places_an_order_from_the_grid_with_the_details_of_the_latest_order()
    {
        await using var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(Bulk: true) });
        using var client = factory.CreateAppClient("alice");

        var form = await client.PageAsync("/orders/new");
        var quantity = form.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
        using var placed = await client.SubmitAsync(form, "form[data-order-form=express]", (quantity, "120"));

        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);
        var details = await client.PageAsync(placed.Headers.Location!.OriginalString);
        Assert.Equal($"Order {FirstNewOrder} placed. Total $1,104.15 after the bulk discount.", details.TextOf("[data-order-placed]"));
        Assert.Single(details.QuerySelectorAll("[data-order-lines] tbody tr"));
        var text = Http.Squash(details.Body!.TextContent);
        Assert.Contains("Brazos Packaging Systems", text);
        Assert.Contains("Tessa Nguyen", text);
        Assert.Equal(["1640 Corrugator Way", "Waco, TX 76705", "US"], ShipTo(details));
        Assert.Contains("Placed as alice.", text);
    }

    [Fact]
    public async Task The_express_grid_refuses_an_empty_order_and_keeps_the_page()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("alice");

        var form = await client.PageAsync("/orders/new");
        using var response = await client.SubmitAsync(form, "form[data-order-form=express]");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var page = await response.HtmlAsync();
        Assert.Contains("Add at least one line.", page.QuerySelectorAll("[data-form-errors] li").Select(item => item.TextContent));
        Assert.NotNull(page.QuerySelector("form[data-order-form=express]"));
        Assert.Empty(StoredOrders(factory));
    }

    [Fact]
    public async Task Disabled_express_checkout_retains_legacy_binding_error_ordering()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("alice");
        var form = await client.PageAsync("/orders/new");
        var invalid = form.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
        var valid = form.Find("[data-grid-row][data-sku=SNS-110] [data-qty]").GetAttribute("name")!;

        using var response = await client.SubmitAsync(form, "form[data-order-form=express]", (invalid, "not-a-number"), (valid, "2"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([$"{FirstNewOrder}.json"], StoredOrders(factory));
    }

    [Fact]
    public async Task A_form_with_mistakes_comes_back_with_the_errors_and_what_was_typed_and_stores_nothing()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("bob");

        var form = await client.PageAsync("/orders/new");
        using var response = await client.SubmitAsync(
            form,
            "form[data-order-form=classic]",
            CobaltRidge(("CustomerName", ""), ("ContactEmail", "not-an-email"), ("Lines[0].Sku", "VLV-400"), ("Lines[0].Quantity", "0"), ("Lines[1].Sku", "NOPE-1"), ("Lines[1].Quantity", "2")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var page = await response.HtmlAsync();
        var messages = page.QuerySelectorAll("[data-form-errors] li").Select(item => item.TextContent).ToArray();
        Assert.Contains("Customer name is required.", messages);
        Assert.Contains("Contact email is not a valid address.", messages);
        Assert.Contains("Line 1: quantity for VLV-400 must be between 1 and 10,000.", messages);
        Assert.Contains("Line 2: 'NOPE-1' is not in the catalog.", messages);
        Assert.NotNull(page.QuerySelector("input[name=ContactEmail][aria-invalid=true]"));
        Assert.Equal("not-an-email", page.Find("input[name=ContactEmail]").GetAttribute("value"));
        Assert.Equal("Marco Alvarez", page.Find("input[name=ContactName]").GetAttribute("value"));
        Assert.Equal("VLV-400", ((IHtmlSelectElement)page.Find("select[name='Lines[0].Sku']")).Value);
        Assert.Equal("2", page.Find("input[name='Lines[1].Quantity']").GetAttribute("value"));
        Assert.Empty(StoredOrders(factory));
    }

    [Fact]
    public async Task A_quantity_that_is_not_a_number_is_refused_instead_of_breaking_the_page()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("bob");

        var form = await client.PageAsync("/orders/new");
        using var response = await client.SubmitAsync(form, "form[data-order-form=classic]", CobaltRidge(("Lines[0].Sku", "VLV-400"), ("Lines[0].Quantity", "a dozen")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var page = await response.HtmlAsync();
        Assert.NotEmpty(page.QuerySelectorAll("[data-form-errors] li"));
        Assert.Empty(StoredOrders(factory));
    }

    [Theory]
    [InlineData("/orders/review")]
    [InlineData("/orders/place")]
    [InlineData("/attachments/upload")]
    public async Task A_form_posted_without_the_antiforgery_token_is_refused(string url)
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("bob");

        using var response = await client.PostAsync(url, new FormUrlEncodedContent(CobaltRidge(("Lines[0].Sku", "VLV-400"), ("Lines[0].Quantity", "1")).Select(field => new KeyValuePair<string, string>(field.Name, field.Value!))));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(StoredOrders(factory));
        Assert.False(Directory.Exists(Path.Combine(factory.DataFolder, "uploads")));
    }

    [Fact]
    public async Task A_purchase_order_uploaded_on_the_attachments_page_can_be_attached_to_the_next_order()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("alice");
        var pdf = Fixtures.Pdf("purchase order 7781");

        var attachments = await client.PageAsync("/attachments");
        using var uploaded = await client.UploadAsync(attachments, "form[data-upload-form]", "PO-7781.pdf", pdf, "application/pdf");

        Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);
        var match = UploadedLocation().Match(uploaded.Headers.Location!.OriginalString);
        Assert.True(match.Success, uploaded.Headers.Location.OriginalString);
        var stored = match.Groups["name"].Value;
        Assert.EndsWith("-PO-7781.pdf", stored);

        var preview = await client.PageAsync(uploaded.Headers.Location.OriginalString);
        Assert.Equal("PO-7781.pdf", preview.TextOf("h1"));
        Assert.NotNull(preview.QuerySelector("[data-upload-ok]"));
        Assert.Equal($"/attachments/{stored}/content", preview.Find("iframe.preview--pdf").GetAttribute("src"));
        Assert.Contains("No order references this file yet.", preview.Body!.TextContent);

        using var inline = await client.GetAsync($"/attachments/{stored}/content");
        Assert.Equal("application/pdf", inline.Content.Headers.ContentType?.MediaType);
        Assert.Null(inline.Content.Headers.ContentDisposition);
        Assert.Equal(pdf, await inline.Content.ReadAsByteArrayAsync());
        using var download = await client.GetAsync($"/attachments/{stored}/download");
        var disposition = download.Content.Headers.ContentDisposition!;
        Assert.Equal("attachment", disposition.DispositionType);
        Assert.Equal("PO-7781.pdf", (disposition.FileNameStar ?? disposition.FileName)?.Trim('"'));
        Assert.Equal(pdf, await download.Content.ReadAsByteArrayAsync());

        var form = await client.PageAsync("/orders/new");
        var options = form.QuerySelectorAll("select[name=AttachmentFile] option").Select(option => option.GetAttribute("value")!);
        Assert.Contains(stored, options);
        var quantity = form.Find("[data-grid-row][data-sku=BRG-204] [data-qty]").GetAttribute("name")!;
        using var placed = await client.SubmitAsync(form, "form[data-order-form=express]", (quantity, "40"), ("AttachmentFile", stored));
        Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);

        var order = await client.PageAsync(placed.Headers.Location!.OriginalString);
        var block = order.Find("[data-order-attachment]");
        Assert.Equal($"/attachments/{stored}", block.Find("a.mono").GetAttribute("href"));
        Assert.Equal("PO-7781.pdf", Http.Squash(block.Find("a.mono").TextContent));
        Assert.Equal($"/attachments/{stored}/content", block.Find("iframe.preview--pdf").GetAttribute("src"));

        var again = await client.PageAsync($"/attachments/{stored}");
        Assert.Equal(FirstNewOrder, again.TextOf("ul.stack a.mono"));
    }

    [Fact]
    public async Task A_refused_upload_stays_on_the_page_and_says_why()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("alice");

        var page = await client.PageAsync("/attachments");
        using var response = await client.UploadAsync(page, "form[data-upload-form]", "setup.exe", [0x4D, 0x5A, 0x90, 0x00], "application/octet-stream");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var refused = await response.HtmlAsync();
        Assert.Equal($"The upload was refused. Only {AttachmentRules.AllowedExtensionsText} files can be uploaded.", refused.TextOf("[data-upload-error]"));
        Assert.NotNull(refused.QuerySelector("form[data-upload-form]"));
        Assert.Equal([Fixtures.SampleAttachmentName], refused.QuerySelectorAll("tr[data-attachment]").Select(row => row.GetAttribute("data-attachment")!));
        Assert.False(Directory.Exists(Path.Combine(factory.DataFolder, "uploads")));
    }

    [Fact]
    public async Task Running_the_app_never_changes_the_files_it_ships_with()
    {
        var before = Snapshot(RepoPaths.WebProject);
        var sampleBefore = Snapshot(RepoPaths.SampleData);

        await using (var factory = new OrderOpsFactory(new FactoryOptions { Flags = new TestFlags(Bulk: true), RealSampleData = true }))
        {
            using var client = factory.CreateAppClient("alice");

            var form = await client.PageAsync("/orders/new");
            var quantity = form.Find("[data-grid-row][data-sku=VLV-400] [data-qty]").GetAttribute("name")!;
            using var placed = await client.SubmitAsync(form, "form[data-order-form=express]", (quantity, "12"));
            Assert.Equal(HttpStatusCode.Redirect, placed.StatusCode);

            using var upload = await client.UploadToApiAsync("po.pdf", Fixtures.Pdf(), "application/pdf");
            Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
            using var simulated = await client.PostAsync("/api/diagnostics/simulate", Http.JsonBody("""{ "delayMs": 10, "fault": "error", "statusCode": 503 }"""));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, simulated.StatusCode);

            var configuration = (IConfigurationRoot)factory.Service<IConfiguration>();
            configuration["feature_management:feature_flags:0:enabled"] = "false";
            configuration.Reload();
            await client.PageAsync("/flags");

            Assert.Single(StoredOrders(factory));
            Assert.Single(Directory.EnumerateFiles(Path.Combine(factory.DataFolder, "uploads"), "*.pdf"));
        }

        Assert.Equal(before, Snapshot(RepoPaths.WebProject));
        Assert.Equal(sampleBefore, Snapshot(RepoPaths.SampleData));
    }

    // Build output changes with every build; everything else in the project and in sample-data must stay as it is.
    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path))
            .Where(path => path.Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"))
            .ToDictionary(path => path, path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, path)))));
}
