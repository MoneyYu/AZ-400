using Contoso.eShop.Core;

namespace Contoso.eShop.Hosting;

public static class OrderQuery
{
    public static PagedResult<Order> Search(IEnumerable<Order> source, string? query, string? status, int page, int pageSize)
    {
        var orders = source;
        if (!string.IsNullOrWhiteSpace(query))
        {
            var term = query.Trim();
            orders = orders.Where(order => order.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                order.Id.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            orders = orders.Where(order => string.Equals(order.Status, status.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        var all = orders.OrderByDescending(order => order.OrderDate).ThenByDescending(order => order.Id, StringComparer.Ordinal).ToArray();
        pageSize = Math.Clamp(pageSize, 1, 100);
        var totalPages = Math.Max(1, (int)(((long)all.Length + pageSize - 1) / pageSize));
        page = Math.Clamp(page, 1, totalPages);
        return new PagedResult<Order>(all.Skip((page - 1) * pageSize).Take(pageSize).ToArray(), all.Length, page, pageSize);
    }
}
