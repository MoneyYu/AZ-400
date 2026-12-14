namespace Contoso.eShop.Core;

public sealed record Order(
    string Id,
    DateOnly OrderDate,
    string CustomerName,
    string Status,
    Contact Contact,
    ShippingAddress ShippingAddress,
    IReadOnlyList<OrderItem> LineItems,
    decimal Subtotal,
    decimal Discount,
    decimal Tax,
    decimal Total,
    string Variant,
    string ExperimentRunId)
{
    private IReadOnlyList<OrderItem> _lineItems = Array.AsReadOnly(LineItems.ToArray());

    public IReadOnlyList<OrderItem> LineItems
    {
        get => _lineItems;
        init => _lineItems = Array.AsReadOnly(value.ToArray());
    }
}

public sealed record Contact(string Name, string Email, string Phone);

public sealed record ShippingAddress(string Line1, string City, string State, string PostalCode, string Country);
