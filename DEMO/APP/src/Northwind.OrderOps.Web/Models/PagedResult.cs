using System.Globalization;
using System.Numerics;

namespace Northwind.OrderOps.Web.Models;

/// <summary>A bounded page of an already filtered, ordered list.</summary>
public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalPages,
    int TotalCount)
{
    public static PagedResult<T> Create(IReadOnlyList<T> items, string? page, string? pageSize, int defaultPageSize, int maxPageSize)
    {
        var size = PositiveNumber(pageSize, defaultPageSize, maxPageSize);
        var totalPages = items.Count == 0 ? 1 : (items.Count - 1) / size + 1;
        var current = Math.Min(PositiveNumber(page, 1, int.MaxValue), totalPages);
        var slice = items.Skip((current - 1) * size).Take(size).ToArray();
        return new PagedResult<T>(slice, current, size, totalPages, items.Count);
    }

    public void WriteHeaders(IHeaderDictionary headers)
    {
        headers["X-Page"] = Page.ToString(CultureInfo.InvariantCulture);
        headers["X-Page-Size"] = PageSize.ToString(CultureInfo.InvariantCulture);
        headers["X-Total-Pages"] = TotalPages.ToString(CultureInfo.InvariantCulture);
        headers["X-Total-Count"] = TotalCount.ToString(CultureInfo.InvariantCulture);
    }

    private static int PositiveNumber(string? value, int fallback, int maximum) =>
        BigInteger.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? (int)BigInteger.Min(parsed, maximum)
            : fallback;
}

public sealed record PaginationViewModel(
    int Page,
    int PageSize,
    int TotalPages,
    string Path,
    IReadOnlyDictionary<string, string?> Filters);
