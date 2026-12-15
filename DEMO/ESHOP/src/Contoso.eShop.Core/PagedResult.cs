namespace Contoso.eShop.Core;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize)
{
    private IReadOnlyList<T> _items = Array.AsReadOnly(Items.ToArray());

    public IReadOnlyList<T> Items
    {
        get => _items;
        init => _items = Array.AsReadOnly(value.ToArray());
    }

    public int TotalPages => PageSize > 0 ? (int)(((long)TotalCount + PageSize - 1) / PageSize) : 0;
}
