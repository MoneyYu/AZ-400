using Contoso.eShop.Core;

namespace Contoso.eShop.Web.Models;

public sealed record OrdersPage(PagedResult<Order> Orders, IReadOnlyList<string> Statuses, string? Query, string? Status);
