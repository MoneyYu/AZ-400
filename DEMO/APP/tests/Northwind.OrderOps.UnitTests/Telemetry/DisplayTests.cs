using Northwind.OrderOps.UnitTests.Support;
using Northwind.OrderOps.Web.Models;

namespace Northwind.OrderOps.UnitTests.Telemetry;

public class DisplayTests
{
    [Theory]
    [InlineData(0, "$0.00")]
    [InlineData(1234.5, "$1,234.50")]
    [InlineData(1000000, "$1,000,000.00")]
    [InlineData(-5, "-$5.00")]
    public void Money_is_spelled_out_so_invariant_globalization_does_not_show_a_currency_placeholder(double amount, string expected) =>
        Assert.Equal(expected, Display.Money((decimal)amount));

    [Theory]
    [InlineData(15, "15%")]
    [InlineData(12.5, "12.5%")]
    [InlineData(3.333, "3.33%")]
    [InlineData(0, "0%")]
    public void Percentages_drop_trailing_zeros(double value, string expected) =>
        Assert.Equal(expected, Display.Percent((decimal)value));

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(1024L, "1 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(5L * 1024 * 1024, "5 MB")]
    public void File_sizes_switch_unit_at_each_power_of_1024(long length, string expected) =>
        Assert.Equal(expected, Display.Bytes(length));

    [Fact]
    public void Dates_and_timestamps_are_shown_the_same_way_everywhere()
    {
        Assert.Equal("2026-03-02", Display.Date(new DateOnly(2026, 3, 2)));
        Assert.Equal("2026-03-02 10:30 UTC", Display.Timestamp(new DateTimeOffset(2026, 3, 2, 18, 30, 0, TimeSpan.FromHours(8))));
        Assert.Equal("n/a", Display.Timestamp(null));
        Assert.Equal("1,234,568", Display.Number(1234567.8m));
    }

    [Theory]
    [InlineData(" Motor Controllers ", "motor-controllers")]
    [InlineData("Valves", "valves")]
    [InlineData(null, "")]
    public void A_category_becomes_a_css_friendly_slug(string? value, string expected) =>
        Assert.Equal(expected, Display.Slug(value));

    [Theory]
    [InlineData(0, "Out of stock", "bad")]
    [InlineData(5, "Low stock · 5", "warn")]
    [InlineData(10, "Low stock · 10", "warn")]
    [InlineData(11, "In stock · 11", "ok")]
    public void Stock_is_described_by_the_reorder_point(int onHand, string text, string cssClass)
    {
        var item = Sample.Item("VLV-400", 10m, stock: onHand);

        Assert.Equal((text, cssClass), (Display.StockText(item), Display.StockClass(item)));
    }

    [Theory]
    [InlineData(null, "/img/catalog-placeholder.svg")]
    [InlineData("", "/img/catalog-placeholder.svg")]
    [InlineData("vlv-400.svg", "/img/catalog-placeholder.svg")]
    [InlineData("inspect valve 400.png", "/attachments/inspect%20valve%20400.png/content")]
    public void A_product_picture_is_served_through_the_attachments_route_and_otherwise_a_placeholder_is_shown(string? imageFile, string expected) =>
        Assert.Equal(expected, Display.ImageUrl(Sample.Item("VLV-400", 10m) with { ImageFile = imageFile }));

    [Theory]
    [InlineData(1, "1 order")]
    [InlineData(0, "0 orders")]
    [InlineData(2, "2 orders")]
    public void Plurals_add_an_s(int count, string expected) => Assert.Equal(expected, Display.Plural(count, "order"));

    [Fact]
    public void An_irregular_plural_can_be_given()
    {
        Assert.Equal("1 box", Display.Plural(1, "box", "boxes"));
        Assert.Equal("3 boxes", Display.Plural(3, "box", "boxes"));
    }

    [Fact]
    public void An_uploaded_file_is_labelled_with_its_upload_time_and_a_sample_is_not()
    {
        var uploaded = new AttachmentInfo("20260302T103000Z-aaaaaaaa-scan.png", "image/png", 10, new DateTimeOffset(2026, 3, 2, 10, 30, 0, TimeSpan.Zero), "My scan.png", IsSample: false);
        var sample = new AttachmentInfo("INV-NW-2026-0101.pdf", "application/pdf", 10, null, null, IsSample: true);

        Assert.Equal("My scan.png (uploaded 2026-03-02 10:30 UTC)", Display.AttachmentLabel(uploaded));
        Assert.Equal("INV-NW-2026-0101.pdf", Display.AttachmentLabel(sample));
        Assert.Equal("20260302T103000Z-aaaaaaaa-scan.png (uploaded 2026-03-02 10:30 UTC)", Display.AttachmentLabel(uploaded with { OriginalName = null }));
    }
}
