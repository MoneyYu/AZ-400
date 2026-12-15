namespace Contoso.eShop.Core;

public sealed record Basket(string Id, IReadOnlyList<BasketItem> Items, long Revision = 0)
{
    private IReadOnlyList<BasketItem> _items = Array.AsReadOnly(Items.ToArray());

    public IReadOnlyList<BasketItem> Items
    {
        get => _items;
        init => _items = Array.AsReadOnly(value.ToArray());
    }
}

public sealed record BasketItem(string Sku, int Quantity);
