using System.Globalization;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Models;

/// <summary>Formatting for the views. The app runs with invariant globalization, so currency and dates are spelled out here.</summary>
public static class Display
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static string Money(decimal amount) => (amount < 0 ? "-$" : "$") + Math.Abs(amount).ToString("N2", Culture);

    public static string Percent(decimal value) => value.ToString("0.##", Culture) + "%";

    public static string Number(decimal value) => value.ToString("N0", Culture);

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", Culture);

    public static string Timestamp(DateTimeOffset? value) =>
        value is { } moment ? moment.UtcDateTime.ToString("yyyy-MM-dd HH:mm", Culture) + " UTC" : "n/a";

    public static string Bytes(long length) => length switch
    {
        < 1024 => $"{length} B",
        < 1024 * 1024 => (length / 1024d).ToString("0.#", Culture) + " KB",
        _ => (length / 1024d / 1024d).ToString("0.#", Culture) + " MB",
    };

    public static string Slug(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant().Replace(' ', '-');

    public static string StockText(CatalogItem item) => item.Stock switch
    {
        StockLevel.OutOfStock => "Out of stock",
        StockLevel.Low => $"Low stock · {item.StockOnHand}",
        _ => $"In stock · {item.StockOnHand}",
    };

    public static string StockClass(CatalogItem item) => item.Stock switch
    {
        StockLevel.OutOfStock => "bad",
        StockLevel.Low => "warn",
        _ => "ok",
    };

    public static string ImageUrl(CatalogItem item) =>
        string.IsNullOrWhiteSpace(item.ImageFile) || item.ImageFile.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            ? "/img/catalog-placeholder.svg"
            : $"/attachments/{Uri.EscapeDataString(item.ImageFile)}/content";

    public static string Plural(int count, string singular, string? plural = null) =>
        count == 1 ? $"{count} {singular}" : $"{count} {plural ?? singular + "s"}";

    // Uploads keep the name the user chose, so the time tells them apart from a sample of the same name.
    public static string AttachmentLabel(AttachmentInfo attachment) =>
        attachment.IsSample
            ? attachment.OriginalName ?? attachment.Name
            : $"{attachment.OriginalName ?? attachment.Name} (uploaded {Timestamp(attachment.LastModified)})";
}
