using Northwind.OrderOps.UnitTests.Support;

namespace Northwind.OrderOps.UnitTests.Services;

public class AttachmentServiceTests
{
    private static AttachmentService ServiceOf(TestApp app) => app.Services.GetRequiredService<AttachmentService>();

    private static Task<ServiceResult<AttachmentInfo>> UploadAsync(TestApp app, string? fileName, byte[] bytes) =>
        ServiceOf(app).UploadAsync(fileName, new MemoryStream(bytes), "alice");

    [Fact]
    public async Task A_valid_upload_is_stored_under_a_safe_unique_name_and_counted()
    {
        using var app = TestApp.Create();
        using var uploads = app.Collect<long>("orderops.attachments.uploaded");

        var result = await UploadAsync(app, "Invoice 7.pdf", Sample.Pdf(100));

        Assert.True(result.Succeeded);
        var info = result.Value;
        Assert.StartsWith("20260302T103000Z-", info.Name, StringComparison.Ordinal);
        Assert.EndsWith("-Invoice-7.pdf", info.Name, StringComparison.Ordinal);
        Assert.True(AttachmentRules.IsSafeName(info.Name));
        Assert.Equal(("Invoice 7.pdf", "application/pdf", false), (info.OriginalName, info.ContentType, info.IsSample));
        Assert.Equal(Sample.Pdf(100).Length, info.Length);
        Assert.Equal(info, Assert.Single(app.Attachments.Saved));

        var counted = Assert.Single(uploads.GetMeasurementSnapshot());
        Assert.Equal("application/pdf", counted.Tags["content_type"]);
    }

    [Fact]
    public async Task A_folder_in_the_file_name_is_ignored()
    {
        using var app = TestApp.Create();

        var result = await UploadAsync(app, "C:\\Users\\dana\\Desktop\\scan.png", Sample.Png());

        Assert.True(result.Succeeded);
        Assert.True(AttachmentRules.IsSafeName(result.Value.Name));
        Assert.EndsWith(".png", result.Value.Name, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "Choose a file")]
    [InlineData(" ", "Choose a file")]
    [InlineData("setup.exe", "Only .pdf, .png, .jpg, .jpeg files can be uploaded.")]
    [InlineData("noextension", "Only .pdf")]
    public async Task A_missing_or_unsupported_file_is_rejected_before_it_is_read(string? fileName, string message)
    {
        using var app = TestApp.Create();

        var result = await UploadAsync(app, fileName, Sample.Pdf());

        Assert.False(result.Succeeded);
        Assert.StartsWith(message, Assert.Single(result.Errors["file"]), StringComparison.Ordinal);
        Assert.Empty(app.Attachments.Saved);
    }

    [Theory]
    [InlineData("invoice.pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, "'invoice.pdf' does not look like a PDF file")]
    [InlineData("photo.png", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, "'photo.png' does not look like a PNG file")]
    [InlineData("empty.pdf", new byte[0], "The file is empty.")]
    public async Task The_content_must_agree_with_the_extension(string fileName, byte[] bytes, string message)
    {
        using var app = TestApp.Create();
        using var uploads = app.Collect<long>("orderops.attachments.uploaded");

        var result = await UploadAsync(app, fileName, bytes);

        Assert.False(result.Succeeded);
        Assert.Contains(message, Assert.Single(result.Errors["file"]), StringComparison.Ordinal);
        Assert.Empty(app.Attachments.Saved);
        Assert.Empty(uploads.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task The_size_limit_is_configurable_and_a_file_exactly_at_the_limit_is_accepted()
    {
        using var app = TestApp.Create(settings: new Dictionary<string, string?> { ["OrderOps:MaxUploadBytes"] = "1024" });
        var atLimit = Sample.Pdf(1024 - Sample.Pdf().Length);

        var accepted = await UploadAsync(app, "at-limit.pdf", atLimit);
        var rejected = await UploadAsync(app, "over-limit.pdf", [.. atLimit, 0]);

        Assert.Equal(1024, atLimit.Length);
        Assert.True(accepted.Succeeded);
        Assert.Equal("The file is larger than 1 KiB.", Assert.Single(rejected.Errors["file"]));
        Assert.Single(app.Attachments.Saved);
    }

    [Fact]
    public async Task The_default_limit_is_five_mebibytes()
    {
        using var app = TestApp.Create();

        var rejected = await UploadAsync(app, "big.pdf", Sample.Pdf(5 * 1024 * 1024));

        Assert.Equal("The file is larger than 5 MiB.", Assert.Single(rejected.Errors["file"]));
    }

    [Fact]
    public async Task Only_safe_names_are_opened()
    {
        using var app = TestApp.Create();
        app.Attachments.AddSample("INV-1.pdf", Sample.Pdf());
        var service = ServiceOf(app);

        await using (var content = await service.OpenAsync("INV-1.pdf"))
        {
            Assert.NotNull(content);
            Assert.True(content.Info.IsSample);
        }

        Assert.Null(await service.OpenAsync("../INV-1.pdf"));
        Assert.Null(await service.OpenAsync("missing.pdf"));
        Assert.Single(await service.ListAsync());
    }
}
