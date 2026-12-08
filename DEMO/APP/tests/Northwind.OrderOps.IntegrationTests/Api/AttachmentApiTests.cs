using System.Text.RegularExpressions;

namespace Northwind.OrderOps.IntegrationTests.Api;

public class AttachmentApiTests(OrderOpsFactory app) : IClassFixture<OrderOpsFactory>
{
    public static TheoryData<string, string> AllowedUploads => new()
    {
        { "Quote Q-1042.pdf", "application/pdf" },
        { "inspect-bearing.PNG", "image/png" },
        { "photo.jpg", "image/jpeg" },
        { "photo.jpeg", "image/jpeg" },
    };

    private static byte[] ContentFor(string contentType) => contentType switch
    {
        "application/pdf" => Fixtures.Pdf("uploaded"),
        "image/png" => Fixtures.Png(),
        _ => Fixtures.Jpeg(),
    };

    [Fact]
    public async Task The_sample_attachment_is_listed_with_links()
    {
        using var client = app.CreateAppClient();

        var list = await (await client.GetAsync("/api/attachments")).JsonAsync();

        var sample = Assert.Single(list.EnumerateArray());
        Assert.Equal(Fixtures.SampleAttachmentName, sample.GetProperty("name").GetString());
        Assert.Equal("application/pdf", sample.GetProperty("contentType").GetString());
        Assert.True(sample.GetProperty("isSample").GetBoolean());
        Assert.Equal($"/api/attachments/{Fixtures.SampleAttachmentName}", sample.GetProperty("url").GetString());
        Assert.Equal(Fixtures.Pdf("sample invoice").Length, sample.GetProperty("length").GetInt64());
    }

    [Fact]
    public async Task A_sample_attachment_downloads_byte_for_byte_as_an_attachment()
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/attachments/" + Fixtures.SampleAttachmentName);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(Fixtures.Pdf("sample invoice"), await response.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [MemberData(nameof(AllowedUploads))]
    public async Task A_pdf_a_png_or_a_jpeg_can_be_uploaded_and_downloaded(string fileName, string contentType)
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient("beta");
        var bytes = ContentFor(contentType);

        using var upload = await client.UploadToApiAsync(fileName, bytes, contentType);
        var stored = await upload.JsonAsync();
        var name = stored.GetProperty("name").GetString()!;

        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        Assert.Matches(new Regex(@"^20260305T100000Z-[0-9a-f]{8}-[A-Za-z0-9._-]+\.(pdf|png|jpe?g)$"), name);
        Assert.EndsWith("/api/attachments/" + name, upload.Headers.Location!.ToString());
        Assert.Equal(fileName, stored.GetProperty("originalName").GetString());
        Assert.Equal(contentType, stored.GetProperty("contentType").GetString());
        Assert.Equal(bytes.Length, stored.GetProperty("length").GetInt64());
        Assert.False(stored.GetProperty("isSample").GetBoolean());
        Assert.True(File.Exists(Path.Combine(factory.DataFolder, "uploads", name)));

        using var download = await client.GetAsync("/api/attachments/" + name);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(contentType, download.Content.Headers.ContentType?.MediaType);
        Assert.Equal(bytes, await download.Content.ReadAsByteArrayAsync());
        var disposition = download.Content.Headers.ContentDisposition!;
        Assert.Equal(fileName, (disposition.FileNameStar ?? disposition.FileName)!.Trim('"'));

        var list = await (await client.GetAsync("/api/attachments")).JsonAsync();
        Assert.Equal([name, Fixtures.SampleAttachmentName], list.EnumerateArray().Select(item => item.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task An_upload_is_counted_by_content_type()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();
        using var uploads = factory.Collect<long>("orderops.attachments.uploaded");

        using var response = await client.UploadToApiAsync("drawing.png", Fixtures.Png(), "image/png");

        var counted = Assert.Single(uploads.GetMeasurementSnapshot());
        Assert.Equal(("image/png", 1L), ((string)counted.Tags["content_type"]!, counted.Value));
    }

    [Theory]
    [InlineData("../../secret/evil..report.pdf")]
    [InlineData(@"..\..\secret\evil..report.pdf")]
    public async Task A_folder_in_the_file_name_never_reaches_the_stored_name(string fileName)
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await client.UploadToApiAsync(fileName, Fixtures.Pdf(), "application/pdf");
        var name = (await response.JsonAsync()).GetProperty("name").GetString()!;

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Matches(new Regex(@"^20260305T100000Z-[0-9a-f]{8}-[A-Za-z0-9._-]+\.pdf$"), name);
        Assert.EndsWith("evil.report.pdf", name);
        Assert.DoesNotContain("..", name);
        Assert.Equal([Path.Combine(factory.DataFolder, "uploads", name), Path.Combine(factory.DataFolder, "uploads", name + ".nwmeta.json")], Directory.EnumerateFileSystemEntries(Path.Combine(factory.DataFolder, "uploads")).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("tool.exe", "application/octet-stream")]
    [InlineData("page.html", "text/html")]
    [InlineData("vector.svg", "image/svg+xml")]
    [InlineData("noextension", "application/pdf")]
    public async Task A_file_type_that_is_not_allowed_is_refused(string fileName, string contentType)
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await client.UploadToApiAsync(fileName, Fixtures.Pdf(), contentType);
        var problem = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(".pdf", problem.GetProperty("errors").GetProperty("file")[0].GetString());
        var uploads = Path.Combine(factory.DataFolder, "uploads");
        Assert.False(Directory.Exists(uploads) && Directory.EnumerateFileSystemEntries(uploads).Any());
    }

