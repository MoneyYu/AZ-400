using Contoso.eShop.Core;
using Contoso.eShop.Hosting;
using Contoso.eShop.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Contoso.eShop.Web.Controllers;

public sealed class OrdersController(IEshopStore store) : Controller
{
    [HttpGet("/Orders")]
    public async Task<IActionResult> Index(string? query, string? status, int page = 1, CancellationToken cancellationToken = default)
    {
        var orders = await store.GetOrdersAsync(cancellationToken);
        var statuses = orders.Select(order => order.Status).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return View(new OrdersPage(OrderQuery.Search(orders, query, status, page, 25), statuses, query, status));
    }

    [HttpGet("/Orders/{id}")]
    public async Task<IActionResult> Details(string id, CancellationToken cancellationToken)
    {
        var order = await store.GetOrderAsync(id, cancellationToken);
        return order is null ? NotFound() : View(order);
    }
}
