using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Domain;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers;

public sealed class HomeController(OrderService orders, CatalogService catalog, FeatureGate features, RecommendationService recommendations) : Controller
{
    [HttpGet("/")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var all = await orders.ListAsync(cancellationToken: cancellationToken);
        var items = await catalog.ListAsync(cancellationToken);
        var states = await features.SnapshotAsync(cancellationToken);
        var persona = states.Persona;

        var billable = all.Where(order => !string.Equals(order.Status, OrderStatuses.Cancelled, StringComparison.OrdinalIgnoreCase)).ToList();
        var mine = all.Where(order => string.Equals(order.CustomerName, persona.CustomerName, StringComparison.OrdinalIgnoreCase)).ToList();

        var statusCounts = OrderStatuses.All.ToDictionary(
            status => status,
            status => all.Count(order => string.Equals(order.Status, status, StringComparison.OrdinalIgnoreCase)));

        var names = items.ToDictionary(item => item.Sku, item => item.Name, StringComparer.OrdinalIgnoreCase);
        var topProducts = billable
            .SelectMany(order => order.LineItems)
            .GroupBy(line => line.Sku, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProductStat(group.Key, names.GetValueOrDefault(group.Key, group.Key), group.Sum(line => line.Quantity)))
            .OrderByDescending(stat => stat.Quantity)
            .ThenBy(stat => stat.Sku, StringComparer.Ordinal)
            .Take(5)
            .ToList();

        var lowStock = items.Where(item => item.Stock != StockLevel.InStock).OrderBy(item => item.StockOnHand).ThenBy(item => item.Sku, StringComparer.Ordinal).ToList();

        await recommendations.ShadowAsync("dashboard", null, cancellationToken);

        return View(new DashboardViewModel(
            persona,
            states,
            all.Count,
            all.Count(order => OrderStatuses.IsOpen(order.Status)),
            billable.Sum(order => order.Total),
            items.Count,
            lowStock.Count,
            lowStock.Take(5).ToList(),
            all.Take(6).ToList(),
            statusCounts,
            topProducts,
            mine.FirstOrDefault(),
            mine.Count));
    }

    [Route("error/{code:int?}")]
    [IgnoreAntiforgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Error(int? code)
    {
        var status = code is >= 400 and <= 599 ? code.Value : StatusCodes.Status500InternalServerError;
        Response.StatusCode = status;

        var (title, message) = status switch
        {
            StatusCodes.Status400BadRequest => ("The request could not be processed", "The form may have expired. Go back, reload the page and try again."),
            StatusCodes.Status404NotFound => ("Page not found", "That page does not exist. Use the menu to find your way."),
            StatusCodes.Status405MethodNotAllowed => ("Method not allowed", "That address does not accept this kind of request."),
            StatusCodes.Status413PayloadTooLarge => ("The upload is too large", "Choose a smaller file and try again."),
            _ => ("Something went wrong", "The error was recorded. Try again in a moment."),
        };

        return View(new ErrorViewModel(status, title, message, Activity.Current?.TraceId.ToString() ?? HttpContext.TraceIdentifier));
    }
}
