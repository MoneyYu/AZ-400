using System.Globalization;
using System.Text.Json;
using Azure.Data.Tables;
using Northwind.OrderOps.Web.Domain;

namespace Northwind.OrderOps.Web.Infrastructure.AzureStorage;

/// <summary>
/// Converts between table entities and the domain records.
/// </summary>
/// <remarks>
/// The layout is the one written by the seed script (<c>01-seed-data-plane.ps1</c>): every JSON property is a flat
/// column, nested objects and arrays are JSON strings, and the keys are <c>catalog</c>/<c>orders</c> plus the sku or id.
/// The reader is tolerant on purpose: column names ignore case, numbers may be Int32, Int64 or Double, <c>orderDate</c>
/// may be a string or a DateTime (PowerShell turns ISO dates into DateTime), and a one-element <c>lineItems</c> array
/// may have been stored as a plain object.
/// </remarks>
public static class TableEntityMapper
{
    public const string ProductsPartition = "catalog";
    public const string OrdersPartition = "orders";

    public static CatalogItem ToCatalogItem(TableEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var row = new Row(entity);

        var sku = row.String("sku") ?? entity.RowKey;
        return new CatalogItem(
            row.String("id") ?? sku,
            sku,
            row.String("name") ?? sku,
            row.String("category") ?? "Uncategorized",
            row.String("description") ?? string.Empty,
            row.Decimal("unitPrice") ?? 0m,
            row.Int("stockOnHand") ?? 0,
            row.Int("reorderPoint") ?? 0,
            row.Int("leadTimeDays") ?? 0,
            row.String("imageFile"));
    }

    public static Order ToOrder(TableEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var row = new Row(entity);

        var id = row.String("id") ?? entity.RowKey;
        var fallbackDate = DateOnly.FromDateTime((entity.Timestamp ?? DateTimeOffset.UtcNow).UtcDateTime);

        return new Order(
            id,
            row.Date("orderDate") ?? fallbackDate,
            row.String("customerName") ?? string.Empty,
            row.String("status") ?? OrderStatuses.Pending,
            row.Json<ContactInfo>("contact") ?? new ContactInfo(string.Empty, string.Empty, null),
            row.Json<ShippingAddress>("shippingAddress") ?? new ShippingAddress(string.Empty, string.Empty, string.Empty, string.Empty, "US"),
            row.Lines("lineItems"),
            row.Decimal("subtotal") ?? 0m,
            row.Decimal("discount") ?? 0m,
            row.Decimal("tax") ?? 0m,
            row.Decimal("total") ?? 0m,
            row.String("attachmentFile"),
            row.Timestamp("createdUtc"),
            row.String("createdBy"),
            row.Bool("bulkDiscountApplied") ?? false,
            row.String("pricingVersion"),
            row.String("notes"));
    }

    public static TableEntity ToEntity(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        var entity = new TableEntity(OrdersPartition, order.Id)
        {
            ["id"] = order.Id,
            ["orderDate"] = order.OrderDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["customerName"] = order.CustomerName,
            ["status"] = order.Status,
            ["contact"] = JsonSerializer.Serialize(order.Contact, OrderOpsJson.Options),
            ["shippingAddress"] = JsonSerializer.Serialize(order.ShippingAddress, OrderOpsJson.Options),
            ["lineItems"] = JsonSerializer.Serialize(order.LineItems, OrderOpsJson.Options),
            ["subtotal"] = (double)order.Subtotal,
            ["discount"] = (double)order.Discount,
            ["tax"] = (double)order.Tax,
            ["total"] = (double)order.Total,
            ["bulkDiscountApplied"] = order.BulkDiscountApplied,
        };

        SetIfPresent(entity, "attachmentFile", order.AttachmentFile);
        SetIfPresent(entity, "createdBy", order.CreatedBy);
        SetIfPresent(entity, "pricingVersion", order.PricingVersion);
        SetIfPresent(entity, "notes", order.Notes);
        if (order.CreatedUtc is { } created)
        {
            entity["createdUtc"] = created;
        }

        return entity;
    }

    private static void SetIfPresent(TableEntity entity, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            entity[name] = value;
        }
    }

    private sealed class Row(TableEntity entity)
    {
        private readonly Dictionary<string, object?> _values = new(entity, StringComparer.OrdinalIgnoreCase);

        public string? String(string name) =>
            _values.TryGetValue(name, out var value) && value is not null
                ? Convert.ToString(value, CultureInfo.InvariantCulture) is { Length: > 0 } text ? text : null
                : null;

        public decimal? Decimal(string name) => _values.TryGetValue(name, out var value) ? ToDecimal(value) : null;

        public int? Int(string name) => Decimal(name) is { } number ? (int)decimal.Truncate(number) : null;

        public bool? Bool(string name) => _values.TryGetValue(name, out var value)
            ? value switch
            {
                bool flag => flag,
                string text when bool.TryParse(text, out var parsed) => parsed,
                _ => null,
            }
            : null;

        public DateTimeOffset? Timestamp(string name) => _values.TryGetValue(name, out var value)
            ? value switch
            {
                DateTimeOffset offset => offset,
                DateTime dateTime => new DateTimeOffset(AsUtc(dateTime)),
                string text when DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) => parsed,
                _ => null,
            }
            : null;

        public DateOnly? Date(string name)
        {
            if (!_values.TryGetValue(name, out var value))
            {
                return null;
            }

            return value switch
            {
                string text when DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => date,
                string text when DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var offset) => NearestDay(offset.UtcDateTime),
                DateTimeOffset offset => NearestDay(offset.UtcDateTime),
                DateTime dateTime => NearestDay(AsUtc(dateTime)),
                _ => null,
            };
        }

        public T? Json<T>(string name) where T : class
        {
            var text = String(name);
            if (text is null)
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(text, OrderOpsJson.Options);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public IReadOnlyList<OrderLine> Lines(string name)
        {
            var text = String(name);
            if (text is null)
            {
                return [];
            }

            try
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.ValueKind switch
                {
                    JsonValueKind.Array => document.RootElement.Deserialize<List<OrderLine>>(OrderOpsJson.Options) ?? [],
                    JsonValueKind.Object => document.RootElement.Deserialize<OrderLine>(OrderOpsJson.Options) is { } single ? [single] : [],
                    _ => [],
                };
            }
            catch (JsonException)
            {
                return [];
            }
        }

        private static decimal? ToDecimal(object? value) => value switch
        {
            null => null,
            decimal number => number,
            double number when double.IsFinite(number) => (decimal)number,
            float number when float.IsFinite(number) => (decimal)number,
            int or long or short or byte => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
            string text when decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };

        private static DateTime AsUtc(DateTime value) =>
            value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();

        // A local-midnight date converted to UTC is off by the time zone offset (up to half a day either way).
        private static DateOnly NearestDay(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(12));
    }
}
