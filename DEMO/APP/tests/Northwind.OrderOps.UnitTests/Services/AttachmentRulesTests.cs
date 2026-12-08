namespace Northwind.OrderOps.UnitTests.Services;

public class AttachmentRulesTests
{
    [Theory]
    [InlineData("INV-NW-2026-0101.pdf", true)]
    [InlineData("a", true)]
    [InlineData("20260512T101500Z-3f9a1c2d-invoice.pdf", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData(".hidden.pdf", false)]
    [InlineData("-leading-dash.pdf", false)]
    [InlineData("../secret.pdf", false)]
    [InlineData("..\\secret.pdf", false)]
    [InlineData("folder/file.pdf", false)]
    [InlineData("two..dots.pdf", false)]
    [InlineData("with space.pdf", false)]
    [InlineData("C:file.pdf", false)]
    public void A_stored_name_cannot_escape_the_folder_or_container(string? name, bool expected) =>
        Assert.Equal(expected, AttachmentRules.IsSafeName(name));

    [Fact]
    public void A_stored_name_is_at_most_128_characters()
    {
        Assert.True(AttachmentRules.IsSafeName("a" + new string('b', 127)));
        Assert.False(AttachmentRules.IsSafeName("a" + new string('b', 128)));
    }

    [Theory]
    [InlineData("invoice.pdf", true, "application/pdf")]
    [InlineData("SCAN.PNG", true, "image/png")]
    [InlineData("photo.jpg", true, "image/jpeg")]
    [InlineData("photo.JPEG", true, "image/jpeg")]
    [InlineData("setup.exe", false, "application/octet-stream")]
    [InlineData("page.html", false, "application/octet-stream")]
    [InlineData("vector.svg", false, "application/octet-stream")]
    [InlineData("noextension", false, "application/octet-stream")]
    public void Only_pdf_and_common_image_types_are_allowed(string fileName, bool allowed, string contentType)
    {
        Assert.Equal(allowed, AttachmentRules.TryGetContentType(fileName, out var found));
        Assert.Equal(contentType, found);
    }

    [Fact]
    public void The_allowed_extensions_are_listed_for_the_error_message() =>
        Assert.Equal(".pdf, .png, .jpg, .jpeg", AttachmentRules.AllowedExtensionsText);

    [Theory]
    [InlineData("application/pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, true)]
    [InlineData("application/pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, false)]
    [InlineData("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }, true)]
    [InlineData("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, true)]
    [InlineData("image/jpeg", new byte[] { 0xFF, 0xD8 }, false)]
    [InlineData("text/html", new byte[] { 0x3C, 0x68, 0x74, 0x6D, 0x6C }, false)]
    public void The_leading_bytes_must_match_the_claimed_type(string contentType, byte[] head, bool expected) =>
        Assert.Equal(expected, AttachmentRules.HasExpectedSignature(contentType, head));

    [Fact]
    public void A_stored_name_carries_the_time_a_unique_part_and_a_cleaned_original_name()
    {
        var name = AttachmentRules.CreateStoredName(
            "Q3 invoice (final).PDF",
            new DateTimeOffset(2026, 5, 12, 10, 15, 0, TimeSpan.FromHours(2)),
            Guid.Parse("3f9a1c2d-0000-0000-0000-000000000000"));

        Assert.Equal("20260512T081500Z-3f9a1c2d-Q3-invoice-final.pdf", name);
        Assert.True(AttachmentRules.IsSafeName(name));
    }

    [Theory]
    [InlineData("..\\..\\evil name!!.png")]
    [InlineData("日本語のファイル.pdf")]
    [InlineData("***.jpg")]
    [InlineData(".pdf")]
    [InlineData("report..final.pdf")]
    [InlineData("a...b.png")]
    public void Whatever_the_user_calls_the_file_the_stored_name_is_safe(string original)
    {
        var name = AttachmentRules.CreateStoredName(original, DateTimeOffset.UnixEpoch, Guid.NewGuid());

        Assert.True(AttachmentRules.IsSafeName(name), name);
    }

    [Fact]
    public void A_long_original_name_is_shortened_and_an_empty_one_becomes_file()
    {
        var shortened = AttachmentRules.CreateStoredName(new string('x', 200) + ".pdf", DateTimeOffset.UnixEpoch, Guid.NewGuid());
        var fallback = AttachmentRules.CreateStoredName("***.jpg", DateTimeOffset.UnixEpoch, Guid.NewGuid());

        Assert.True(shortened.Length <= 128);
        Assert.EndsWith("-file.jpg", fallback, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_uploads_of_the_same_file_in_the_same_second_get_different_names()
    {
        var first = AttachmentRules.CreateStoredName("invoice.pdf", DateTimeOffset.UnixEpoch, Guid.NewGuid());
        var second = AttachmentRules.CreateStoredName("invoice.pdf", DateTimeOffset.UnixEpoch, Guid.NewGuid());

        Assert.NotEqual(first, second);
    }
}