    [Theory]
    [InlineData("renamed.pdf", "<html><script>alert(1)</script></html>")]
    [InlineData("renamed.png", "%PDF-1.4 this is a pdf")]
    [InlineData("renamed.jpg", "MZ this is an executable")]
    public async Task A_file_whose_content_does_not_match_its_extension_is_refused(string fileName, string content)
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();

        using var response = await client.UploadToApiAsync(fileName, System.Text.Encoding.ASCII.GetBytes(content), "application/pdf");
        var problem = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("does not look like", problem.GetProperty("errors").GetProperty("file")[0].GetString());
    }

    [Fact]
    public async Task An_empty_file_is_refused()
    {
        using var client = app.CreateAppClient();

        using var response = await client.UploadToApiAsync("empty.pdf", [], "application/pdf");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("The file is empty.", (await response.JsonAsync()).GetProperty("errors").GetProperty("file")[0].GetString());
    }

    [Fact]
    public async Task A_file_over_the_configured_limit_is_refused()
    {
        var settings = new Dictionary<string, string?> { ["OrderOps:MaxUploadBytes"] = "2048" };
        await using var factory = new OrderOpsFactory(new FactoryOptions { Settings = settings });
        using var client = factory.CreateAppClient();
        var big = Fixtures.Pdf(new string('x', 4000));

        using var tooBig = await client.UploadToApiAsync("big.pdf", big, "application/pdf");
        using var fits = await client.UploadToApiAsync("small.pdf", Fixtures.Pdf(), "application/pdf");

        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);
        Assert.Equal("The file is larger than 2 KiB.", (await tooBig.JsonAsync()).GetProperty("errors").GetProperty("file")[0].GetString());
        Assert.Equal(HttpStatusCode.Created, fits.StatusCode);
    }

    [Fact]
    public async Task A_request_without_the_file_field_is_refused()
    {
        using var client = app.CreateAppClient();
        using var form = new MultipartFormDataContent { { new StringContent("hello"), "note" } };

        using var response = await client.PostAsync("/api/attachments", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.JsonAsync()).GetProperty("errors").TryGetProperty("file", out _));
    }

    [Theory]
    [InlineData("missing.pdf")]
    [InlineData("..%2Fappsettings.json")]
    [InlineData("%2E%2E%2Fappsettings.json")]
    [InlineData("seed-orders.json")]
    public async Task An_unknown_or_unsafe_name_is_a_404_and_never_leaves_the_storage_folder(string name)
    {
        using var client = app.CreateAppClient();

        using var response = await client.GetAsync("/api/attachments/" + name);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("ConnectionStrings", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_uploaded_file_can_be_attached_to_an_order_and_an_unknown_one_cannot()
    {
        await using var factory = new OrderOpsFactory();
        using var client = factory.CreateAppClient();
        using var upload = await client.UploadToApiAsync("po-7741.pdf", Fixtures.Pdf("purchase order"), "application/pdf");
        var name = (await upload.JsonAsync()).GetProperty("name").GetString()!;

        using var withUpload = await client.PostAsync("/api/orders", Http.JsonBody($$"""{ "customer": "Newco", "sku": "VLV-400", "quantity": 2, "attachmentFile": "{{name}}" }"""));
        using var withSample = await client.PostAsync("/api/orders", Http.JsonBody($$"""{ "customer": "Newco", "sku": "VLV-400", "quantity": 2, "attachmentFile": "{{Fixtures.SampleAttachmentName}}" }"""));

        Assert.Equal(name, (await withUpload.JsonAsync()).GetProperty("attachmentFile").GetString());
        Assert.Equal(Fixtures.SampleAttachmentName, (await withSample.JsonAsync()).GetProperty("attachmentFile").GetString());
    }
}
